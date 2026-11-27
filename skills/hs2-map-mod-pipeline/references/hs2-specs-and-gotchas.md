# Honey Select 2 (HS2) Mod Specifications & Hard-Won Gotchas

## 1. Engine & Scene Constants
- **Unity Version**: `2018.4.11f1` (changeset `7098af2f11ea`, verified in `HoneySelect2_Data/globalgamemanagers`).
- **Color Space**: Linear (`m_ActiveColorSpace = 1`).
  - Serialized `Material` `_Color` values are stored in **sRGB** `[0..1]`; Unity converts to linear on GPU upload.
  - Serialized `_EmissionColor` values are stored in **linear HDR**.
- **World Scale**: **10× meters (decimeters)** — `1.0 meter = 10.0 Unity units`, floor at `Y = 0.0`.
  - Typical room ceiling height: `27–40` units (`2.7–4.0 m`).
  - Character height: `~16–17` units (`1.6–1.7 m`).
- **HS2 Layer Indices**:
  - Layer `8`: `PostProcessing` (Global `PostProcessVolume` objects)
  - Layer `10`: `Chara` / character props
  - Layer `11`: `Map` (ALL map visual meshes, `Map` root, `MapObjectGroup`, and Studio map items)
  - Layer `19`: `CameraCollision` / `MapCol` (map camera/wall colliders)
  - Layer `21`: `Metaball` (`ObiCollider` physics/fluid colliders)

---

## 2. Critical SB3UGS & FBX Gotchas (Must Avoid!)

### Gotcha A: Blender → SB3UGS 100× Scale Factor
- Exporting from Blender with `global_scale=1.0, apply_unit_scale=False, axis_forward='-Z', axis_up='Y'` produces an FBX node scale of `100` (`cm` → `m`) and rotation `-90° X`.
- `SB3Utility.Fbx.Importer` bakes that `100×` node transform directly into vertex positions.
- **Fix**: Scale baked Blender meshes by **`0.1`** before FBX export (`0.1 × 100 = 10.0` exact HS2 decimeters!).
- **Handedness**: Negate `X` on positions/normals/tangents (`(-x, y, z)`) and reverse triangle winding `(i0, i2, i1)` when writing Unity `Mesh` buffers — matches `SB3UGS/Plugins/UnityBase/Replace.cs` (`CreateSkinnedMeshRenderer`).

### Gotcha B: SB3UGS Merges Numeric-Suffixed Mesh Names (UInt16 Overflow!)
- Unity `2018.4` defaults to `m_IndexFormat = 0` (`UInt16`, max `65,534` vertices per `Mesh`).
- `SB3Utility.Fbx.Importer` treats trailing `_<digits>` (`Room_1`, `Room_2`, ..., `Room_10`) as **submeshes of a single `ImportedMesh`**, silently merging them back into one `> 65,534`-vertex mesh!
- **Fix**: ALWAYS split chunks at `<= 14,000` triangles (`<= 42,000` worst-case unshared vertices) AND use **alphabetic suffixes** (`_PartA`, `_PartB`, ..., `_PartAA`) so SB3UGS keeps every chunk separate.

### Gotcha C: `MonoBehaviour` Loading Requires `GetAssetNames(false)`
- `AssetCabinet.LoadComponent()` for `MonoBehaviour` looks up `monoScriptRefs[(int)comp.classID1]`.
- `monoScriptRefs` is **only** populated by `Unity3dEditor.GetAssetNames(false)`!
- **Fix**: ALWAYS call `editor.SwitchCabinet(i); editor.GetAssetNames(false);` on every cabinet BEFORE calling `LoadComponent` on any `MonoBehaviour` (such as `MapInfo`).

