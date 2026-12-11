"""Prepare the user's weapon models (Asset/spec_assets) for Unity (read-only on the sources).

Hand weapons (rifle, M16, AK-47, the minigun): one mesh each, barrel along +Y (Unity +Z after export),
origin at the pistol grip with the bore 0.11 m above it, scaled to a real length.
The machine gun turret keeps its three parts (Stand, Swivel, Gun) with their pivots, so the turret can
turn and aim with them. Writes Assets/Hallow/Art/Weapons/<Name>/<Name>.fbx + textures and
weapons_manifest.json (materials, muzzle and pivot positions).

blender -b -P build_weapons.py -- [preview_dir]
"""
import json
import math
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy  # noqa: E402
from mathutils import Matrix, Vector  # noqa: E402
import hw_common as hw  # noqa: E402

OUT = hw.UNITY_ART + "/Weapons"
BORE = 0.11  # bore height above the grip origin (metres)
PREVIEW = (hw.script_args() or [None])[0]

# name, source, length (m), grip position from the rear (fraction of the length)
HAND = [
    ("Rifle", "rifle", 1.15, 0.30),
    ("M16", "m16_assault_rifle", 1.0, 0.30),
    ("AK47", "ak_47", 0.88, 0.30),
    ("MachineGun", "machine_gun", 1.25, 0.20),
]


def select_only(objs, active=None):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = active or (objs[0] if objs else None)


def join(objs, name):
    objs = [o for o in objs if o is not None]
    select_only(objs)
    if len(objs) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = name
    o.data.name = name
    return o


def safe(name):
    return re.sub(r"[^A-Za-z0-9_]+", "_", name).strip("_") or "Tex"


def save_textures(tex_dir, prefix):
    """Write packed images next to the FBX; returns {image name: asset path}."""
    os.makedirs(tex_dir, exist_ok=True)
    paths = {}
    for img in bpy.data.images:
        if img.type != "IMAGE" or img.packed_file is None:
            continue
        data = bytes(img.packed_file.data)
        ext = ".png" if data[:4] == b"\x89PNG" else ".jpg" if data[:2] == b"\xff\xd8" else ".png"
        path = os.path.join(tex_dir, f"{prefix}_{safe(img.name)}{ext}").replace("\\", "/")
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
        return n.image
    if n.type == "NORMAL_MAP":
        return linked_image(n.inputs.get("Color"))
    for i in getattr(n, "inputs", []):
        if n.type in ("SEPARATE_COLOR", "SEPRGB", "MIX", "MIX_RGB", "GAMMA", "SEPARATE_RGB"):
            r = linked_image(i)
            if r:
                return r
    return None


def image_channel(sock):
    """(image, channel, factor) feeding a scalar socket: channel 0..2 = R/G/B, 3 = alpha; None if not a texture."""
    if sock is None or not sock.links:
        return None
    link = sock.links[0]
    n, out = link.from_node, link.from_socket.name
    if n.type == "MATH" and n.operation == "MULTIPLY":
        src = next((i for i in n.inputs[:2] if i.links), None)
        k = next((i.default_value for i in n.inputs[:2] if not i.links), 1.0)
        r = image_channel(src)
        return (r[0], r[1], r[2] * k) if r else None
    if n.type == "TEX_IMAGE" and n.image:
        return n.image, 3 if out == "Alpha" else 0, 1.0
    if n.type in ("SEPARATE_COLOR", "SEPRGB", "SEPARATE_RGB"):
        ch = {"Red": 0, "R": 0, "Green": 1, "G": 1, "Blue": 2, "B": 2}.get(out, 0)
        src = n.inputs[0].links[0].from_node if n.inputs[0].links else None
        if src is not None and src.type == "TEX_IMAGE" and src.image:
            return src.image, ch, 1.0
    return None


