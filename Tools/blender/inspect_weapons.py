"""Print what is inside the weapon GLBs (Asset/spec_assets) and render previews (read-only on the sources).

blender -b -P inspect_weapons.py -- <out_dir>
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy  # noqa: E402
import hw_common as hw  # noqa: E402

out_dir = hw.script_args()[0]
os.makedirs(out_dir, exist_ok=True)
for key in ("rifle", "m16_assault_rifle", "ak_47", "machine_gun", "fixed_machine_gun_turret"):
    hw.reset_scene()
    hw.import_glb(f"spec_assets/{key}.glb")
    objs = list(bpy.context.scene.objects)
    ms = hw.meshes()
    tris = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in ms)
    print(f"[{key}] objects={len(objs)} meshes={len(ms)} tris={tris}")
    for o in objs[:40]:
        extra = ""
        if o.type == "MESH":
            extra = f" verts={len(o.data.vertices)} mats={[m.name for m in o.data.materials if m]}"
        print(f"[{key}]   {o.type} {o.name} parent={o.parent.name if o.parent else None} "
              f"loc={tuple(round(v, 3) for v in o.location)} rot={tuple(round(v, 2) for v in o.rotation_euler)} "
              f"scale={tuple(round(v, 3) for v in o.scale)}{extra}")
    for a in bpy.data.actions:
        fcs = hw.action_fcurves(a)
        print(f"[{key}] action {a.name} range={tuple(a.frame_range)} fcurves={len(fcs)} "
              f"paths={sorted(set(fc.data_path for fc in fcs))[:6]}")
    hw.flatten_and_apply()
    lo, hi = hw.world_bbox(hw.meshes())
    print(f"[{key}] bbox lo={tuple(round(x, 3) for x in lo)} hi={tuple(round(x, 3) for x in hi)}")
    for o in hw.meshes():
        olo, ohi = hw.world_bbox([o])
        print(f"[{key}]   part {o.name} lo={tuple(round(x, 3) for x in olo)} hi={tuple(round(x, 3) for x in ohi)}")
    mats = {}
    for o in hw.meshes():
        for m in o.data.materials:
            if m:
                mats[m.name] = mats.get(m.name, 0) + 1
    print(f"[{key}] materials={mats}")
    print(f"[{key}] images={[(i.name, tuple(i.size)) for i in bpy.data.images]}")
    hw.render_views(os.path.join(out_dir, key), views=("front", "side"), res=512)
print("INSPECT DONE")
