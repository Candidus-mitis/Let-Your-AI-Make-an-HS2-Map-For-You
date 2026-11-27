---
name: hs2-map-mod-pipeline
description: >-
  End-to-end pipeline for converting 3D environments or architectural models
  (.blend, .fbx, .obj) into complete, game-loadable Honey Select 2 (HS2)
  Sideloader .zipmod map mods (Main Game Map + Studio NEOV2 Map + Studio NEOV2
  Item) targeting Unity 2018.4.11f1 without requiring Unity Editor installation,
  UAC elevation, or Unity login. Use this skill whenever the user wants to turn
  a 3D scene/model into a Honey Select 2 map, StudioNEOV2 map/item, or HS2
  .zipmod archive, or debug HS2 AssetBundle / Sideloader packaging issues.
---

# Honey Select 2 Map & Studio Item Mod Pipeline

This skill converts any 3D map/model (Blender `.blend`, `.fbx`, etc.) into a
fully verified Honey Select 2 Sideloader `.zipmod` containing:
1. **Streamed Scene AssetBundle** (`abdata/map/scene/<slug>.unity3d`) — playable in **Main Game** and **StudioNEOV2 Map** list.
2. **Studio Item Prefab AssetBundle** (`abdata/studio/<slug>/<slug>_item.unity3d`) — placeable/scalable prop in **StudioNEOV2 Item** list.
3. **Map Thumbnail AssetBundle** (`abdata/map/thumbnail/<slug>.unity3d`) — `1600×700` banner + `320×483` portrait card (`Texture2D` + `Sprite`).
4. **Main Game MapInfo AssetBundle** (`abdata/map/list/mapinfo/<slug>.unity3d`) — `MapInfo` `MonoBehaviour` registration.
5. **Sideloader Metadata & Studio CSVs** (`manifest.xml`, `Map_*.csv`, `ItemGroup_*.csv`, `ItemCategory_*.csv`, `ItemList_*.csv`, `256×256` Studio thumbnail).

All `.unity3d` bundles are compiled natively for **Unity `2018.4.11f1`** using **SB3UGS + 64-bit `csc.exe`** — zero Unity Editor install, zero UAC, zero login, and **never modifies any file in the user's HS2 game folder**.

> For engine constants, scale math, SB3UGS quirks, ZIP Store bug details, and CSV schemas, read [references/hs2-specs-and-gotchas.md](./references/hs2-specs-and-gotchas.md).
> For vanilla HS2 template bundle selection and anatomy, read [references/template-bundles-guide.md](./references/template-bundles-guide.md).

---

## Prerequisites & Workspace Setup

1. **Never modify the user's game folder** (`<HS2_Game_Dir>`). Only **copy** 4 small vanilla `.unity3d` template bundles read-only into a local working directory (e.g., `tools/hs2_templates/`):
   - Scene template: `abdata/map/scene/japanesestyletoilet.unity3d` → `scene_template.unity3d`
   - Prefab/Item template: `abdata/h/h_item/34.unity3d` → `item_template.unity3d`
   - Thumbnail template: `abdata/map/thumbnail/34.unity3d` → `thumbnail_template.unity3d`
   - MapInfo template: `abdata/map/list/mapinfo/34.unity3d` → `mapinfo_template.unity3d`
2. **Tools required (all portable, zero UAC)**:
   - **Blender 4.x portable** (`blender.exe`) for mesh baking, chunk splitting, material extraction, and thumbnail rendering.
   - **SB3UGS v21.0.3+** extracted to `tools/SB3UGS/` (`SB3Utility.dll`, `SlimDX.dll`, `LZ4.dll`, `plugins/UnityBase.dll`, `plugins/UnityPlugin.dll`, `plugins/SB3UtilityFBX.dll`, `plugins/libfbxsdk.dll`, `plugins/SB3UtilityPlugins.dll`, `plugins/SB3UtilityPP.dll`).
   - **64-bit C# compiler**: `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (built into Windows).

---

## Step-by-Step Workflow