def metal_smooth_map(bsdf, path):
    """URP metallic map (R = metallic, A = smoothness) from the glTF metallic/roughness texture."""
    import numpy as np
    met, rough = image_channel(bsdf.inputs.get("Metallic")), image_channel(bsdf.inputs.get("Roughness"))
    if rough is None:
        return False
    img = rough[0]
    w, h = img.size
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    px = px.reshape(-1, 4)
    out = np.empty_like(px)
    if met is not None and met[0] == img:
        m = px[:, met[1]] * met[2]
    elif met is not None:
        mp = np.empty(met[0].size[0] * met[0].size[1] * 4, dtype=np.float32)
        met[0].pixels.foreach_get(mp)
        m = mp.reshape(-1, 4)[:, met[1]] * met[2] if met[0].size[:] == img.size[:] else np.full(w * h, 0.5, np.float32)
    else:
        m = np.full(w * h, bsdf.inputs["Metallic"].default_value, np.float32)
    out[:, 0] = out[:, 1] = out[:, 2] = np.clip(m, 0.0, 1.0)
    out[:, 3] = np.clip(1.0 - px[:, rough[1]] * rough[2], 0.0, 1.0)
    res = bpy.data.images.new(os.path.basename(path), w, h, alpha=True, float_buffer=False)
    res.colorspace_settings.name = "Non-Color"
    res.pixels.foreach_set(out.ravel())
    res.filepath_raw = path
    res.file_format = "PNG"
    res.save()
    print(f"[weapons] metal/smooth map {path} metallic~{float(m.mean()):.2f} smooth~{float(out[:, 3].mean()):.2f}")
    return True


def material_info(mat, tex_paths, name, ms_path=None):
    info = {"name": name, "kind": "lit", "color": [0.6, 0.6, 0.62, 1.0], "albedo": "", "normal": "", "metallicMap": "",
            "emission": [0.0, 0.0, 0.0], "smoothness": 0.35, "metallic": 0.5}
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None) if mat.use_nodes else None
    if bsdf is None:
        return info
    bc = bsdf.inputs["Base Color"]
    info["color"] = [round(c, 4) for c in bc.default_value]
    tex = linked_image(bc)
    if tex:
        info["albedo"] = tex_paths.get(tex.name, "")
        info["color"] = [1.0, 1.0, 1.0, 1.0]
    nrm = linked_image(bsdf.inputs.get("Normal"))
    if nrm:
        info["normal"] = tex_paths.get(nrm.name, "")
    rough = bsdf.inputs.get("Roughness")
    if rough is not None and not rough.links:
        info["smoothness"] = round(1.0 - rough.default_value, 3)
    met = bsdf.inputs.get("Metallic")
    if met is not None and not met.links:
        info["metallic"] = round(met.default_value, 3)
    if ms_path and metal_smooth_map(bsdf, ms_path):
        info["metallicMap"] = ms_path[len(hw.ROOT) + 1:]
        info["metallic"], info["smoothness"] = 1.0, 1.0
    alpha = bsdf.inputs.get("Alpha")
    if alpha is not None and not alpha.links and alpha.default_value < 0.95:
        info["kind"] = "glass"
    return info


def rename_materials(prefix):
    """Unique material names per weapon (several Sketchfab files share names like 'Material_42')."""
    out = {}
    for o in hw.meshes():
        for slot in o.material_slots:
            m = slot.material
            if m is None or m.name in out:
                continue
            new = f"{prefix}_{safe(m.name)}"
            out[m.name] = new
    for o in hw.meshes():
        for slot in o.material_slots:
            m = slot.material
            if m is not None and m.name in out:
                m.name = out[m.name]
    return sorted({s.material.name for o in hw.meshes() for s in o.material_slots if s.material})


def world_verts(objs):
    dg = bpy.context.evaluated_depsgraph_get()
    pts = []
    for o in objs:
        ev = o.evaluated_get(dg)
        me = ev.to_mesh()
        mw = o.matrix_world
        pts.extend(mw @ v.co for v in me.vertices)
        ev.to_mesh_clear()
    return pts


