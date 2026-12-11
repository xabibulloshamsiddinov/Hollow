"""Print what is inside the Nature GLBs and render previews (read-only on the sources).

blender -b -P inspect_nature.py -- <out_dir>
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy  # noqa: E402
import hw_common as hw  # noqa: E402

out_dir = hw.script_args()[0]
os.makedirs(out_dir, exist_ok=True)
for key, src in (("Pine", "Nature/pine_tree.glb"), ("TreeAnim", "Nature/tree_animate.glb"),
                 ("Xmas", "Nature/spec/xmas_tree_-_cartoonish__stylized..glb")):
    hw.reset_scene()
    hw.import_glb(src)
    ms = hw.meshes()
    print(f"[{key}] objects={len(bpy.context.scene.objects)} meshes={len(ms)}")
    for o in ms[:6]:
        sk = o.data.shape_keys
        print(f"[{key}]   {o.name} verts={len(o.data.vertices)} mats={[m.name for m in o.data.materials if m]} "
              f"shapekeys={[k.name for k in sk.key_blocks] if sk else None}")
        if sk and sk.animation_data and sk.animation_data.action:
            act = sk.animation_data.action
            print(f"[{key}]     shape action {act.name} range={tuple(act.frame_range)}")
    for a in bpy.data.actions:
        fcs = hw.action_fcurves(a)
        print(f"[{key}] action {a.name} range={tuple(a.frame_range)} fcurves={len(fcs)} "
              f"paths={sorted(set(fc.data_path for fc in fcs))[:6]}")
    hw.flatten_and_apply()
    lo, hi = hw.world_bbox(hw.meshes())
    print(f"[{key}] bbox lo={tuple(round(x, 3) for x in lo)} hi={tuple(round(x, 3) for x in hi)}")
    mats = {}
    for o in hw.meshes():
        for m in o.data.materials:
            if m:
                mats[m.name] = mats.get(m.name, 0) + 1
    print(f"[{key}] materials={mats}")
    print(f"[{key}] fps={bpy.context.scene.render.fps} images={[i.name for i in bpy.data.images]}")
    hw.render_views(os.path.join(out_dir, key), views=("front", "side"), res=512)
print("INSPECT DONE")
