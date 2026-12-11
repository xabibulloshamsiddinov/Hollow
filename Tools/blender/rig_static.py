"""Rigging helpers for the Hallow characters.

* build_armature(): a clean Mixamo-named humanoid skeleton from joint landmarks.
* skin_via_proxy(): automatic weights computed on a voxel-remeshed proxy and
  transferred to the user's original mesh (the original mesh is never decimated).
* tank_rebuild(): the RE2 police model ships a 182-bone rig with four duplicated
  chains and a rest pose that does not match the mesh. Its own skin weights are
  kept: the current pose is baked into the mesh, the 117 weighted groups are
  merged by role into the standard bones, and a clean skeleton is built at the
  original joint positions.
"""
import re

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

import hw_common as hw

# (bone, head landmark, tail landmark, parent)
SIDES = ("Left", "Right")


def _bone_specs():
    specs = [
        ("Hips", "hips", "spine", None),
        ("Spine", "spine", "spine1", "Hips"),
        ("Spine1", "spine1", "spine2", "Spine"),
        ("Spine2", "spine2", "neck", "Spine1"),
        ("Neck", "neck", "head", "Spine2"),
        ("Head", "head", "head_top", "Neck"),
    ]
    for s in SIDES:
        k = s[0]  # L / R
        specs += [
            (f"{s}Shoulder", f"{k}_clav", f"{k}_shoulder", "Spine2"),
            (f"{s}Arm", f"{k}_shoulder", f"{k}_elbow", f"{s}Shoulder"),
            (f"{s}ForeArm", f"{k}_elbow", f"{k}_wrist", f"{s}Arm"),
            (f"{s}Hand", f"{k}_wrist", f"{k}_hand_end", f"{s}ForeArm"),
            (f"{s}UpLeg", f"{k}_hip", f"{k}_knee", "Hips"),
            (f"{s}Leg", f"{k}_knee", f"{k}_ankle", f"{s}UpLeg"),
            (f"{s}Foot", f"{k}_ankle", f"{k}_ball", f"{s}Leg"),
            (f"{s}ToeBase", f"{k}_ball", f"{k}_toe_end", f"{s}Foot"),
        ]
    return specs


BONE_SPECS = _bone_specs()
STANDARD_BONES = [b[0] for b in BONE_SPECS]


def mirror_landmarks(lm):
    """Fill missing R_* landmarks by mirroring L_* across x=0."""
    out = dict(lm)
    for k, v in lm.items():
        if k.startswith("L_"):
            r = "R_" + k[2:]
            if r not in out:
                out[r] = (-v[0], v[1], v[2])
    return out


def build_armature(landmarks, name="Armature"):
    lm = {k: Vector(v) for k, v in landmarks.items()}
    data = bpy.data.armatures.new(name)
    arm = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(arm)
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    ebs = {}
    for bname, h, t, parent in BONE_SPECS:
        eb = data.edit_bones.new(bname)
        eb.head = lm[h]
        eb.tail = lm[t]
        if (eb.tail - eb.head).length < 1e-3:
            eb.tail = eb.head + Vector((0, 0, 0.05))
        ebs[bname] = eb
    for bname, h, t, parent in BONE_SPECS:
        eb = ebs[bname]
        if parent:
            eb.parent = ebs[parent]
            # connect only when the joint coincides (keeps hierarchy clean)
            eb.use_connect = (eb.head - ebs[parent].tail).length < 1e-4
        eb.align_roll(Vector((0, -1, 0)) if abs(eb.vector.normalized().y) < 0.9 else Vector((0, 0, 1)))
    bpy.ops.object.mode_set(mode="OBJECT")
    return arm


def _verts_np(obj):
    n = len(obj.data.vertices)
    co = np.empty(n * 3, dtype=np.float64)
    obj.data.vertices.foreach_get("co", co)
    co = co.reshape(n, 3)
    mw = np.array(obj.matrix_world)
    return co @ mw[:3, :3].T + mw[:3, 3]


def all_verts(objs=None):
    objs = objs or hw.meshes()
    return np.concatenate([_verts_np(o) for o in objs if o.type == "MESH"])