### Gotcha D: `AssetBundle.UpdateComponents` Skips `pathID == 0` Assets
- During `UnityParser.WriteArchive()`, `cabinet.UpdatePathIDs(false)` stops at the first non-sequential `pathID` gap, leaving newly created assets at `pathID == 0` when `cabinet.Bundle.UpdateComponents()` runs!
- `UpdateComponents()` ignores `asset.pathID == 0`, producing an **empty `m_PreloadTable`** (breaking prefab/sprite loading in Unity!).
- **Fix**: On non-scene bundles (Item, Thumbnail, MapInfo), explicitly assign sequential `pathID = i + 1` to every component and call `cab.RebuildFindComponent()` BEFORE calling `SaveUnity3d(..., pathIDsMode: 1, ...)`.

### Gotcha E: `SaveUnity3d` LZ4 Divide-By-Zero
- `UnityParser.WriteArchive()` computes `ContentLength % compressionBufSz` when `compressionLevel` is `1` (LZ4) or `2` (LZ4 HC).
- Leaving `compressionBufferSize = 0` crashes with `DivideByZeroException`!
- **Fix**: ALWAYS pass `compressionLevel: 1, compressionBufferSize: 0x20000` (128 KB chunks).

### Gotcha F: `SlimDX.Color4` Constructor Parameter Order
- `new SlimDX.Color4(float alpha, float red, float green, float blue)` puts **Alpha FIRST**, NOT Red!
- **Fix**: Always use explicit object initializers: `new Color4 { Red = r, Green = g, Blue = b, Alpha = a }`.

### Gotcha G: `.NET Framework 4.x ZipArchive` Breaks Sideloader!
- HS2 Sideloader loads `.unity3d` files directly out of `.zipmod` via `AssetBundle.LoadFromFile(zipPath, 0, entryOffset)`, which strictly requires **uncompressed ZIP Store (Compression Method `0`)**.
- In .NET Framework 4.5–4.7.2, `ZipArchive.CreateEntry(name, CompressionLevel.NoCompression)` has a known bug where it still writes **Method `8` (Deflate)** headers!
- **Fix**: Write `.zipmod` using a dedicated pure **ZIP Method 0 (Store)** writer (flags `0x0800` UTF-8, NO bit-3 data descriptor, exact IEEE CRC32, forward slashes `/`), and verify every local file header has `method == 0`.

### Gotcha H: Headless `Texture2D` Without Direct3D11
- SB3UGS `Texture2D.LoadFrom(ImportedTexture)` for `.png` spins up a `SlimDX.Direct3D11.Device` (hardware GPU) which can fail in headless/sandboxed terminals.
- **Fix**: Decode PNG via `System.Drawing.Bitmap`, flip vertically (Unity `Texture2D` is bottom-up), swizzle BGRA→RGBA, write directly into `tex.image_data` with `m_TextureFormat = TextureFormat.RGBA32`, `m_MipCount = 1`, `m_ColorSpace = 1` (sRGB), `m_StreamData = empty`, and remove `.resS` from `Parser.FileInfos`.

### Gotcha I: `LoadedByTypeDefinition` Cloning & `m_GameObject`
- `UClass.CopyTo()` copies `Members[0]` (`m_GameObject`), causing a warning if the source `GameObject` doesn't exist in target context.
- **Fix**: Use `template.parser.type.CopyToRootClass(dest.parser.type)` (skips `Members[0]`), then call `go.AddLinkedComponent(dest)`.

### Gotcha J: Scene Template Gotchas
- **Light Cookie**: Vanilla `japanesestyletoilet.unity3d`'s `Directional Light_01` has `m_Cookie = FlashlightCookie` (a dark gobo mask!). ALWAYS null out `m_Cookie` (`PPtr(null)`).
- **Point Light Bake Mode**: Template `Point Light_01` has `m_Lightmapping = 1` (Mixed) and short `m_Range = 24.8`. Change to `m_Lightmapping = 4` (Realtime), `m_CullingMask = 0xFFFFFFFF`, and wide range (`140–220`).
- **Dark PostProcessing**: Template `ColorGrading` has `postExposure = -1.54`, `brightness = -16`, `contrast = 58`, and `Bloom` has `intensity = 16`. Soften to neutral values (`postExposure = 0`, `brightness = 0`, `contrast = 12`, `saturation = 0`, `Bloom intensity = 0.8`) while keeping `Lut_Default` (`Texture2D`) and `Cubemap` intact so `ColorGrading`, `ReflectionProbe`, and `SunLightInfo` have zero null refs.
- **`PreloadData` Dangling PPtrs**: After removing old template meshes/materials/textures from `Cab0`, filter removed components out of `Cab0`'s `PreloadData.m_Assets` array.

