"""Shared helpers for the Hallow Blender pipeline (Blender 5.2, run headless).

Every script imports the user's GLB files from D:/mine/Hallow/Asset read-only;
the originals are never written to.
"""
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

ROOT = "D:/mine/Hallow"
ASSET_SRC = ROOT + "/Asset"
UNITY_ART = ROOT + "/Assets/Hallow/Art"

MODELS = {
    # key: (source glb, unity folder name, target height in metres or None = keep)
    "PlayerFemale": ("player/ready_player_me_female_character.glb", "PlayerFemale", None),
    "PlayerHarry": ("player/ready_player_me_harry_potter.glb", "PlayerHarry", None),
    "Walker": ("zombie/toxic_zombie_4_idle_animated.glb", "ZombieWalker", 1.80),
    "Tank": ("zombie/zombie___police_officer_re2.glb", "ZombieTank", 1.85),
    "Spitter": ("zombie/zombie_sniper.glb", "ZombieSpitter", 1.80),
    "Boss": ("zombie/elvis_zombie_rumors.glb", "ZombieBoss", 2.00),
}


def script_args():
    """Arguments after '--' on the blender command line."""
    if "--" in sys.argv:
        return sys.argv[sys.argv.index("--") + 1:]
    return []


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_glb(rel_path):
    """Import a source GLB (read-only) and drop the importer's helper objects
    (the 'Icosphere' bone-shape mesh lives in the glTF_not_exported collection)."""
    path = os.path.join(ASSET_SRC, rel_path)
    bpy.ops.import_scene.gltf(filepath=path)
    for o in list(bpy.context.scene.objects):
        if any(c.name.startswith("glTF_not_exported") for c in o.users_collection):
            bpy.data.objects.remove(o, do_unlink=True)
    for c in list(bpy.data.collections):
        if c.name.startswith("glTF_not_exported"):
            bpy.data.collections.remove(c)
    return list(bpy.context.scene.objects)


def armatures():
    return [o for o in bpy.context.scene.objects if o.type == "ARMATURE"]


def meshes():
    return [o for o in bpy.context.scene.objects if o.type == "MESH"]


def world_bbox(objs):
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    dg = bpy.context.evaluated_depsgraph_get()
    for o in objs:
        if o.type != "MESH":
            continue
        ev = o.evaluated_get(dg)
        me = ev.to_mesh()
        mw = o.matrix_world
        for v in me.vertices:
            p = mw @ v.co
            lo.x, lo.y, lo.z = min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)
            hi.x, hi.y, hi.z = max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)
        ev.to_mesh_clear()
    return lo, hi


def action_fcurves(act):
    """F-curves of an action, for both legacy and layered (Blender 4.4+) actions."""
    out = []
    fcs = getattr(act, "fcurves", None)
    if fcs is not None:
        try:
            out.extend(list(fcs))
        except TypeError:
            pass
    for layer in getattr(act, "layers", []) or []:
        for strip in layer.strips:
            for bag in getattr(strip, "channelbags", []) or []:
                out.extend(list(bag.fcurves))
    seen, uniq = set(), []
    for fc in out:
        if id(fc) not in seen:
            seen.add(id(fc))
            uniq.append(fc)
    return uniq


def _scale_action_locations(factor):
    """Pose-bone location keys are in bone space; they must follow a scale apply."""
    for act in bpy.data.actions:
        for fc in action_fcurves(act):
            if fc.data_path.endswith(".location"):
                for kp in fc.keyframe_points:
                    kp.co.y *= factor
                    kp.handle_left.y *= factor
                    kp.handle_right.y *= factor