def muzzle_axis(pts):
    """(axis index 0/1, +1/-1): the horizontal long axis and the direction of the thin (muzzle) end."""
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    a = 0 if hi.x - lo.x >= hi.y - lo.y else 1
    length = hi[a] - lo[a]

    def zext(sel):
        zs = [p.z for p in pts if sel(p[a])]
        return (max(zs) - min(zs)) if zs else 1e9

    low_end = zext(lambda c: c < lo[a] + 0.06 * length)
    high_end = zext(lambda c: c > hi[a] - 0.06 * length)
    return a, (1 if high_end < low_end else -1), lo, hi


def yaw_to_plus_y(a, sign):
    """Rotation about Z that turns the muzzle direction to +Y (the FBX export below maps Blender +Y to Unity +Z)."""
    if a == 0:
        return math.radians(90.0 if sign > 0 else -90.0)
    return math.radians(0.0 if sign > 0 else 180.0)


def transform_all(objs, m):
    for o in objs:
        o.matrix_world = m @ o.matrix_world
    select_only(objs)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def export(objs, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    select_only(objs)
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z", axis_up="Y", use_space_transform=True, bake_space_transform=False,
        use_mesh_modifiers=False, mesh_smooth_type="FACE", use_tspace=True, colors_type="NONE",
        bake_anim=False, path_mode="RELATIVE", embed_textures=False,
    )
    print(f"[weapons] exported {path}")


manifest = {"weapons": [], "turret": None}

for name, src, length, grip in HAND:
    hw.reset_scene()
    hw.import_glb(f"spec_assets/{src}.glb")
    hw.flatten_and_apply()
    for o in list(hw.meshes()):
        if len(o.data.vertices) == 0:
            bpy.data.objects.remove(o, do_unlink=True)
    body = join(hw.meshes(), name)
    pts = world_verts([body])
    a, sign, lo, hi = muzzle_axis(pts)
    r = Matrix.Rotation(yaw_to_plus_y(a, sign), 4, "Z")
    transform_all([body], r)
    pts = world_verts([body])
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    L = hi.y - lo.y
    s = length / L
    # bore: middle of the muzzle end (+Y); grip: `grip` of the length from the rear (-Y end)
    end = [p for p in pts if p.y > hi.y - 0.04 * L]
    bore_z = (min(p.z for p in end) + max(p.z for p in end)) * 0.5
    bore_x = (min(p.x for p in end) + max(p.x for p in end)) * 0.5
    y_grip = lo.y + grip * L
    m = Matrix.Translation((0.0, 0.0, BORE)) @ Matrix.Scale(s, 4) @ Matrix.Translation((-bore_x, -y_grip, -bore_z))
    transform_all([body], m)
    lo2, hi2 = hw.world_bbox([body])
    muzzle = (hi.y - y_grip) * s
    print(f"[weapons] {name}: axis={'XY'[a]} muzzle={'+' if sign > 0 else '-'} scale={s:.5f} "
          f"bbox lo={tuple(round(v, 3) for v in lo2)} hi={tuple(round(v, 3) for v in hi2)} muzzle={muzzle:.3f}")
    mats = rename_materials(name)
    tex = save_textures(f"{OUT}/{name}/Textures", name)
    infos = [material_info(bpy.data.materials[mn], tex, mn, f"{OUT}/{name}/Textures/{mn}_MetalSmooth.png") for mn in mats]
    export([body], f"{OUT}/{name}/{name}.fbx")
    manifest["weapons"].append({
        "name": name, "fbx": f"Assets/Hallow/Art/Weapons/{name}/{name}.fbx", "length": length,
        "muzzle": round(muzzle, 4), "bore": BORE, "bottom": round(lo2.z, 4), "top": round(hi2.z, 4),
        "materials": infos,
    })
    if PREVIEW:
        hw.render_views(f"{PREVIEW}/weapon_{name}", views=("front", "side"), res=384)

