# Vanilla HS2 Template Bundles Guide

Because SB3UGS constructs Unity `2018.4.11f1` AssetBundles by mutating real Unity-serialized `TypeDefinition` trees and embedded `Shader`/`MonoScript` binaries, always copy 4 small vanilla bundles **read-only** from the user's HS2 installation (`<HS2>\abdata\`) into a local `templates/` folder before building.

> **NEVER edit files inside `<HS2>\abdata\` directly.** Always copy them into your workspace first.

---

## 1. Scene Bundle Template
- **Source**: `abdata/map/scene/japanesestyletoilet.unity3d`
- **Why this template**:
  - Exact Unity `2018.4.11f1` streamed scene (`m_IsStreamedSceneAssetBundle = true`).
  - Contains 2 cabinets:
    - `FileInfos[0]` (`BuildPlayer-JapanesestyleToilet.sharedAssets`): embedded **`Standard` Shader**, `Lut_Default` (`Texture2D`), reflection `Cubemap`, `PostProcessProfile` + effect `MonoBehaviour`s, `MonoScript`s for HS2 map components.
    - `FileInfos[1]` (`BuildPlayer-JapanesestyleToilet`): `Map` root (Layer 11) with `MapVisibleList`, `SunLightInfo`, `LightmapPrefab`; `MapObjectGroup` (Layer 11); `Reflection Probe`; `PostVolume_japan toilet`; `map_JapanesestyleToilet_colgp` (Layer 19); `Directional Light_01` + `Point Light_01`; `hpoint_myRoom` (`HPointList`) + `start_hpoint` (`HPoint`); `metaball_colider` (Layer 21) with two `MeshCollider` + `ObiCollider` objects; `RenderSettings`; empty `LightmapSettings` (zero stale baked lightmaps!).
- **What to KEEP**:
  - `Cab0`: `AssetBundle`, `PreloadData` (pruned of deleted refs), `Standard` `Shader`, `Cubemap`, `Lut_Default` `Texture2D`, all `MonoScript`s & `PostProcessProfile`/effect `MonoBehaviour`s (with softened exposure/bloom).
  - `Cab1`: `Map` + its 3 scripts, `MapObjectGroup`, `Reflection Probe` (resized/recentered), `PostVolume_*`, `colGroup_*` + 1 repurposed `MeshCollider` (Layer 19), `metaball_colider` + 1 repurposed `MeshCollider`+`ObiCollider` (Layer 21), `Directional Light_01` (cookie removed), `Point Light_01` (+ cloned realtime interior lights), `hpoint_myRoom`/`start_hpoint` (moved to verified clear floor), `RenderSettings` (fog off), `LightmapSettings`.
- **What to REMOVE**:
  - `Cab0`: All old toilet `Mesh`es, `Material`s, and `Texture2D`s except `Lut_Default`.
  - `Cab1`: All 6 `N_JapanesestyleToilet_*` visual groups (including `MirrorReflection`), all 6 old `BoxCollider`s, and all extra `metaball_colider` children.

---

## 2. Studio Item Prefab Template
- **Source**: `abdata/h/h_item/34.unity3d`
- **Why this template**:
  - Non-scene prefab bundle (`m_IsStreamedSceneAssetBundle = false`).
  - Has full `TypeDefinition`s for `GameObject`, `Transform`, `Mesh`, `MeshFilter`, `MeshRenderer`, `Material`, `Shader`, `AssetBundle`.
  - Embeds Unity `2018.4.11f1` **`Standard` Shader** and a `Standard` template `Material` (`m_h2_mi_nawa00_01`).
- **Modifications**:
  - Remove `FileInfos[1]` (`.resS`) so all meshes save inline.
  - Rename `FileInfos[0]` to a unique `CAB-<32hex>`.
  - Create root `GameObject` `<slug>_item` (Layer 11) + attach all static chunk children.
  - Remove all old rope components (remove `MonoBehaviour`s before `MonoScript`s).
  - Assign sequential `pathID`s (`1..N`), clear & re-add `m_Container` entry `<slug>_item` → `rootGo`, save with `pathIDsMode = 1` so `m_PreloadTable` builds completely.

---

## 3. Map Thumbnail Bundle Template
- **Source**: `abdata/map/thumbnail/34.unity3d`
- **Why this template**:
  - Contains exact HS2 UI thumbnail sizes and `Sprite` meshes:
    - `sp_map_016_00`: `1600×700` large map banner (`Texture2D` + `Sprite` with native HS2 banner framing)
    - `sp_map_016_00_s`: `320×483` small portrait card (`Texture2D` + `Sprite` full rect)
- **Modifications**:
  - Load all components BEFORE removing `FileInfos[1]` (`.resS`).
  - Rename cabinet to unique `CAB-<32hex>`.
  - Replace pixel data of `sp_map_016_00` and `sp_map_016_00_s` inline as bottom-up `RGBA32` (`m_StreamData = empty`), rename both `Texture2D`s and `Sprite`s to `sp_map_<map_id>_00` / `sp_map_<map_id>_00_s`, randomize `m_RenderDataKey` GUIDs, remove `sp_map_051_00`.
  - Assign sequential `pathID`s, register `AddComponents("sp_map_<id>_00", [sprL, texL])` and `AddComponents("sp_map_<id>_00_s", [sprS, texS])` (**Sprite first** so `UpdateComponents` includes both Texture2D & Sprite in `m_PreloadTable`!).

---

## 4. Main Game MapInfo Template
- **Source**: `abdata/map/list/mapinfo/34.unity3d`
- **Why this template**:
  - Tiny 3-component bundle (`MonoScript` `MapInfo`, `AssetBundle`, `MonoBehaviour` `MapInfo`) with full embedded `TypeDefinition` for HS2's `MapInfo` + `MapInfo+Param` struct.
- **Modifications**:
  - Call `editor.GetAssetNames(false)` BEFORE loading `MapInfo` `MonoBehaviour`.
  - Rename cabinet to unique `CAB-<32hex>`.
  - Resize `param` array to 1 entry and populate `MapNames`, `No`, `AssetBundleName`, `AssetName`, `State`, `isOutdoors`, `Draw`, `Events`, and `Thumbnail*` fields.
  - Assign sequential `pathID`s, register `AddComponent("<map_id>_<slug>", mapInfo)`, save with `pathIDsMode = 1`.