---

## 3. Exact HS2 Sideloader `.zipmod` & Studio CSV Schemas

### Archive Layout (ZIP Method 0 / Store, Forward Slashes `/`, UTF-8 No BOM)
```text
manifest.xml
abdata/map/scene/<slug>.unity3d
abdata/map/list/mapinfo/<slug>.unity3d
abdata/map/thumbnail/<slug>.unity3d
abdata/studio/<slug>/<slug>_item.unity3d
abdata/studio/info/<slug>/Map_<slug>.csv
abdata/studio/info/<slug>/ItemGroup_<slug>.csv
abdata/studio/info/<slug>/ItemCategory_01_<group_id>.csv
abdata/studio/info/<slug>/ItemList_01_<group_id>_<cat_id:D2>.csv
abdata/studio/thumbnails/<group_id:D8>-<cat_id:D8>-<studio_item_name>.png
```

### `manifest.xml`
```xml
<manifest schema-ver="1">
    <guid>com.author.hs2.slug</guid>
    <name>Display Name</name>
    <version>1.0.0</version>
    <author>Author</author>
    <description>Description text.</description>
    <game>Honey Select 2</game>
</manifest>
```

### `Map_<slug>.csv` (Requires 2 Header Rows!)
```csv
MAPMOD,,,
MAPMOD,,,
850,Display Name,map/scene/<slug>.unity3d,<slug>,abdata
```

### `ItemGroup_<slug>.csv` (2-column format auto-converted by HS2 Sideloader)
```csv
ID,Name
85000,Display Name
```

### `ItemCategory_01_<group_id>.csv`
```csv
ID,Name
1,Maps
```

### `ItemList_01_<group_id>_<cat_id:D2>.csv`
```csv
ID,BigCategory,MidCategory,Name,Manifest,Bundle,Object,Child,IsAnime,IsColor,柄,IsColor2,柄,IsColor3,柄,拡縮判定,Emission
8500001,85000,1,Display Name (Full Map),abdata,studio/<slug>/<slug>_item.unity3d,<slug>_item
```

### `MapInfo` `MonoBehaviour` Fields (`abdata/map/list/mapinfo/<slug>.unity3d`)
- `m_Name`: `"<map_id>_<slug>"`
- `param[0]`:
  - `MapNames`: `["<Display Name>", "<Display Name>"]` (JP, EN — stick to ASCII or fonts supported by HS2)
  - `No`: `<map_id>` (e.g., `850`)
  - `AssetBundleName`: `"map/scene/<slug>.unity3d"`
  - `AssetName`: `"<slug>"` (must match filename stem of `m_Container[0].Key = "Assets/<Name>/<slug>.unity"`)
  - `State`: `1`
  - `isOutdoors`: `0` (indoor) or `1` (outdoor)
  - `Draw`: `2` (visible in main-game map selector)
  - `Events`: `[-1, 0, 1, 2, 10, 11, 16, 18, 19, 20, 21, 23, 24, 25, 26, 27, 33]`
  - `ThumbnailManifest_L` / `_S`: `"abdata"`
  - `ThumbnailBundle_L` / `_S`: `"map/thumbnail/<slug>.unity3d"`
  - `ThumbnailAsset_L`: `"sp_map_<map_id>_00"` (`1600×700`)
  - `ThumbnailAsset_S`: `"sp_map_<map_id>_00_s"` (`320×483`)
  - `isADV`: `0`
