"""
Generic Blender 4.x -> Honey Select 2 (SB3UGS) 10x Asset Exporter.

Exports:
  - hs2_visual_10x.fbx     : UInt16-safe (<= max_tris per chunk), letter-suffixed chunks at 0.1 scale (0.1 * SB3U 100x = 10x HS2 decimeters)
  - hs2_collision_10x.fbx  : Combined collision mesh at exact same 0.1 -> 10x scale (if collision meshes found; otherwise skips)
  - materials.json         : Exact Blender Principled/Emission PBR values (Linear->sRGB _Color, linear _EmissionColor, metallic, glossiness)

Usage:
  blender.exe -b scene.blend --python export_blender_hs2.py -- ^
    --out-dir "C:/path/to/build" ^
    --scene "SceneName" ^
    --collision-prefixes "07,Collision,Col_" ^
    --ignore-prefixes "00,08,10,11,12,Camera,Light" ^
    --max-tris 14000
"""

import argparse
import json
import os
import sys
import bpy
import bmesh
import mathutils

# Blender FBX (global_scale=1.0, apply_unit_scale=False) x SB3Utility.Fbx.Importer = 100x.
# HS2 uses decimeters (1m = 10 Unity units), so 0.1 * 100 = 10.0 exact HS2 units.
BLENDER_TO_SB3U_HS2_SCALE = 0.1


def parse_args():
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1:]
    else:
        argv = []
    p = argparse.ArgumentParser()
    p.add_argument("--out-dir", required=True)
    p.add_argument("--scene", default="")
    p.add_argument("--collision-prefixes", default="Collision,Col_,07")
    p.add_argument("--ignore-prefixes", default="00,Camera,Light,Rig,Helper")
    p.add_argument("--max-tris", type=int, default=14000)
    p.add_argument("--scale", type=float, default=BLENDER_TO_SB3U_HS2_SCALE)
    return p.parse_args(argv)


def lin_to_srgb(v):
    v = max(0.0, min(1.0, v))
    return 12.92 * v if v <= 0.0031308 else 1.055 * (v ** (1.0 / 2.4)) - 0.055


def idx_to_alpha(n):
    s = ""
    while True:
        s = chr(ord("A") + (n % 26)) + s
        n = n // 26 - 1
        if n < 0:
            return s


def sanitize_group_name(name):
    cleaned = "".join(c if (c.isalnum() or c == "_") else "_" for c in name.strip())
    while "__" in cleaned:
        cleaned = cleaned.replace("__", "_")
    return cleaned.strip("_") or "MapGroup"


def matches_prefix(name, prefixes):
    low = name.lower()
    return any(low.startswith(p) for p in prefixes if p)


