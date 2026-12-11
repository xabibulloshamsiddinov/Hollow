"""Render front/side previews of every source model after flatten + normalize.

blender -b -P preview_all.py -- <out_dir> [model_key ...]
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy  # noqa: E402
import hw_common as hw  # noqa: E402

args = hw.script_args()
out_dir = args[0]
keys = args[1:] or list(hw.MODELS.keys())
os.makedirs(out_dir, exist_ok=True)

for key in keys:
    src, _, target_h = hw.MODELS[key]
    hw.reset_scene()
    hw.import_glb(src)
    arm = hw.flatten_and_apply()
    s = hw.normalize_height(target_h)
    lo, hi = hw.world_bbox(hw.meshes())
    print(f"[{key}] scale={s:.5f} bbox lo={tuple(round(x, 3) for x in lo)} hi={tuple(round(x, 3) for x in hi)}")
    print(f"[{key}] meshes={len(hw.meshes())} armature={arm.name if arm else None} "
          f"bones={len(arm.data.bones) if arm else 0} actions={[(a.name, tuple(a.frame_range)) for a in bpy.data.actions]}")
    if arm:
        for line in hw.bone_report(arm, 40):
            print(f"[{key}]   {line}")
    hw.render_views(os.path.join(out_dir, key), views=("front", "side"), res=512)
print("PREVIEW DONE")