# ---------------------------------------------------------------- the machine gun turret
hw.reset_scene()
hw.import_glb("spec_assets/fixed_machine_gun_turret.glb")
pivots, objs = {}, {}
for o in hw.meshes():
    for key in ("Stand", "Swivel", "MGMain"):
        if o.name.startswith(key + "_"):
            pivots[key] = o.matrix_world.translation.copy()
            objs[key] = o
assert len(objs) == 3, f"turret parts: {sorted(objs)}"
hw.flatten_and_apply()
stand, swivel, gun = objs["Stand"], objs["Swivel"], objs["MGMain"]
for o, key in ((stand, "Stand"), (swivel, "Swivel"), (gun, "Gun")):
    o.name = key
parts = [stand, swivel, gun]
a, sign, lo, hi = muzzle_axis(world_verts([gun]))
r = Matrix.Rotation(yaw_to_plus_y(a, sign), 4, "Z")
transform_all(parts, r)
for k in pivots:
    pivots[k] = r @ pivots[k]
lo, hi = hw.world_bbox(parts)
height = 1.55
s = height / (hi.z - lo.z)
cx, cy = pivots["Swivel"].x, pivots["Swivel"].y
m = Matrix.Scale(s, 4) @ Matrix.Translation((-cx, -cy, -lo.z))
transform_all(parts, m)
for k in pivots:
    pivots[k] = m @ pivots[k]
gp = world_verts([gun])
ghi_y = max(p.y for p in gp)
gl = ghi_y - min(p.y for p in gp)
end = [p for p in gp if p.y > ghi_y - 0.04 * gl]
bore_z = (min(p.z for p in end) + max(p.z for p in end)) * 0.5
# origins at the pivots, so Unity can turn the parts around them
for o, key in ((stand, "Stand"), (swivel, "Swivel"), (gun, "MGMain")):
    bpy.context.scene.cursor.location = pivots[key] if key != "Stand" else Vector((0.0, 0.0, 0.0))
    select_only([o])
    bpy.ops.object.origin_set(type="ORIGIN_CURSOR")
gun.name = "Gun"
gun.data.name = "Gun"
swivel.data.name = "Swivel"
stand.data.name = "Stand"
mats = rename_materials("Turret")
tex = save_textures(f"{OUT}/Turret/Textures", "Turret")
infos = [material_info(bpy.data.materials[mn], tex, mn, f"{OUT}/Turret/Textures/{mn}_MetalSmooth.png") for mn in mats]
lo, hi = hw.world_bbox(parts)
print(f"[weapons] Turret: scale={s:.5f} bbox lo={tuple(round(v, 3) for v in lo)} hi={tuple(round(v, 3) for v in hi)} "
      f"swivel={tuple(round(v, 3) for v in pivots['Swivel'])} gun={tuple(round(v, 3) for v in pivots['MGMain'])}")
export(parts, f"{OUT}/Turret/Turret.fbx")
gpv = pivots["MGMain"]
manifest["turret"] = {
    "name": "Turret", "fbx": "Assets/Hallow/Art/Weapons/Turret/Turret.fbx", "height": height,
    # Blender (x, y, z) -> Unity (x, z, y) with this export (checked on the imported bounds)
    "swivel": [round(pivots["Swivel"].x, 4), round(pivots["Swivel"].z, 4), round(pivots["Swivel"].y, 4)],
    "gun": [round(gpv.x, 4), round(gpv.z, 4), round(gpv.y, 4)],
    "muzzle": [round(gpv.x, 4), round(bore_z, 4), round(ghi_y, 4)],
    "materials": infos,
}
if PREVIEW:
    hw.render_views(f"{PREVIEW}/weapon_Turret", views=("front", "side"), res=384)

with open(f"{OUT}/weapons_manifest.json", "w", encoding="utf-8") as fh:
    json.dump(manifest, fh, indent=1)
print("WEAPONS DONE")
