"""Hallow character pipeline: user GLB -> rigged + animated FBX for Unity.

blender -b -P build_characters.py -- [--sheet <dir>] [Key ...]
Keys: PlayerFemale PlayerHarry Walker Tank Spitter Boss (default: all)

Output per character (Assets/Hallow/Art/Characters/<Folder>/):
  <Folder>.fbx         mesh(es) + skeleton + every animation clip
  Textures/*           textures written byte-for-byte from the GLB
  anim_meta.json       clip lengths, loop flags, events, ground speed
The GLB files in Asset/ are only read.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy  # noqa: E402
import numpy as np  # noqa: E402
from mathutils import Vector  # noqa: E402

import anim_lib as A  # noqa: E402
import hw_common as hw  # noqa: E402
import landmarks as LM  # noqa: E402
import make_lods  # noqa: E402
import rig_static as rs  # noqa: E402

FACING_FIX = {"Spitter": -90, "Boss": -90}
LOD_KEYS = {"Walker", "Tank"}


def prepare(key):
    src, _, height = hw.MODELS[key]
    hw.reset_scene()
    bpy.context.scene.render.fps = A.FPS
    hw.import_glb(src)
    if key == "Tank":
        arm = rs.tank_rebuild()
        hw.normalize_height(height)
        body = rs.join_meshes()
    elif key in ("Spitter", "Boss"):
        hw.flatten_and_apply()
        hw.rotate_z(FACING_FIX[key])
        hw.normalize_height(height)
        body = rs.join_meshes()
        verts = rs.all_verts([body])
        rep = []
        lm = LM.refine(LM.SPITTER if key == "Spitter" else LM.BOSS, verts, report=rep)
        arm = rs.build_armature(lm)
        rs.skin_via_proxy(body, arm)
    else:
        arm = hw.flatten_and_apply()
        hips = next((b.name for b in arm.data.bones if "Hips" in b.name), None)
        if hips:
            hw.align_action_to_rest(arm, hips)
        hw.normalize_height(height)
        rs.strip_bone_names(arm)
        body = rs.join_meshes()
    arm.name = "Armature"
    arm.data.name = "Armature"
    return arm, body


def clips_for(key):
    if key.startswith("Player"):
        return A.player_clips()
    return A.zombie_clips(key)


def save_textures(tex_dir):
    os.makedirs(tex_dir, exist_ok=True)
    used = set()
    for img in bpy.data.images:
        if img.type != "IMAGE" or img.packed_file is None:
            continue
        data = bytes(img.packed_file.data)
        ext = ".png" if data[:4] == b"\x89PNG" else ".jpg" if data[:2] == b"\xff\xd8" else ".png"
        base = "".join(ch if ch.isalnum() or ch in "-_" else "_" for ch in img.name.rsplit(".", 1)[0]) or "tex"
        name, i = base, 1
        while name.lower() in used:
            i += 1
            name = f"{base}_{i}"
        used.add(name.lower())
        path = os.path.join(tex_dir, name + ext).replace("\\", "/")
        with open(path, "wb") as fh:
            fh.write(data)
        img.filepath = path
        img.unpack(method="REMOVE")


def export_fbx(arm, path):
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    for o in bpy.context.scene.objects:
        if o.type == "MESH" and o.parent == arm:
            o.select_set(True)
    if arm.animation_data:
        arm.animation_data.action = None
    A.reset_pose(arm)
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={"ARMATURE", "MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z", axis_up="Y", use_space_transform=True, bake_space_transform=False,
        use_mesh_modifiers=False, mesh_smooth_type="FACE", use_tspace=False,
        add_leaf_bones=False, primary_bone_axis="Y", secondary_bone_axis="X",
        armature_nodetype="NULL", use_armature_deform_only=False,
        bake_anim=True, bake_anim_use_all_bones=True, bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=True, bake_anim_force_startend_keying=True,
        bake_anim_step=1.0, bake_anim_simplify_factor=0.0,
        path_mode="RELATIVE", embed_textures=False,
    )


# ------------------------------------------------------------------ preview

def _np_image(path):
    img = bpy.data.images.load(path)
    w, h = img.size
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    bpy.data.images.remove(img)
    return px.reshape(h, w, 4)


def render_sheet(arm, body_objs, out_path, samples=5, res=200):
    """One row per clip, `samples` frames each, 3/4 view. For checking only."""
    scn = bpy.context.scene
    scn.render.engine = "BLENDER_WORKBENCH"
    scn.display.shading.light = "STUDIO"
    scn.display.shading.color_type = "TEXTURE"
    scn.display.shading.show_xray = False
    scn.render.resolution_x = res
    scn.render.resolution_y = res
    if scn.world is None:
        scn.world = bpy.data.worlds.new("W")
    h = max(rs.all_verts(body_objs)[:, 2].max(), 1.0)
    cam = hw._ensure_camera()
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = h * 1.25
    d = Vector((0.75, -0.65, 0.25)).normalized()
    c = Vector((0, 0.2, h * 0.5))
    cam.location = c + d * 8
    cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
    cam.data.clip_end = 30
    tmp = os.path.join(os.path.dirname(out_path), "_frame.png")
    acts = [a for a in bpy.data.actions if a.use_fake_user]
    rows = []
    for act in acts:
        arm.animation_data.action = act
        f0, f1 = act.frame_range
        row = []
        for i in range(samples):
            f = int(round(f0 + (f1 - f0) * i / max(samples - 1, 1)))
            scn.frame_set(f)
            scn.render.filepath = tmp
            bpy.ops.render.render(write_still=True)
            row.append(_np_image(tmp))
        rows.append(np.concatenate(row, axis=1))
        print(f"[sheet] row {len(rows)}: {act.name}")
    sheet = np.concatenate(rows[::-1], axis=0)  # blender pixel rows are bottom-up
    hh, ww = sheet.shape[:2]
    out = bpy.data.images.new("sheet", ww, hh, alpha=True)
    out.pixels.foreach_set(sheet.ravel())
    out.filepath_raw = out_path
    out.file_format = "PNG"
    out.save()
    os.remove(tmp)
    arm.animation_data.action = None


# ------------------------------------------------------------------ main

def build(key, sheet_dir=None):
    folder = hw.MODELS[key][1]
    out_dir = f"{hw.UNITY_ART}/Characters/{folder}"
    os.makedirs(out_dir, exist_ok=True)
    arm, body = prepare(key)
    # keep the user's own mocap idle (walker) under a clear name
    for act in list(bpy.data.actions):
        if act.name == "mixamo.com":
            act.name = "IdleMocap"
            act.use_fake_user = True
    meta = A.bake_all(arm, clips_for(key), meta_path=f"{out_dir}/anim_meta.json",
                      extra_meta={"character": folder, "source": hw.MODELS[key][0]})
    print(f"[{key}] clips: " + ", ".join(f"{k}({v['seconds']}s, v={v['groundSpeed']})" for k, v in meta["clips"].items()))
    if key in LOD_KEYS:
        make_lods.add_lods(body)
    save_textures(f"{out_dir}/Textures")
    if sheet_dir:
        os.makedirs(sheet_dir, exist_ok=True)
        render_sheet(arm, [o for o in bpy.context.scene.objects if o.type == "MESH" and o.name.endswith(("Body", "LOD0"))],
                     f"{sheet_dir}/{key}_sheet.png")
    export_fbx(arm, f"{out_dir}/{folder}.fbx")
    tris = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in bpy.context.scene.objects if o.type == "MESH")
    print(f"[{key}] exported {out_dir}/{folder}.fbx bones={len(arm.data.bones)} tris(all LODs)={tris}")


def main():
    args = hw.script_args()
    sheet = None
    if "--sheet" in args:
        i = args.index("--sheet")
        sheet = args[i + 1]
        args = args[:i] + args[i + 2:]
    keys = args or list(hw.MODELS.keys())
    for k in keys:
        build(k, sheet)
    print("BUILD DONE")


main()