### Step 1: Inspect Source 3D Model & Confirm Target Specs
1. Verify the user's HS2 Unity version from `HoneySelect2_Data/globalgamemanagers` (standard HS2 is `2018.4.11f1`).
2. Identify in the source `.blend` / `.fbx`:
   - Visual room/model collections or objects vs. collision meshes vs. helper/camera/rig objects to exclude.
   - Material types: flat PBR colors (`Principled BSDF` / `Emission`) vs. image textures. (For textured models, also export textures to PNG/DDS and wire `_MainTex`/`_BumpMap` via `Texture2D`.)
   - Scale in meters and floor elevation (`Z = 0` in Blender → `Y = 0` in Unity).
   - Pick unique non-colliding IDs:
     - `map_id` (e.g., `850`–`999`, outside official HS2 range `0..60`)
     - `studio_group_id` (e.g., `85000`+)
     - `studio_item_id` (e.g., `8500001`+)
     - `slug` (lowercase ASCII `snake_case`, e.g., `stone_courtyard`)

### Step 2: Export 10× HS2-Ready FBXs & Materials via Blender
Run the bundled Blender script [scripts/export_blender_hs2.py](./scripts/export_blender_hs2.py):

```powershell
& "<blender.exe>" -b "<source.blend>" --python "<skill_dir>\scripts\export_blender_hs2.py" -- `
  --out-dir "<work>\build" `
  --scene "<BlenderSceneName>" `
  --collision-prefixes "07,Collision" `
  --ignore-prefixes "00,08,10,11,12,Camera,Light" `
  --max-tris 14000
```

**Critical invariants enforced by this script**:
- Applies **scale `0.1`** in Blender so `SB3Utility.Fbx.Importer`'s `×100` factor lands at exact **`10.0×` HS2 decimeters** (`1m = 10 Unity units`).
- Triangulates and splits meshes to **`<= 14,000` triangles** per chunk (`<= 42,000` worst-case split verts, strictly below Unity 2018.4's `65,534` UInt16 limit).
- Names chunks with **alphabetic suffixes** (`_PartA`, `_PartB`, ...) — **never** trailing `_1`, `_2`, because `SB3Utility.Fbx.Importer` merges numeric suffixes into a single oversized mesh.
- Exports `materials.json` with exact Linear→sRGB `_Color`, linear `_EmissionColor`, `metallic`, and `glossiness` (`1 - roughness`).

### Step 3: Prepare Thumbnails & Build Config JSON
1. Prepare three PNG thumbnails (render from Blender or crop from preview image):
   - Large map banner: **`1600×700`** PNG (`sp_map_<id>_00.png`)
   - Small map card: **`320×483`** PNG (`sp_map_<id>_00_s.png`)
   - Studio item icon: **`256×256`** PNG (`studio_item_thumb.png`)
2. Create a build config JSON (e.g., `hs2_mod_config.json`):

```json
{
  "slug": "my_custom_map",
  "display_name": "My Custom Map",
  "guid": "com.author.hs2.my_custom_map",
  "version": "1.0.0",
  "author": "Author Name",
  "description": "Custom Honey Select 2 map (Main Game + Studio Map + Studio Item).",
  "map_id": 851,
  "studio_group_id": 85100,
  "studio_category_id": 1,
  "studio_category_name": "Maps",
  "studio_item_id": 8510001,
  "studio_item_name": "My Custom Map (Full Map)",
  "visual_fbx": "C:/path/to/build/hs2_visual_10x.fbx",
  "collision_fbx": "C:/path/to/build/hs2_collision_10x.fbx",
  "materials_json": "C:/path/to/build/materials.json",
  "thumb_large_png": "C:/path/to/build/sp_map_851_00.png",
  "thumb_small_png": "C:/path/to/build/sp_map_851_00_s.png",
  "thumb_studio_png": "C:/path/to/build/studio_item_thumb.png",
  "template_scene": "C:/path/to/templates/scene_template.unity3d",
  "template_item": "C:/path/to/templates/item_template.unity3d",
  "template_thumb": "C:/path/to/templates/thumbnail_template.unity3d",
  "template_mapinfo": "C:/path/to/templates/mapinfo_template.unity3d",
  "work_dir": "C:/path/to/build/work",
  "output_zipmod": "C:/path/to/My_Custom_Map_HS2.zipmod",
  "spawn_zone_prefixes": ["03_", "01_"],
  "light_zone_prefixes": ["02_", "04_", "14_"],
  "ceiling_light_y": 30.0
}
```

### Step 4: Compile & Run the SB3UGS AssetBundle + Zipmod Builder
Compile [scripts/build_hs2_zipmod.cs](./scripts/build_hs2_zipmod.cs) into the `SB3UGS` directory (so native `libfbxsdk.dll` and plugin DLLs resolve cleanly) and execute it:

```powershell
$sb3u = "<path_to_SB3UGS>"
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 `
  /out:"$sb3u\build_hs2_zipmod.exe" `
  /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll `
  /r:"$sb3u\SB3Utility.dll" /r:"$sb3u\SlimDX.dll" `
  /r:"$sb3u\plugins\SB3UtilityPlugins.dll" /r:"$sb3u\plugins\SB3UtilityPP.dll" `
  /r:"$sb3u\plugins\UnityBase.dll" /r:"$sb3u\plugins\UnityPlugin.dll" /r:"$sb3u\plugins\SB3UtilityFBX.dll" `
  "<skill_dir>\scripts\build_hs2_zipmod.cs"

