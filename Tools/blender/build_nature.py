"""Prepare the user's Nature models for Unity (Blender 5.2, headless). Sources are read-only.

blender -b -P build_nature.py -- [preview_dir]

Writes Assets/Hallow/Art/Nature/:
  Pine/Pine.fbx            pine_tree.glb, one object, height 8 m
  TreeA|B|C/TreeX.fbx      the three trees inside tree_animate.glb, split apart, height 9 m,
                           with their 5 wind shape keys; the MorphBake weight curves are sampled
                           into the manifest (Unity builds the looping clip from them)
  XmasTree/XmasTree.fbx    the festive tree, meshes joined per material, plus
                             Lights      the model's light strings + extra generated garlands
                                         (UV1 = twinkle phase / chase position, vertex colour = bulb colour)
                             Snowflakes  the model's snowflakes pulled into the atrium volume
                                         (UV1 = flake centre height / phase) for a falling-snow shader
                             ExtraGifts  extra generated gift boxes around the base
  nature_manifest.json     materials (colours, textures, kind) and morph curves for NatureAssets.cs
"""
import bmesh
import json
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy  # noqa: E402
from mathutils import Matrix, Vector  # noqa: E402
from mathutils.bvhtree import BVHTree  # noqa: E402
import hw_common as hw  # noqa: E402

OUT = hw.UNITY_ART + "/Nature"
args = hw.script_args()
PREVIEW = args[0] if args else None
manifest = {"models": []}


# ------------------------------------------------------------------ helpers

def select_only(objs, active=None):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = active or (objs[0] if objs else None)


def join(objs, name):
    objs = [o for o in objs if o is not None]
    active = next((o for o in objs if o.data.shape_keys), objs[0])
    select_only(objs, active)
    if len(objs) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = name
    o.data.name = name
    return o


def islands(me):
    """Connected vertex islands of a mesh: list of vertex index lists."""
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    seen = [False] * len(bm.verts)
    out = []
    for v in bm.verts:
        if seen[v.index]:
            continue
        stack, comp = [v], []
        seen[v.index] = True
        while stack:
            cur = stack.pop()
            comp.append(cur.index)
            for e in cur.link_edges:
                w = e.other_vert(cur)
                if not seen[w.index]:
                    seen[w.index] = True
                    stack.append(w)
        out.append(comp)
    bm.free()
    return out


def safe(name):
    return "".join(ch if ch.isalnum() or ch in "-_" else "_" for ch in name)


def save_textures(tex_dir, prefix):
    """Write packed images next to the FBX; returns {image name: asset path}."""
    os.makedirs(tex_dir, exist_ok=True)
    paths = {}
    for img in bpy.data.images:
        if img.type != "IMAGE" or img.packed_file is None:
            continue
        data = bytes(img.packed_file.data)
        ext = ".png" if data[:4] == b"\x89PNG" else ".jpg" if data[:2] == b"\xff\xd8" else ".png"
        fname = f"{prefix}_{safe(img.name)}{ext}"
        path = os.path.join(tex_dir, fname).replace("\\", "/")
        with open(path, "wb") as fh:
            fh.write(data)
        img.filepath = path
        img.unpack(method="REMOVE")
        paths[img.name] = path[len(hw.ROOT) + 1:]
    return paths


def linked_image(sock):
    if sock is None or not sock.links:
        return None
    n = sock.links[0].from_node
    if n.type == "TEX_IMAGE" and n.image:
        return n.image, sock.links[0].from_socket.name
    if n.type == "NORMAL_MAP":
        return linked_image(n.inputs.get("Color"))
    if n.type in ("SEPARATE_COLOR", "SEPRGB", "MIX", "MIX_RGB", "GAMMA"):
        for i in n.inputs:
            r = linked_image(i)
            if r:
                return r
    return None


