"""Extra LOD meshes for the crowd zombies. LOD0 is the user's original mesh,
LOD1/LOD2 are decimated copies added next to it (Unity builds a LODGroup from
the *_LOD0/_LOD1/_LOD2 names)."""
import bpy


def add_lods(body, ratios=(0.5, 0.25)):
    base = body.name
    body.name = f"{base}_LOD0"
    out = [body]
    for i, r in enumerate(ratios, start=1):
        dup = body.copy()
        dup.data = body.data.copy()
        dup.name = f"{base}_LOD{i}"
        dup.data.name = dup.name
        for c in body.users_collection:
            c.objects.link(dup)
        bpy.ops.object.select_all(action="DESELECT")
        dup.select_set(True)
        bpy.context.view_layer.objects.active = dup
        if dup.data.shape_keys:
            bpy.ops.object.shape_key_remove(all=True)
        dec = dup.modifiers.new("Decimate", "DECIMATE")
        dec.decimate_type = "COLLAPSE"
        dec.ratio = r
        while dup.modifiers[0] != dec:
            bpy.ops.object.modifier_move_up(modifier=dec.name)
        bpy.ops.object.modifier_apply(modifier=dec.name)
        print(f"[lod] {dup.name}: {len(dup.data.polygons)} faces (ratio {r})")
        out.append(dup)
    return out