& "$sb3u\build_hs2_zipmod.exe" "<path_to>\hs2_mod_config.json"
```

What the builder automatically handles:
- Verifies all imported meshes are `<= 65,534` vertices and exact 10× scale.
- Ray/clearance-tests the collision mesh to place `start_hpoint` on clear floor (`Y ≈ 0`).
- Strips template toilet/prop geometry, textures, `FlashlightCookie` light gobo, and fog; tunes post-processing (`ColorGrading`/`Bloom`/`Vignette`) and realtime interior `Point Light`s.
- Wires collision mesh to both Layer 19 (`CameraCollision`) and Layer 21 (`ObiCollider` metaball collision).
- Assigns sequential non-zero `pathID`s before saving so `AssetBundle.UpdateComponents()` populates complete `m_PreloadTable` entries.
- Saves all 4 bundles with LZ4 chunk compression (`compressionLevel = 1, compressionBufferSize = 0x20000`).
- Packs the `.zipmod` with a **custom pure ZIP Store (Method 0)** writer (avoiding the .NET 4.x `ZipArchive` Method 8 bug!).

### Step 5: Mandatory Round-Trip Verification
The builder executes Step 7 automatically (or re-run standalone with `--verify-only <config.json>`). Confirm ALL of the following pass with exit code `0`:
1. **Raw ZIP header check**: Every entry in `.zipmod` has `compressionMethod == 0` (Store), forward slashes `/`, valid CRC32, non-zero size.
2. **All 4 `.unity3d` re-opened via `UnityParser`**:
   - Version == `2018.4.11f1`; zero duplicate CAB names across bundles.
   - **Scene**: `m_IsStreamedSceneAssetBundle == true`, `Cab1.References[0]` matches `Cab0`, all meshes `<= 65,534` verts with expected 10× bounds, all materials use `Standard` shader with zero stale template textures, `MeshCollider`s wired (`fileID=1`), lights cookie-free, `Map` root (Layer 11) + `start_hpoint` present.
   - **Studio Item**: `m_IsStreamedSceneAssetBundle == false`, root prefab in `m_Container`, `m_PreloadTable.Count > chunks * 3`, all chunks on Layer 11.
   - **Thumbnails**: Both `1600×700` and `320×483` `Texture2D`s (inline RGBA32, `streamSize == 0`) + matching `Sprite`s (`PreloadTable == 4`).
   - **MapInfo**: `MonoBehaviour` parses cleanly with 1 `param` entry pointing to `map/scene/<slug>.unity3d`, `<slug>`, and both thumbnail sprites.
3. **CSV & Manifest validation**: Inspect `manifest.xml` and all 4 Studio CSVs directly from the final `.zipmod`, and report SHA-256 + file size.

### Step 6: Delivery & Installation
- Deliver the `.zipmod` path to the user — tell them to drop it **without extracting** directly into `<HS2_Game_Dir>\mods\`.
- Note all 3 in-game entry points:
  - **StudioNEOV2 Map**: `Add → Map → <Display Name>`
  - **StudioNEOV2 Item**: `Add → Item → <Display Name> → Maps → <Item Name>`
  - **Main Game Map**: Map selection screen → `<Display Name>` (ID `<map_id>`)