def material_info(mat, tex_paths, kind=None, rename=None):
    info = {"name": rename or mat.name, "kind": kind or "lit", "color": [0.8, 0.8, 0.8, 1.0], "albedo": "",
            "normal": "", "emission": [0.0, 0.0, 0.0], "smoothness": 0.25, "metallic": 0.0}
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None) if mat.use_nodes else None
    if bsdf is None:
        return info
    bc = bsdf.inputs["Base Color"]
    info["color"] = [round(c, 4) for c in bc.default_value]
    tex = linked_image(bc)
    if tex:
        info["albedo"] = tex_paths.get(tex[0].name, "")
        info["color"] = [1.0, 1.0, 1.0, 1.0]
    alpha = linked_image(bsdf.inputs.get("Alpha"))
    if alpha and kind is None:
        info["kind"] = "cutout"
        if not info["albedo"]:
            info["albedo"] = tex_paths.get(alpha[0].name, "")
    nrm = linked_image(bsdf.inputs.get("Normal"))
    if nrm:
        info["normal"] = tex_paths.get(nrm[0].name, "")
    rough = bsdf.inputs.get("Roughness")
    if rough is not None and not rough.links:
        info["smoothness"] = round(1.0 - rough.default_value, 3)
    met = bsdf.inputs.get("Metallic")
    if met is not None and not met.links:
        info["metallic"] = round(met.default_value, 3)
    em, es = bsdf.inputs.get("Emission Color"), bsdf.inputs.get("Emission Strength")
    if em is not None and es is not None and es.default_value > 0.0:
        info["emission"] = [round(c * es.default_value, 4) for c in em.default_value[:3]]
    return info


def export(objs, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    select_only(objs)
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z", axis_up="Y", use_space_transform=True, bake_space_transform=False,
        use_mesh_modifiers=False, mesh_smooth_type="FACE", use_tspace=False, colors_type="LINEAR",
        bake_anim=False, path_mode="RELATIVE", embed_textures=False,
    )
    print(f"[nature] exported {path}")


def drop_to_origin(objs, height=None, centre=None):
    """Feet at z = 0, centred on `centre` (x, y) or the bbox centre, optionally scaled to `height`."""
    lo, hi = hw.world_bbox(objs)
    cx, cy = centre if centre else ((lo.x + hi.x) * 0.5, (lo.y + hi.y) * 0.5)
    s = 1.0 if height is None else height / max(hi.z - lo.z, 1e-6)
    m = Matrix.Scale(s, 4) @ Matrix.Translation((-cx, -cy, -lo.z))
    for o in objs:
        o.matrix_world = m @ o.matrix_world
    select_only(objs)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    return s


def preview(objs, name, views=("front",)):
    if not PREVIEW:
        return
    for o in bpy.context.scene.objects:
        o.hide_render = o.type == "MESH" and o not in objs
    hw.render_views(os.path.join(PREVIEW, name), views=views, res=640)
    for o in bpy.context.scene.objects:
        o.hide_render = False


# ------------------------------------------------------------------ pine

def build_pine():
    hw.reset_scene()
    hw.import_glb("Nature/pine_tree.glb")
    hw.flatten_and_apply()
    for o in hw.meshes():
        for m in o.data.materials:
            if m and m.name.startswith("Leav"):
                m.name = "Pine_Leaves"
            elif m and m.name.startswith("Trank"):
                m.name = "Pine_Bark"
    pine = join(hw.meshes(), "Pine")
    drop_to_origin([pine], 8.0)
    tex = save_textures(f"{OUT}/Pine/Textures", "Pine")
    mats = [material_info(m, tex) for m in pine.data.materials if m]
    export([pine], f"{OUT}/Pine/Pine.fbx")
    manifest["models"].append({"name": "Pine", "fbx": "Assets/Hallow/Art/Nature/Pine/Pine.fbx", "materials": mats})
    preview([pine], "Pine")


# ------------------------------------------------------------------ the three animated trees

def sample_morph(act, keys, fps):
    fcs = {fc.data_path: fc for fc in hw.action_fcurves(act)}
    f0, f1 = act.frame_range
    start, end = int(math.floor(f0)), int(math.ceil(f1))
    frames = list(range(start, end + 1))
    flat = []
    for f in frames:
        for k in keys:
            fc = fcs.get(f'key_blocks["{k}"].value')
            flat.append(round(fc.evaluate(f), 4) if fc else 0.0)
    return {"fps": fps, "frames": len(frames), "keys": keys, "weights": flat}