def _apply_all(objs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
        bpy.context.view_layer.objects.active = o
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def flatten_and_apply():
    """Remove the Sketchfab empty hierarchy and bake every transform into the data.

    Afterwards: armature + meshes have identity object transforms, meshes are
    parented to the armature (if any), and empties are gone.
    """
    scn = bpy.context.scene
    arms = armatures()
    arm_scale = arms[0].matrix_world.to_scale().x if arms else 1.0

    for o in list(scn.objects):
        if o.parent is not None:
            mw = o.matrix_world.copy()
            o.parent = None
            o.matrix_world = mw

    for o in list(scn.objects):
        if o.type == "EMPTY":
            bpy.data.objects.remove(o, do_unlink=True)

    _apply_all([o for o in scn.objects if o.type in ("MESH", "ARMATURE")])

    if arms and abs(arm_scale - 1.0) > 1e-4:
        _scale_action_locations(arm_scale)

    if arms:
        arm = arms[0]
        for m in meshes():
            m.parent = arm
            m.matrix_parent_inverse = Matrix.Identity(4)
    return arms[0] if arms else None


def _rest_bbox(objs):
    """Bounding box of the meshes in the armature's rest pose."""
    arms = [o for o in objs if o.type == "ARMATURE"]
    saved = [(a, a.data.pose_position) for a in arms]
    for a in arms:
        a.data.pose_position = "REST"
    bpy.context.view_layer.update()
    lo, hi = world_bbox(objs)
    for a, p in saved:
        a.data.pose_position = p
    bpy.context.view_layer.update()
    return lo, hi


def align_action_to_rest(arm, hips_name):
    """Some Sketchfab conversions store an absolute hips translation in the clip
    (the walker's mocap idle keeps its hips ~1.6 m above the rest skeleton).
    Shift the hips location keys so frame 0 stands where the rest pose stands."""
    ad = arm.animation_data
    if not ad or not ad.action:
        return
    objs = [o for o in bpy.context.scene.objects if o.type in ("MESH", "ARMATURE")]
    rlo, rhi = _rest_bbox(objs)
    bpy.context.scene.frame_set(0)
    plo, phi = world_bbox(objs)
    delta = Vector(((rlo.x + rhi.x - plo.x - phi.x) * 0.5, (rlo.y + rhi.y - plo.y - phi.y) * 0.5, rlo.z - plo.z))
    bone = arm.data.bones[hips_name]
    local = bone.matrix_local.to_3x3().inverted() @ delta
    path = f'pose.bones["{hips_name}"].location'
    for fc in action_fcurves(ad.action):
        if fc.data_path == path:
            for kp in fc.keyframe_points:
                kp.co.y += local[fc.array_index]
                kp.handle_left.y += local[fc.array_index]
                kp.handle_right.y += local[fc.array_index]
    bpy.context.view_layer.update()
    print(f"[align] shifted {hips_name} keys by world {tuple(round(v, 3) for v in delta)}")


def normalize_height(target_h):
    """Uniformly scale so the model is target_h tall with feet at z=0, centred on x/y.
    Measured in the rest pose (what the procedural clips start from)."""
    objs = [o for o in bpy.context.scene.objects if o.type in ("MESH", "ARMATURE")]
    lo, hi = _rest_bbox(objs)
    h = hi.z - lo.z
    s = 1.0 if (target_h is None or h <= 1e-6) else target_h / h
    cx, cy = (lo.x + hi.x) * 0.5, (lo.y + hi.y) * 0.5
    m = Matrix.Scale(s, 4) @ Matrix.Translation((-cx, -cy, -lo.z))
    for o in objs:
        if o.parent is None:
            o.matrix_world = m @ o.matrix_world
    _apply_all(objs)
    if abs(s - 1.0) > 1e-4:
        _scale_action_locations(s)
    return s


def rotate_z(deg):
    """Rotate the whole model around world Z (to make it face -Y) and apply."""
    objs = [o for o in bpy.context.scene.objects if o.type in ("MESH", "ARMATURE")]
    r = Matrix.Rotation(math.radians(deg), 4, "Z")
    for o in objs:
        if o.parent is None:
            o.matrix_world = r @ o.matrix_world
    _apply_all(objs)


# ---------------------------------------------------------------- rendering

def _ensure_camera():
    cam = bpy.data.objects.get("PreviewCam")
    if cam is None:
        cd = bpy.data.cameras.new("PreviewCam")
        cam = bpy.data.objects.new("PreviewCam", cd)
        bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    return cam


def render_views(out_prefix, views=("front", "side"), res=640, xray=False):
    """Orthographic workbench renders. 'front' looks at the model from -Y."""
    scn = bpy.context.scene
    scn.render.engine = "BLENDER_WORKBENCH"
    sh = scn.display.shading
    sh.light = "STUDIO"
    sh.color_type = "TEXTURE"
    sh.show_xray = xray
    scn.render.resolution_x = res
    scn.render.resolution_y = res
    if scn.world is None:
        scn.world = bpy.data.worlds.new("W")

    objs = [o for o in scn.objects if o.type == "MESH" and not o.hide_render and not o.name.startswith(("Ruler", "Marker"))]
    lo, hi = world_bbox(objs)
    c = (lo + hi) * 0.5
    size = max(hi.x - lo.x, hi.y - lo.y, hi.z - lo.z) * 1.15
    cam = _ensure_camera()
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = size
    dist = size * 3
    dirs = {
        "front": Vector((0, -1, 0)),
        "back": Vector((0, 1, 0)),
        "side": Vector((1, 0, 0)),
        "left": Vector((-1, 0, 0)),
    }
    files = []
    for v in views:
        d = dirs[v]
        cam.location = c + d * dist
        cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
        cam.data.clip_end = dist * 4
        f = f"{out_prefix}_{v}.png"
        scn.render.filepath = f
        bpy.ops.render.render(write_still=True)
        files.append(f)
    return files


def add_ruler(view="front", height=2.4, half_width=1.0, step=0.1):
    """Yellow tick marks every `step` m (long ones every 0.5 m) placed behind the model.
    front: ticks along X on the floor + along Z at x=-half_width (plane y=+0.7).
    side:  ticks along Y on the floor + along Z at y=-half_width (plane x=-0.7)."""
    mat = bpy.data.materials.get("RulerMat") or bpy.data.materials.new("RulerMat")
    mat.diffuse_color = (1.0, 0.85, 0.0, 1.0)
    objs = []

    def tick(loc, scale):
        bpy.ops.mesh.primitive_cube_add(size=1, location=loc)
        c = bpy.context.active_object
        c.scale = scale
        c.data.materials.append(mat)
        c.name = "Ruler"
        objs.append(c)

    n = int(round(height / step))
    m = int(round(2 * half_width / step))
    for i in range(n + 1):
        big = 0.12 if i % 5 == 0 else 0.05
        if view == "front":
            tick((-half_width, 0.7, i * step), (big, 0.005, 0.004))
        else:
            tick((-0.7, -half_width, i * step), (0.005, big, 0.004))
    for i in range(m + 1):
        big = 0.12 if i % 5 == 0 else 0.05
        u = -half_width + i * step
        if view == "front":
            tick((u, 0.7, 0.0), (0.004, 0.005, big))
        else:
            tick((-0.7, u, 0.0), (0.005, 0.004, big))
    return objs


def remove_ruler():
    for o in list(bpy.context.scene.objects):
        if o.name.startswith("Ruler"):
            bpy.data.objects.remove(o, do_unlink=True)


def bone_report(arm, limit=400):
    out = []
    for b in list(arm.data.bones)[:limit]:
        h = arm.matrix_world @ b.head_local
        out.append(f"{b.name}: ({h.x:.3f},{h.y:.3f},{h.z:.3f}) parent={b.parent.name if b.parent else None}")
    return out