def slab_centroid(verts, x0, z0, dx=0.12, dz=0.025, y0=None, dy=None):
    """Centroid of vertices in a horizontal slab around (x0, z0) - for vertical limbs/torso."""
    m = (np.abs(verts[:, 2] - z0) < dz) & (np.abs(verts[:, 0] - x0) < dx)
    if y0 is not None and dy is not None:
        m &= np.abs(verts[:, 1] - y0) < dy
    if not m.any():
        return None
    sel = verts[m]
    lo, hi = sel.min(axis=0), sel.max(axis=0)
    return (lo + hi) * 0.5  # bbox centre is more robust than mean on uneven density


def sphere_centroid(verts, p, r=0.07):
    d = np.linalg.norm(verts - np.array(p), axis=1)
    m = d < r
    if not m.any():
        return None
    sel = verts[m]
    return (sel.min(axis=0) + sel.max(axis=0)) * 0.5


# ----------------------------------------------------------------- skinning

def join_meshes(name="Body"):
    ms = hw.meshes()
    if not ms:
        return None
    bpy.ops.object.select_all(action="DESELECT")
    for m in ms:
        m.select_set(True)
    bpy.context.view_layer.objects.active = ms[0]
    if len(ms) > 1:
        bpy.ops.object.join()
    body = bpy.context.view_layer.objects.active
    body.name = name
    body.data.name = name
    return body


def _clean_weights(mesh, limit=4):
    bpy.ops.object.select_all(action="DESELECT")
    mesh.select_set(True)
    bpy.context.view_layer.objects.active = mesh
    bpy.ops.object.vertex_group_limit_total(limit=limit)
    bpy.ops.object.vertex_group_normalize_all(lock_active=False)


def _attach(mesh, arm):
    mesh.parent = arm
    mesh.matrix_parent_inverse = arm.matrix_world.inverted()
    mod = next((m for m in mesh.modifiers if m.type == "ARMATURE"), None)
    if mod is None:
        mod = mesh.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    mod.use_vertex_groups = True


def skin_via_proxy(mesh, arm, voxel=0.02, target_faces=30000):
    """Bone-heat weights on a watertight voxel proxy, transferred to `mesh`."""
    bpy.ops.object.select_all(action="DESELECT")
    proxy = mesh.copy()
    proxy.data = mesh.data.copy()
    proxy.name = "WeightProxy"
    bpy.context.scene.collection.objects.link(proxy)
    proxy.vertex_groups.clear()
    proxy.modifiers.clear()
    if proxy.data.shape_keys:
        proxy.shape_key_clear()
    proxy.data.remesh_voxel_size = voxel
    bpy.context.view_layer.objects.active = proxy
    proxy.select_set(True)
    bpy.ops.object.voxel_remesh()
    faces = len(proxy.data.polygons)
    if faces > target_faces:
        dec = proxy.modifiers.new("Dec", "DECIMATE")
        dec.ratio = target_faces / faces
        bpy.ops.object.modifier_apply(modifier=dec.name)
    print(f"[rig] proxy faces {faces} -> {len(proxy.data.polygons)}")

    # automatic weights on the proxy
    bpy.ops.object.select_all(action="DESELECT")
    proxy.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.parent_set(type="ARMATURE_AUTO")
    empty_groups = [g.name for g in proxy.vertex_groups if not _group_has_weights(proxy, g.index)]
    if empty_groups:
        print("[rig] WARNING bone heat left empty groups:", empty_groups)

    # transfer to the original mesh
    for name in STANDARD_BONES:
        if mesh.vertex_groups.get(name) is None:
            mesh.vertex_groups.new(name=name)
    dt = mesh.modifiers.new("WeightTransfer", "DATA_TRANSFER")
    dt.object = proxy
    dt.use_vert_data = True
    dt.data_types_verts = {"VGROUP_WEIGHTS"}
    dt.vert_mapping = "POLYINTERP_NEAREST"
    dt.layers_vgroup_select_src = "ALL"
    dt.layers_vgroup_select_dst = "NAME"
    bpy.ops.object.select_all(action="DESELECT")
    mesh.select_set(True)
    bpy.context.view_layer.objects.active = mesh
    # move to the top of the stack and apply
    while mesh.modifiers[0] != dt:
        bpy.ops.object.modifier_move_up(modifier=dt.name)
    bpy.ops.object.modifier_apply(modifier=dt.name)
    bpy.data.objects.remove(proxy, do_unlink=True)

    _fill_unweighted(mesh, arm)
    _clean_weights(mesh)
    _attach(mesh, arm)