def build_trees():
    hw.reset_scene()
    hw.import_glb("Nature/tree_animate.glb")
    act = bpy.data.actions.get("MorphBake")
    fps = bpy.context.scene.render.fps / bpy.context.scene.render.fps_base
    hw.flatten_and_apply()
    for o in hw.meshes():
        m = o.data.materials[0].name if o.data.materials and o.data.materials[0] else ""
        o.name = "Bark" if m == "Bark" else "Leaf" if m == "Leaf" else "Branch"
    for m in bpy.data.materials:
        if m.name in ("Bark", "Leaf", "Branch"):
            m.name = "Tree_" + m.name
    bark = bpy.data.objects["Bark"]

    # cluster the trunks: island centres along x, three groups
    bark_isl = islands(bark.data)
    pts = []
    for comp in bark_isl:
        c = sum((bark.data.vertices[i].co for i in comp), Vector()) / len(comp)
        pts.append((c.x, len(comp)))
    xs = sorted(p[0] for p in pts)
    centres = [xs[0], xs[len(xs) // 2], xs[-1]]
    for _ in range(20):
        acc = [[0.0, 0] for _ in centres]
        for x, n in pts:
            k = min(range(3), key=lambda i: abs(x - centres[i]))
            acc[k][0] += x * n
            acc[k][1] += n
        centres = [acc[i][0] / acc[i][1] if acc[i][1] else centres[i] for i in range(3)]
    centres.sort()
    print(f"[nature] tree centres x = {[round(c, 2) for c in centres]}")

    keys = [k.name for k in bpy.data.objects["Leaf"].data.shape_keys.key_blocks[1:]]
    morph = sample_morph(act, keys, fps) if act else None
    parts = {i: [] for i in range(3)}
    for src in [bpy.data.objects["Bark"], bpy.data.objects["Leaf"], bpy.data.objects["Branch"]]:
        isl = islands(src.data)
        label = [0] * len(src.data.vertices)
        for comp in isl:
            cx = sum(src.data.vertices[i].co.x for i in comp) / len(comp)
            k = min(range(3), key=lambda j: abs(cx - centres[j]))
            for i in comp:
                label[i] = k
        for k in range(3):
            dup = src.copy()
            dup.data = src.data.copy()
            bpy.context.scene.collection.objects.link(dup)
            dup.name = f"{src.name}_{k}"
            bm = bmesh.new()
            bm.from_mesh(dup.data)
            bm.verts.ensure_lookup_table()
            gone = [v for v in bm.verts if label[v.index] != k]
            bmesh.ops.delete(bm, geom=gone, context="VERTS")
            bm.to_mesh(dup.data)
            bm.free()
            if len(dup.data.vertices):
                parts[k].append(dup)
            else:
                bpy.data.objects.remove(dup, do_unlink=True)
        bpy.data.objects.remove(src, do_unlink=True)

    for k, letter in enumerate("ABC"):
        name = f"Tree{letter}"
        objs = parts[k]
        trunk = next((o for o in objs if o.name.startswith("Bark")), objs[0])
        lo, hi = hw.world_bbox([trunk])
        tree = join(objs, name)
        drop_to_origin([tree], 9.0, centre=((lo.x + hi.x) * 0.5, (lo.y + hi.y) * 0.5))
        tex = save_textures(f"{OUT}/Trees/Textures", "Tree") if k == 0 else tex
        mats = [material_info(m, tex) for m in tree.data.materials if m]
        sk = tree.data.shape_keys
        print(f"[nature] {name}: verts={len(tree.data.vertices)} keys={[b.name for b in sk.key_blocks] if sk else None}")
        export([tree], f"{OUT}/Trees/{name}.fbx")
        entry = {"name": name, "fbx": f"Assets/Hallow/Art/Nature/Trees/{name}.fbx", "materials": mats}
        if morph:
            entry["morph"] = morph
        manifest["models"].append(entry)
        tree.hide_set(False)
        preview([tree], name)
        tree.hide_render = True
        tree.hide_set(True)


# ------------------------------------------------------------------ festive tree

PAPER = {"Gift_Red": (0.72, 0.05, 0.06), "Gift_Green": (0.05, 0.42, 0.14), "Gift_Blue": (0.06, 0.2, 0.62),
         "Gift_Purple": (0.38, 0.12, 0.6), "Gift_Gold": (0.9, 0.62, 0.12), "Gift_White": (0.85, 0.85, 0.88),
         "Gift_Pink": (0.9, 0.35, 0.55), "Gift_Teal": (0.05, 0.55, 0.55)}
RIBBON = {"Ribbon_Gold": (1.0, 0.75, 0.2), "Ribbon_Red": (0.8, 0.04, 0.05), "Ribbon_Silver": (0.85, 0.87, 0.9)}
BULB_COLOURS = [(1.0, 0.78, 0.45), (1.0, 0.12, 0.08), (0.15, 0.45, 1.0), (0.2, 1.0, 0.3), (1.0, 0.85, 0.1),
                (1.0, 0.3, 0.75), (0.55, 0.25, 1.0)]


def new_mat(name, rgb, emission=None):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*rgb, 1.0)
    b.inputs["Roughness"].default_value = 0.45
    if emission:
        b.inputs["Emission Color"].default_value = (*emission, 1.0)
        b.inputs["Emission Strength"].default_value = 1.0
    return m


def add_box(bm, centre, size, yaw, mat_index, faces_mat):
    ret = bmesh.ops.create_cube(bm, size=1.0)
    vs = ret["verts"]
    m = Matrix.Translation(centre) @ Matrix.Rotation(yaw, 4, "Z") @ Matrix.Diagonal((*size, 1.0))
    bmesh.ops.transform(bm, matrix=m, verts=vs)
    for f in {f for v in vs for f in v.link_faces}:
        faces_mat.append((f, mat_index))


def add_bow(bm, centre, r, yaw, mat_index, faces_mat):
    for side in (-1, 1):
        ret = bmesh.ops.create_uvsphere(bm, u_segments=8, v_segments=5, radius=1.0)
        vs = ret["verts"]
        m = (Matrix.Translation(centre) @ Matrix.Rotation(yaw, 4, "Z") @ Matrix.Translation((side * r * 0.9, 0, r * 0.5))
             @ Matrix.Rotation(side * 0.5, 4, "Y") @ Matrix.Diagonal((r, r * 0.35, r * 0.6, 1.0)))
        bmesh.ops.transform(bm, matrix=m, verts=vs)
        for f in {f for v in vs for f in v.link_faces}:
            faces_mat.append((f, mat_index))


def make_gifts(obstacles, rng):
    """Extra gift boxes on the snow around the base: paper box, crossing ribbons and a bow."""
    for n, c in {**PAPER, **RIBBON}.items():
        new_mat(n, c)
    names = list(PAPER) + list(RIBBON)
    me = bpy.data.meshes.new("ExtraGifts")
    obj = bpy.data.objects.new("ExtraGifts", me)
    bpy.context.scene.collection.objects.link(obj)
    for n in names:
        me.materials.append(bpy.data.materials[n])
    bm = bmesh.new()
    faces_mat = []
    placed = []
    tries = 0
    while len(placed) < 46 and tries < 4000:
        tries += 1
        a = rng.uniform(0, math.tau)
        r = rng.uniform(2.6, 5.5)
        x, y = math.cos(a) * r, math.sin(a) * r
        w, d, h = rng.uniform(0.38, 0.95), rng.uniform(0.38, 0.95), rng.uniform(0.3, 0.85)
        rad = max(w, d) * 0.62
        if any((x - ox) ** 2 + (y - oy) ** 2 < (rad + orad) ** 2 for ox, oy, orad in placed + obstacles):
            continue
        placed.append((x, y, rad))
        yaw = rng.uniform(0, math.tau)
        stack = [(w, d, h, 0.0)]
        if rng.random() < 0.35:
            s = rng.uniform(0.5, 0.75)
            stack.append((w * s, d * s, h * rng.uniform(0.6, 0.9), h))
        for (bw, bd, bh, z0) in stack:
            paper = names.index(rng.choice(list(PAPER)))
            ribbon = names.index(rng.choice(list(RIBBON)))
            c = Vector((x, y, z0 + bh * 0.5))
            add_box(bm, c, (bw, bd, bh), yaw, paper, faces_mat)
            add_box(bm, c, (bw + 0.012, bd * 0.14, bh + 0.012), yaw, ribbon, faces_mat)
            add_box(bm, c, (bw * 0.14, bd + 0.012, bh + 0.012), yaw, ribbon, faces_mat)
            add_bow(bm, Vector((x, y, z0 + bh)), min(bw, bd) * 0.2, yaw, ribbon, faces_mat)
    for f, mi in faces_mat:
        f.material_index = mi
    bm.to_mesh(me)
    bm.free()
    me.uv_layers.new(name="UVMap")
    print(f"[nature] extra gifts {len(placed)}")
    return obj


def make_garlands(foliage_objs, rng):
    """Bulb garlands spiralling round the tree, snapped to the outside of the foliage."""
    dg = bpy.context.evaluated_depsgraph_get()
    bms = bmesh.new()
    for o in foliage_objs:
        tmp = o.evaluated_get(dg).to_mesh()
        tmp.transform(o.matrix_world)
        bms.from_mesh(tmp)
        o.evaluated_get(dg).to_mesh_clear()
    bvh = BVHTree.FromBMesh(bms)
    bms.free()

    me = bpy.data.meshes.new("Bulbs")
    obj = bpy.data.objects.new("Bulbs", me)
    bpy.context.scene.collection.objects.link(obj)
    bm = bmesh.new()
    uv_tw, col = [], []
    wire_pts = []
    garlands, total = 7, 0
    for g in range(garlands):
        a0 = g * math.tau / garlands
        turns = 4.5
        z0, z1 = 0.9, 7.7
        steps = 260
        prev = None
        line = []
        for s in range(steps):
            t = s / (steps - 1)
            z = z0 + (z1 - z0) * t
            a = a0 + t * turns * math.tau
            d = Vector((math.cos(a), math.sin(a), 0.0))
            origin = Vector((0.0, 0.0, z)) + d * 7.0
            hit = bvh.ray_cast(origin, -d, 7.5)
            if hit[0] is None:
                continue
            p = hit[0] + d * 0.05
            line.append(p.copy())
            if prev is not None and (p - prev).length < 0.2:
                continue
            prev = p
            ret = bmesh.ops.create_uvsphere(bm, u_segments=6, v_segments=4, radius=0.045)
            bmesh.ops.translate(bm, vec=p, verts=ret["verts"])
            # even garlands: every bulb a different colour; odd garlands: warm white / gold
            c = BULB_COLOURS[total % len(BULB_COLOURS)] if g % 2 == 0 else BULB_COLOURS[0 if g % 4 == 1 else 4]
            phase = rng.random()
            uv_tw.append((ret["verts"], (phase, t)))
            col.append((ret["verts"], c))
            total += 1
        wire_pts.append(line)
    bm.verts.ensure_lookup_table()
    bm.to_mesh(me)
    # per-vertex attributes via the vertex order: bmesh keeps creation order
    vert_uv = {}
    vert_col = {}
    idx = 0
    for (vs, val), (_, c) in zip(uv_tw, col):
        for _ in vs:
            vert_uv[idx] = val
            vert_col[idx] = c
            idx += 1
    bm.free()
    uv0 = me.uv_layers.new(name="UVMap")
    uv1 = me.uv_layers.new(name="Twinkle")
    ca = me.color_attributes.new(name="Col", type="BYTE_COLOR", domain="CORNER")
    for li, loop in enumerate(me.loops):
        v = loop.vertex_index
        uv0.data[li].uv = (0.5, 0.5)
        uv1.data[li].uv = vert_uv.get(v, (0.0, 0.0))
        c = vert_col.get(v, (1, 1, 1))
        ca.data[li].color = (*c, 1.0)
    print(f"[nature] garland bulbs {total}")

    # thin dark wire along each garland
    wme = bpy.data.meshes.new("Wires")
    wobj = bpy.data.objects.new("Wires", wme)
    bpy.context.scene.collection.objects.link(wobj)
    wbm = bmesh.new()
    for line in wire_pts:
        for a, b in zip(line[:-1], line[1:]):
            seg = b - a
            if seg.length < 1e-4 or seg.length > 0.6:
                continue
            ret = bmesh.ops.create_cone(wbm, cap_ends=False, segments=4, radius1=0.008, radius2=0.008, depth=seg.length)
            rot = seg.to_track_quat("Z", "Y").to_matrix().to_4x4()
            bmesh.ops.transform(wbm, matrix=Matrix.Translation((a + b) * 0.5) @ rot, verts=ret["verts"])
    wbm.to_mesh(wme)
    wbm.free()
    wme.uv_layers.new(name="UVMap")
    wme.materials.append(new_mat("Xmas_Wire", (0.02, 0.03, 0.02)))
    return obj, wobj


def add_twinkle(obj, rng):
    """UV1 = (random phase per bulb island, 0) and white vertex colour for the model's own strings."""
    me = obj.data
    while len(me.uv_layers) > 1:
        me.uv_layers.remove(me.uv_layers[-1])
    if len(me.uv_layers) == 0:
        me.uv_layers.new(name="UVMap")
    me.uv_layers[0].name = "UVMap"
    tw = me.uv_layers.new(name="Twinkle")
    phase = [0.0] * len(me.vertices)
    for comp in islands(me):
        p = rng.random()
        for i in comp:
            phase[i] = p
    for li, loop in enumerate(me.loops):
        tw.data[li].uv = (phase[loop.vertex_index], -1.0)
    for a in list(me.color_attributes):
        me.color_attributes.remove(a)
    ca = me.color_attributes.new(name="Col", type="BYTE_COLOR", domain="CORNER")
    for li in range(len(me.loops)):
        ca.data[li].color = (1.0, 1.0, 1.0, 1.0)


def build_xmas():
    rng = random.Random(1231)
    hw.reset_scene()
    hw.import_glb("Nature/spec/xmas_tree_-_cartoonish__stylized..glb")
    hw.flatten_and_apply()
    tex = save_textures(f"{OUT}/XmasTree/Textures", "Xmas")

    by_mat = {}
    for o in hw.meshes():
        m = o.data.materials[0].name if o.data.materials and o.data.materials[0] else "-"
        by_mat.setdefault(m, []).append(o)

    # outline shells: are the normals flipped (inverted hull)?
    shell = by_mat["BlackLine"][0]
    c = sum((v.co for v in shell.data.vertices), Vector()) / len(shell.data.vertices)
    dots = [p.normal.dot((p.center - c).normalized()) for p in shell.data.polygons[:400]]
    print(f"[nature] outline shell normal.dot(outward) avg = {sum(dots) / len(dots):.3f} "
          f"backface_culling={bpy.data.materials['BlackLine'].use_backface_culling}")

    kinds = {"BlackLine": "outline", "Light": "twinkle", "Light_2": "twinkle", "Light3": "twinkle",
             "Material.010": "snow"}
    renames = {"BlackLine": "Xmas_Outline", "Material.001": "Xmas_Foliage", "Material.003": "Xmas_Trunk",
               "Snow.001": "Xmas_BranchSnow", "Snow": "Xmas_GroundSnow", "Material.005": "Xmas_Star",
               "Material.004": "Xmas_LightCaps", "Material.010": "Xmas_Snowflake", "Light": "Xmas_LightBlue",
               "Light_2": "Xmas_LightOrange", "Light3": "Xmas_LightGreen", "material_0": "Xmas_Tag"}
    mats = []
    for name, objs in by_mat.items():
        mat = bpy.data.materials[name]
        new = renames.get(name, "Xmas_" + safe(name.replace("Material.", "Deco")))
        mats.append(material_info(mat, tex, kinds.get(name), new))
        mat.name = new

    # snowflakes: pull the 38 m cloud into the atrium (about +-7 x +-5.5, 0.3..11 in model units)
    flakes = by_mat["Material.010"]
    lo, hi = hw.world_bbox(flakes)
    for o in flakes:
        c = sum((v.co for v in o.data.vertices), Vector()) / len(o.data.vertices)
        nx = (c.x - (lo.x + hi.x) * 0.5) / ((hi.x - lo.x) * 0.5) * 6.8
        ny = (c.y - (lo.y + hi.y) * 0.5) / ((hi.y - lo.y) * 0.5) * 5.2
        nz = 0.3 + (c.z - lo.z) / (hi.z - lo.z) * 10.5
        delta = Vector((nx, ny, nz)) - c
        for v in o.data.vertices:
            v.co += delta
    snow = join(flakes, "Snowflakes")
    me = snow.data
    while len(me.uv_layers) > 1:
        me.uv_layers.remove(me.uv_layers[-1])
    if len(me.uv_layers) == 0:
        me.uv_layers.new(name="UVMap")
    fall = me.uv_layers.new(name="Fall")
    # UV1 = (flake centre height normalised 0..1 over the cloud, random phase); the Unity material gets
    # the cloud's height range from the imported mesh bounds, so this works whatever the unit scale
    info = [(0.0, 0.0)] * len(me.vertices)
    comps = islands(me)
    centres = [sum(me.vertices[i].co.z for i in comp) / len(comp) for comp in comps]
    zlo, zhi = min(centres), max(centres)
    for comp, cz in zip(comps, centres):
        p = rng.random()
        for i in comp:
            info[i] = ((cz - zlo) / max(zhi - zlo, 1e-6), p)
    for li, loop in enumerate(me.loops):
        fall.data[li].uv = info[loop.vertex_index]

    # light strings + generated garlands share the twinkle attributes
    strings = by_mat["Light"] + by_mat["Light_2"] + by_mat["Light3"]
    for o in strings:
        add_twinkle(o, rng)
    bulbs, wires = make_garlands(by_mat["Material.001"] + by_mat["Snow.001"], rng)
    bulb_mat = new_mat("Xmas_Bulbs", (1, 1, 1), (1, 1, 1))
    bulbs.data.materials.append(bulb_mat)
    mats.append({"name": "Xmas_Bulbs", "kind": "twinkle", "color": [1, 1, 1, 1], "albedo": "", "normal": "",
                 "emission": [4.0, 4.0, 4.0], "smoothness": 0.5, "metallic": 0.0})
    mats.append({"name": "Xmas_Wire", "kind": "lit", "color": [0.02, 0.03, 0.02, 1], "albedo": "", "normal": "",
                 "emission": [0, 0, 0], "smoothness": 0.3, "metallic": 0.0})
    lights = join(strings + [bulbs], "Lights")

    # obstacles for the extra gifts: the model's own presents on the floor
    obstacles = []
    for name, objs in by_mat.items():
        if name in ("BlackLine", "Material.010", "Snow", "Snow.001", "Material.001", "Material.003", "Light",
                    "Light_2", "Light3", "Material.004", "Material.005", "material_0"):
            continue
        for o in objs:
            if not o.name or o.name not in bpy.data.objects:
                continue
            olo, ohi = hw.world_bbox([o])
            if olo.z < 0.4 and ohi.z < 3.5:
                obstacles.append(((olo.x + ohi.x) * 0.5, (olo.y + ohi.y) * 0.5,
                                  max(ohi.x - olo.x, ohi.y - olo.y) * 0.55))
    obstacles.append((0.0, 0.0, 2.4))  # trunk + lowest branches
    gifts = make_gifts(obstacles, rng)
    for n, cval in {**PAPER, **RIBBON}.items():
        mats.append({"name": n, "kind": "lit", "color": [*cval, 1], "albedo": "", "normal": "",
                     "emission": [0, 0, 0], "smoothness": 0.55 if n.startswith("Ribbon") else 0.3,
                     "metallic": 0.6 if n.startswith("Ribbon") else 0.0})

    rest = [o for o in hw.meshes() if o not in (snow, lights, gifts)]
    body = join(rest, "XmasTree")
    lo, hi = hw.world_bbox([body])
    print(f"[nature] xmas body bbox lo={tuple(round(x, 2) for x in lo)} hi={tuple(round(x, 2) for x in hi)} "
          f"faces={len(body.data.polygons)} slots={len(body.data.materials)}")
    export([body, lights, snow, gifts], f"{OUT}/XmasTree/XmasTree.fbx")
    manifest["models"].append({"name": "XmasTree", "fbx": "Assets/Hallow/Art/Nature/XmasTree/XmasTree.fbx",
                               "materials": mats})
    if PREVIEW:
        snow.hide_render = True
        hw.render_views(os.path.join(PREVIEW, "Xmas"), views=("front", "side"), res=900)


build_pine()
build_trees()
build_xmas()
os.makedirs(OUT, exist_ok=True)
with open(f"{OUT}/nature_manifest.json", "w") as fh:
    json.dump(manifest, fh, indent=1)
print("NATURE DONE")