def main():
    args = parse_args()
    os.makedirs(args.out_dir, exist_ok=True)

    col_prefixes = [s.strip().lower() for s in args.collision_prefixes.split(",") if s.strip()]
    ign_prefixes = [s.strip().lower() for s in args.ignore_prefixes.split(",") if s.strip()]

    sc = bpy.data.scenes.get(args.scene) if args.scene else bpy.context.scene
    if sc is None:
        raise RuntimeError(f"Blender scene '{args.scene}' not found. Available: {[s.name for s in bpy.data.scenes]}")
    bpy.context.window.scene = sc

    # Unhide all top-level collections so evaluated meshes are present
    for col in sc.collection.children:
        col.hide_viewport = False
        col.hide_render = False
        for lc in bpy.context.view_layer.layer_collection.children:
            if lc.collection == col:
                lc.exclude = False
                lc.hide_viewport = False

    groups = {}
    col_meshes = []
    seen_objs = set()

    def classify_collection(col, top_name):
        if matches_prefix(col.name, col_prefixes):
            for o in col.all_objects:
                if o.type == "MESH" and o.name not in seen_objs:
                    seen_objs.add(o.name)
                    col_meshes.append(o)
            return
        if matches_prefix(col.name, ign_prefixes):
            return
        gname = sanitize_group_name(top_name)
        for o in col.objects:
            if o.type != "MESH" or o.name in seen_objs:
                continue
            seen_objs.add(o.name)
            if matches_prefix(o.name, col_prefixes):
                col_meshes.append(o)
            elif not matches_prefix(o.name, ign_prefixes):
                groups.setdefault(gname, []).append(o)
        for sub in col.children:
            classify_collection(sub, top_name)

    for col in sc.collection.children:
        classify_collection(col, col.name)

    # Also catch loose mesh objects directly in scene master collection
    for o in sc.collection.objects:
        if o.type == "MESH" and o.name not in seen_objs:
            seen_objs.add(o.name)
            if matches_prefix(o.name, col_prefixes):
                col_meshes.append(o)
            elif not matches_prefix(o.name, ign_prefixes):
                groups.setdefault("Root_Geometry", []).append(o)

    depsgraph = bpy.context.evaluated_depsgraph_get()
    depsgraph.update()

    # 1. Export materials.json
    mat_data = {}
    for m in bpy.data.materials:
        r, g, b, a = 0.8, 0.8, 0.8, 1.0
        metallic, roughness = 0.0, 0.6
        em_r, em_g, em_b, em_str = 0.0, 0.0, 0.0, 0.0
        if m.use_nodes and m.node_tree:
            bsdf = next((n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
            if bsdf:
                bc = bsdf.inputs["Base Color"].default_value
                r, g, b, a = float(bc[0]), float(bc[1]), float(bc[2]), float(bc[3])
                metallic = float(bsdf.inputs["Metallic"].default_value)
                roughness = float(bsdf.inputs["Roughness"].default_value)
                if "Alpha" in bsdf.inputs:
                    a = float(bsdf.inputs["Alpha"].default_value)
                if "Emission Color" in bsdf.inputs:
                    ec = bsdf.inputs["Emission Color"].default_value
                    em_r, em_g, em_b = float(ec[0]), float(ec[1]), float(ec[2])
                if "Emission Strength" in bsdf.inputs:
                    em_str = float(bsdf.inputs["Emission Strength"].default_value)
            else:
                em = next((n for n in m.node_tree.nodes if n.type == "EMISSION"), None)
                if em:
                    ec = em.inputs["Color"].default_value
                    r, g, b, a = float(ec[0]), float(ec[1]), float(ec[2]), 1.0
                    em_r, em_g, em_b = r, g, b
                    em_str = float(em.inputs["Strength"].default_value)
        else:
            c = m.diffuse_color
            r, g, b, a = float(c[0]), float(c[1]), float(c[2]), float(c[3])
            metallic, roughness = float(m.metallic), float(m.roughness)

        mat_data[m.name] = {
            "name": m.name,
            "r": round(lin_to_srgb(r), 5),
            "g": round(lin_to_srgb(g), 5),
            "b": round(lin_to_srgb(b), 5),
            "a": round(a, 5),
            "metallic": round(metallic, 4),
            "glossiness": round(max(0.0, min(1.0, 1.0 - roughness)), 4),
            "em_r": round(em_r * em_str, 5),
            "em_g": round(em_g * em_str, 5),
            "em_b": round(em_b * em_str, 5),
        }

    mat_json_path = os.path.join(args.out_dir, "materials.json")
    with open(mat_json_path, "w", encoding="utf-8") as f:
        json.dump(mat_data, f, indent=2)
    print(f"Exported {len(mat_data)} materials -> {mat_json_path}")

    export_col = bpy.data.collections.new("TMP_HS2_EXPORT")
    sc.collection.children.link(export_col)

    def bake_triangulated(src, scale_factor, strip_materials=False):
        eval_obj = src.evaluated_get(depsgraph)
        me = bpy.data.meshes.new_from_object(eval_obj, preserve_all_data_layers=True, depsgraph=depsgraph)
        if strip_materials:
            me.materials.clear()
        mat = mathutils.Matrix.Scale(scale_factor, 4) @ eval_obj.matrix_world
        me.transform(mat)
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.to_mesh(me)
        bm.free()
        if not me.uv_layers:
            me.uv_layers.new(name="UVMap")
        o = bpy.data.objects.new(src.name + "_tmp", me)
        export_col.objects.link(o)
        return o

    def split_oversized_mesh(obj, max_tris):
        if len(obj.data.polygons) <= max_tris:
            return [obj]
        parts = []
        total = len(obj.data.polygons)
        bm_src = bmesh.new()
        bm_src.from_mesh(obj.data)
        bm_src.faces.ensure_lookup_table()
        src_mats = list(obj.data.materials)
        idx = 0
        for start in range(0, total, max_tris):
            end = min(start + max_tris, total)
            bm_sub = bmesh.new()
            vmap = {}
            uv_src = bm_src.loops.layers.uv.active
            uv_dst = bm_sub.loops.layers.uv.new("UVMap")
            for fi in range(start, end):
                f = bm_src.faces[fi]
                new_verts = []
                for v in f.verts:
                    nv = vmap.get(v.index)
                    if nv is None:
                        nv = bm_sub.verts.new(v.co)
                        vmap[v.index] = nv
                    new_verts.append(nv)
                try:
                    nf = bm_sub.faces.new(new_verts)
                    nf.material_index = f.material_index
                    nf.smooth = f.smooth
                    if uv_src:
                        for ls, ld in zip(f.loops, nf.loops):
                            ld[uv_dst].uv = ls[uv_src].uv
                except ValueError:
                    pass
            me = bpy.data.meshes.new(f"{obj.name}_p{idx}")
            bm_sub.to_mesh(me)
            bm_sub.free()
            for sm in src_mats:
                me.materials.append(sm)
            no = bpy.data.objects.new(f"{obj.name}_p{idx}", me)
            export_col.objects.link(no)
            parts.append(no)
            idx += 1
        bm_src.free()
        return parts

    def join_chunk(chunk_name, objs):
        bpy.ops.object.select_all(action="DESELECT")
        for o in objs:
            o.select_set(True)
        bpy.context.view_layer.objects.active = objs[0]
        if len(objs) > 1:
            bpy.ops.object.join()
        joined = bpy.context.view_layer.objects.active
        joined.name = chunk_name
        joined.data.name = chunk_name
        print(f"  Chunk '{chunk_name}': verts={len(joined.data.vertices)}, tris={len(joined.data.polygons)}, mats={len(joined.data.materials)}")
        return joined

    # 2. Export visual meshes in UInt16-safe letter-suffixed chunks
    visual_joined = []
    for g_name in sorted(groups.keys()):
        baked = []
        for src in groups[g_name]:
            b = bake_triangulated(src, args.scale, False)
            if len(b.data.polygons) > 0:
                baked.extend(split_oversized_mesh(b, args.max_tris))
        chunks, cur, cur_t = [], [], 0
        for o in baked:
            t = len(o.data.polygons)
            if cur and (cur_t + t > args.max_tris):
                chunks.append(cur)
                cur = [o]
                cur_t = t
            else:
                cur.append(o)
                cur_t += t
        if cur:
            chunks.append(cur)
        for idx, ch in enumerate(chunks):
            # ALWAYS end with a letter suffix (_PartA, _PartB, ...) when split OR if group name ends in a digit,
            # so SB3Utility.Fbx.Importer never strips trailing _<digits> and merges separate meshes!
            if len(chunks) == 1 and not g_name[-1].isdigit():
                cname = g_name
            else:
                cname = f"{g_name}_Part{idx_to_alpha(idx)}"
            visual_joined.append(join_chunk(cname, ch))

    if not visual_joined:
        raise RuntimeError("No visual meshes exported! Check --scene and --ignore-prefixes.")

    bpy.ops.object.select_all(action="DESELECT")
    for o in visual_joined:
        o.select_set(True)
    bpy.context.view_layer.objects.active = visual_joined[0]

    vis_fbx = os.path.join(args.out_dir, "hs2_visual_10x.fbx")
    bpy.ops.export_scene.fbx(
        filepath=vis_fbx,
        use_selection=True,
        global_scale=1.0,
        apply_unit_scale=False,
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=False,
        mesh_smooth_type="FACE",
        use_tspace=False,
        add_leaf_bones=False,
        bake_anim=False,
    )
    print(f"Exported visual FBX ({len(visual_joined)} chunks): {vis_fbx} ({os.path.getsize(vis_fbx)} bytes)")

    # 3. Export collision FBX (optional if present)
    if col_meshes:
        col_baked = [bake_triangulated(src, args.scale, True) for src in col_meshes]
        col_baked = [o for o in col_baked if len(o.data.polygons) > 0]
        if col_baked:
            col_obj = join_chunk("Map_Collision", col_baked)
            if len(col_obj.data.polygons) > 20000:
                print(f"  [WARN] Map_Collision has {len(col_obj.data.polygons)} tris; decimate if SB3UGS vertex count exceeds 65,534.")
            bpy.ops.object.select_all(action="DESELECT")
            col_obj.select_set(True)
            bpy.context.view_layer.objects.active = col_obj
            col_fbx = os.path.join(args.out_dir, "hs2_collision_10x.fbx")
            bpy.ops.export_scene.fbx(
                filepath=col_fbx,
                use_selection=True,
                global_scale=1.0,
                apply_unit_scale=False,
                apply_scale_options="FBX_SCALE_NONE",
                axis_forward="-Z",
                axis_up="Y",
                use_mesh_modifiers=False,
                mesh_smooth_type="FACE",
                use_tspace=False,
                add_leaf_bones=False,
                bake_anim=False,
            )
            print(f"Exported collision FBX: {col_fbx} ({os.path.getsize(col_fbx)} bytes)")


if __name__ == "__main__":
    main()