def _group_has_weights(obj, gi):
    for v in obj.data.vertices:
        for g in v.groups:
            if g.group == gi and g.weight > 1e-4:
                return True
    return False


def _fill_unweighted(mesh, arm):
    """Any vertex left without weights gets the nearest bone segment."""
    segs = []
    for b in arm.data.bones:
        segs.append((b.name, np.array(arm.matrix_world @ b.head_local), np.array(arm.matrix_world @ b.tail_local)))
    verts = _verts_np(mesh)
    fixed = 0
    for v in mesh.data.vertices:
        if any(g.weight > 1e-4 for g in v.groups):
            continue
        p = verts[v.index]
        best, bd = None, 1e9
        for name, a, b in segs:
            ab = b - a
            t = np.clip(np.dot(p - a, ab) / max(np.dot(ab, ab), 1e-9), 0, 1)
            d = np.linalg.norm(a + ab * t - p)
            if d < bd:
                best, bd = name, d
        mesh.vertex_groups[best].add([v.index], 1.0, "REPLACE")
        fixed += 1
    if fixed:
        print(f"[rig] filled {fixed} unweighted vertices with nearest bone")


# ----------------------------------------------------------------- tank

# metres per raw unit of the RE2 model (19210 raw = ~1.85 m)
TANK_U = 1.85 / 19210.0

# joint positions read from the original rig's posed bone heads (metres)
TANK_LANDMARKS_M = mirror_landmarks({
    "hips": (0.0, 0.007, 0.96), "spine": (0.0, 0.008, 1.06), "spine1": (0.0, 0.012, 1.171),
    "spine2": (0.0, 0.025, 1.345), "neck": (0.0, 0.043, 1.518), "head": (0.0, 0.01, 1.64),
    "head_top": (0.0, 0.0, 1.85),
    "L_clav": (0.037, -0.014, 1.503), "L_shoulder": (0.191, 0.009, 1.464),
    "L_elbow": (0.40, -0.10, 1.31), "L_wrist": (0.433, -0.289, 1.182), "L_hand_end": (0.45, -0.40, 1.14),
    "L_hip": (0.09, 0.0, 0.93), "L_knee": (0.098, -0.004, 0.527), "L_ankle": (0.105, 0.007, 0.097),
    "L_ball": (0.105, -0.106, 0.029), "L_toe_end": (0.105, -0.19, 0.02),
})

TANK_GROUP_RULES = [
    (r"^(head|jaw|eye|cheek|mouth|nose|offsetroot|eyeblow|eyelid)", "Head"),
    (r"^neck", "Neck"),
    (r"^spine_2", "Spine2"),
    (r"^spine_1", "Spine1"),
    (r"^spine_0", "Spine"),
    (r"^(hips|root|cog|null_offset|_rootjoint|r_holster|l_holster)", "Hips"),
    (r"^([lr])_(arm_clavicle|scapula)", "{S}Shoulder"),
    (r"^([lr])_arm_humerus", "{S}Arm"),
    (r"^([lr])_arm_radius", "{S}ForeArm"),
    (r"^([lr])_(arm_wrist|hand|weapon)", "{S}Hand"),
    (r"^([lr])_leg_femur", "{S}UpLeg"),
    (r"^([lr])_leg_tibia", "{S}Leg"),
    (r"^([lr])_leg_ankle", "{S}Foot"),
    (r"^([lr])_leg_ball", "{S}ToeBase"),
]


def tank_role(group_name):
    n = group_name.lower()
    for pat, role in TANK_GROUP_RULES:
        m = re.match(pat, n)
        if m:
            if "{S}" in role:
                return role.replace("{S}", "Left" if m.group(1) == "l" else "Right")
            return role
    return None


def tank_rebuild():
    old_arm = hw.armatures()[0]
    ms = hw.meshes()
    # 1. bake the displayed pose into every mesh
    for m in ms:
        bpy.ops.object.select_all(action="DESELECT")
        m.select_set(True)
        bpy.context.view_layer.objects.active = m
        for mod in list(m.modifiers):
            if mod.type == "ARMATURE":
                bpy.ops.object.modifier_apply(modifier=mod.name)
    # 2. drop the old rig and the empty hierarchy, bake transforms
    for o in list(bpy.context.scene.objects):
        if o.parent is not None:
            mw = o.matrix_world.copy()
            o.parent = None
            o.matrix_world = mw
    bpy.data.objects.remove(old_arm, do_unlink=True)
    for o in list(bpy.context.scene.objects):
        if o.type == "EMPTY":
            bpy.data.objects.remove(o, do_unlink=True)
    hw._apply_all(hw.meshes())
    # 3. merge vertex groups by role (weights summed)
    unmatched = set()
    for m in hw.meshes():
        old = {g.index: g.name for g in m.vertex_groups}
        acc = {}
        for v in m.data.vertices:
            for g in v.groups:
                if g.weight <= 0:
                    continue
                role = tank_role(old[g.group])
                if role is None:
                    unmatched.add(old[g.group])
                    role = "Hips"
                acc.setdefault(role, {}).setdefault(v.index, 0.0)
                acc[role][v.index] += g.weight
        m.vertex_groups.clear()
        for role in STANDARD_BONES:
            vg = m.vertex_groups.new(name=role)
            for vi, w in acc.get(role, {}).items():
                vg.add([vi], min(w, 1.0), "REPLACE")
    if unmatched:
        print("[tank] unmatched groups -> Hips:", sorted(unmatched))
    # 4. clean skeleton at the original joints (raw units)
    lm_raw = {k: (v[0] / TANK_U, v[1] / TANK_U, v[2] / TANK_U) for k, v in TANK_LANDMARKS_M.items()}
    arm = build_armature(lm_raw)
    for m in hw.meshes():
        _attach(m, arm)
    return arm


# ----------------------------------------------------------------- misc

def strip_bone_names(arm):
    """'mixamorig:Hips_00' / 'Hips_66' -> 'Hips'; root joints -> 'Root'.
    Vertex groups are renamed by Blender together with the bones."""
    for b in arm.data.bones:
        n = b.name
        n = n.replace("mixamorig:", "")
        if n.endswith("rootJoint"):
            n = "Root"
        else:
            n = re.sub(r"_\d+$", "", n)
        if n != b.name and n not in arm.data.bones:
            b.name = n
    arm.name = "Armature"
    arm.data.name = "Armature"


def add_markers(arm, radius=0.018):
    """Bright joint spheres + bone sticks for preview renders."""
    mat = bpy.data.materials.get("MarkerMat") or bpy.data.materials.new("MarkerMat")
    mat.diffuse_color = (0.1, 1.0, 0.2, 1.0)
    objs = []
    for b in arm.data.bones:
        h = arm.matrix_world @ b.head_local
        t = arm.matrix_world @ b.tail_local
        bpy.ops.mesh.primitive_uv_sphere_add(radius=radius, location=h, segments=8, ring_count=6)
        s = bpy.context.active_object
        s.data.materials.append(mat)
        s.name = "Marker"
        objs.append(s)
        d = t - h
        if d.length > 1e-4:
            bpy.ops.mesh.primitive_cylinder_add(radius=radius * 0.35, depth=d.length, location=(h + t) * 0.5, vertices=6)
            c = bpy.context.active_object
            c.rotation_mode = "QUATERNION"
            c.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(d.normalized())
            c.data.materials.append(mat)
            c.name = "Marker"
            objs.append(c)
    return objs


def remove_markers():
    for o in list(bpy.context.scene.objects):
        if o.name.startswith("Marker"):
            bpy.data.objects.remove(o, do_unlink=True)
