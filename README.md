<div align="center">

<img src="assets/logo.svg" alt="HS2 Map Mod Pipeline Logo" width="112" height="112" />

# Let Your AI Make an HS2 Map For You

**Turn any 3D environment (`.blend`, `.fbx`, `.obj`) into a complete, verified Honey Select 2 Sideloader `.zipmod` — without installing Unity Editor.**

[![Unity Target](https://img.shields.io/badge/Unity_Target-2018.4.11f1-222222?logo=unity&logoColor=white)](https://github.com/Candidus-mitis/Let-Your-AI-Make-an-HS2-Map-For-You)
[![Blender](https://img.shields.io/badge/Blender-4.x_Portable-F5792A?logo=blender&logoColor=white)](https://www.blender.org/)
[![Platform](https://img.shields.io/badge/Platform-Windows_x64-0078D6?logo=windows&logoColor=white)](#prerequisites)
[![Zero Unity](https://img.shields.io/badge/Unity_Editor-Not_Required-10B981)](#why-use-this-pipeline)
[![License: MIT](https://img.shields.io/badge/License-MIT-6366F1.svg)](LICENSE)

*Works out of the box as an **AI Agent Skill / Antigravity Plugin** or as a **standalone CLI pipeline**.*

</div>

---

## Why Use This Pipeline?

Building custom maps for **Honey Select 2** normally requires tracking down the legacy **Unity `2018.4.11f1`** archive, signing into Unity Hub, configuring project render pipelines, manually fixing decimeter scale, wiring `MapInfo` ScriptableObjects, and debugging silent Sideloader crashes.

This project eliminates the entire Unity Editor setup by combining **Blender 4.x headless export** with **SB3UGS + 64-bit `csc.exe`** to natively assemble, pack, and round-trip verify all 4 Unity `2018.4.11f1` AssetBundles in seconds.

| Pain Point | Traditional Unity 2018.4 Workflow | **HS2 Map Mod Pipeline** |
| :--- | :--- | :--- |
| **Unity 2018.4.11f1 Editor** | Multi-GB install + Unity Hub + account login | **Not required** (portable Blender + SB3UGS + built-in Windows `csc.exe`) |
| **Admin / UAC Elevation** | Usually required for Unity Hub / Editor | **Zero UAC** — 100% portable workspace execution |
| **Game Folder Safety** | Easy to accidentally overwrite files | **Strictly read-only** — never touches your HS2 install directory |
| **10× HS2 Scale & UInt16 Limit** | Manual scaling & mesh splitting | **Automated** (`0.1 × 100 = 10.0×`, `<= 14,000` tris/chunk, letter suffixes) |
| **Sideloader `.zipmod` Packing** | .NET `ZipArchive` silently writes Method 8 | **Custom pure ZIP Store (Method 0)** binary writer + header verifier |
| **Outputs per Build** | Usually manual per mode | **3-in-1**: Main Game Map + StudioNEOV2 Map + StudioNEOV2 Item |
| **Validation** | Launch the game and hope it doesn't crash | **Built-in `--verify-only` round-trip parser** checks all 4 bundles & ZIP headers |

---

## What You Get in a Single `.zipmod`

Drop the output `.zipmod` directly into `<HS2_Game_Dir>\mods\` (no extraction) and unlock all three in-game entry points at once:

- **Main Game Map** — Appears on the main map selection screen with custom `1600×700` banner & `320×483` portrait thumbnails, `MapInfo` registration, floor-cleared `start_hpoint`, camera collision (Layer 19), and `ObiCollider` metaball collision (Layer 21).
- **StudioNEOV2 Map** — Listed under `Add → Map → <Display Name>` with tuned realtime lighting and neutral post-processing.
- **StudioNEOV2 Placeable Item** — Listed under `Add → Item → <Display Name> → Maps → <Item Name>` with `256×256` icon so you can freely move, rotate, or scale the entire architectural scene as a Studio prop.

---

## Architecture & Workflow

```mermaid
flowchart LR
    A["3D Scene<br/>.blend / .fbx / .obj"] --> B["Blender 4.x Headless<br/>export_blender_hs2.py"]
    B -->|"10× FBX (≤14k tris, _PartA..Z)<br/>Collision FBX + materials.json"| C["SB3UGS + csc.exe (x64)<br/>build_hs2_zipmod.cs"]
    T["4 Read-Only Vanilla<br/>HS2 Template Bundles"] -.-> C
    P["3 PNG Thumbnails<br/>1600×700 / 320×483 / 256×256"] -.-> C
    C -->|"4× Unity 2018.4.11f1 LZ4 Bundles<br/>manifest.xml + 4 Studio CSVs"| D["Pure ZIP Store (Method 0)<br/>My_Map_HS2.zipmod"]
    D --> E["Round-Trip Verifier<br/>--verify-only"]
    E -->|"Exit Code 0 ✓"| F["Drop into<br/>HS2/mods/"]
```

---

## 10 Hard-Won Gotchas Already Solved For You

Every subtle failure mode encountered in real HS2 modding is handled automatically and documented in [`skills/hs2-map-mod-pipeline/references/hs2-specs-and-gotchas.md`](skills/hs2-map-mod-pipeline/references/hs2-specs-and-gotchas.md):

| # | Gotcha | How This Pipeline Fixes It |
| :-: | :--- | :--- |
| 1 | **Blender → SB3UGS `100×` scale mismatch** | Exports at `0.1` scale (`0.1 × 100 = 10.0` exact HS2 decimeters) with handedness flip `(-x, y, z)` and reversed winding |
| 2 | **SB3UGS merges numeric suffixes (`_1`, `_2`)** | Splits every mesh at `<= 14,000` triangles and enforces alphabetic suffixes (`_PartA`, `_PartB`...) to guarantee UInt16 safety (`<= 65,534` verts) |
| 3 | **`.NET ZipArchive` Method 8 (Deflate) bug** | Bypasses `ZipArchive` completely with a custom pure **ZIP Store (Method 0)** writer required by HS2 Sideloader's `AssetBundle.LoadFromFile` |
| 4 | **Empty `m_PreloadTable` on new prefabs** | Assigns sequential non-zero `pathID`s + `RebuildFindComponent()` before saving with `pathIDsMode = 1` |
| 5 | **`MonoBehaviour` (`MapInfo`) load failure** | Always invokes `editor.GetAssetNames(false)` per cabinet to populate `monoScriptRefs` before loading `MonoBehaviour`s |
| 6 | **LZ4 `DivideByZeroException` on save** | Explicitly sets `compressionLevel = 1` with `compressionBufferSize = 0x20000` (128 KB chunks) |
| 7 | **`SlimDX.Color4` `(alpha, r, g, b)` trap** | Uses explicit property initializers (`Red`, `Green`, `Blue`, `Alpha`) and Linear→sRGB conversion for `_Color` |
| 8 | **Headless GPU crashes on PNG import** | Decodes PNGs in-memory via `System.Drawing.Bitmap` to bottom-up inline `RGBA32` without spawning a Direct3D11 device |
| 9 | **Dark template lighting & flashlight gobo** | Strips `FlashlightCookie` from `Directional Light_01`, disables fog, converts point lights to realtime wide-range, and neutralizes extreme `ColorGrading` / `Bloom` |
| 10 | **JIT plugin DLL crash before `AssemblyResolve`** | Isolates `AppDomain.AssemblyResolve` + `PATH` setup in `Main()` and enters `[MethodImpl(NoInlining)] RunMain()` cleanly |

---

## Quick Start

### Option 1: Install as an Antigravity Plugin (Recommended)

Clone the repository into your global Antigravity plugins directory:

```powershell
git clone https://github.com/Candidus-mitis/Let-Your-AI-Make-an-HS2-Map-For-You.git "$env:USERPROFILE\.gemini\config\plugins\hs2-map-mod-pipeline"
```

The skill loads automatically on the next turn. Just drop your `.blend` / `.fbx` file into any workspace and prompt:
> *"Convert this `.blend` environment into a Honey Select 2 `.zipmod` map."*

### Option 2: Install as a Workspace Skill (Cross-Agent Compatible)

Copy [`skills/hs2-map-mod-pipeline/`](skills/hs2-map-mod-pipeline/) into any project's `.agents/skills/` folder:

```text
<your-workspace>/
└── .agents/
    └── skills/
        └── hs2-map-mod-pipeline/
```

### Option 3: Run Standalone via CLI (No AI Agent Required)

1. **Copy 4 vanilla HS2 template bundles** (read-only!) from `<HS2_Game_Dir>\abdata\` into a local `templates/` folder (see [`template-bundles-guide.md`](skills/hs2-map-mod-pipeline/references/template-bundles-guide.md)):
   - `map/scene/japanesestyletoilet.unity3d` → `scene_template.unity3d`
   - `h/h_item/34.unity3d` → `item_template.unity3d`
   - `map/thumbnail/34.unity3d` → `thumbnail_template.unity3d`
   - `map/list/mapinfo/34.unity3d` → `mapinfo_template.unity3d`

2. **Export 10× FBXs & `materials.json` from Blender 4.x**:
   ```powershell
   & "<path_to_blender>\blender.exe" -b "my_scene.blend" `
     --python "skills/hs2-map-mod-pipeline/scripts/export_blender_hs2.py" -- `
     --out-dir "C:/hs2_work/build" `
     --collision-prefixes "07,Collision,Col_" `
     --ignore-prefixes "00,Camera,Light,Rig" `
     --max-tris 14000
   ```

3. **Create your config** by copying [`examples/hs2_mod_config.example.json`](examples/hs2_mod_config.example.json) to `hs2_mod_config.json` and updating your map ID, names, and thumbnail paths (`1600×700`, `320×483`, `256×256` PNGs).

4. **Compile & run the builder** (zero warnings under `/warn:4 /warnaserror+`):
   ```powershell
   $sb3u = "<path_to_SB3UGS>"
   & "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /optimize+ `
     /out:"$sb3u\build_hs2_zipmod.exe" `
     /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll `
     /r:"$sb3u\SB3Utility.dll" /r:"$sb3u\SlimDX.dll" `
     /r:"$sb3u\plugins\SB3UtilityPlugins.dll" /r:"$sb3u\plugins\SB3UtilityPP.dll" `
     /r:"$sb3u\plugins\UnityBase.dll" /r:"$sb3u\plugins\UnityPlugin.dll" /r:"$sb3u\plugins\SB3UtilityFBX.dll" `
     "skills/hs2-map-mod-pipeline/scripts/build_hs2_zipmod.cs"

   # Build + automatically run full round-trip verification
   & "$sb3u\build_hs2_zipmod.exe" "hs2_mod_config.json"

   # Or verify any existing .zipmod standalone
   & "$sb3u\build_hs2_zipmod.exe" --verify-only "hs2_mod_config.json"
   ```

5. **Install**: Drop the generated `.zipmod` directly into `<HS2_Game_Dir>\mods\` without unzipping.

---

## Prerequisites

All dependencies are portable and require no elevated privileges:

- **OS**: Windows 64-bit (uses built-in `.NET Framework 4.x` `csc.exe`)
- **Blender**: Blender 4.x portable (tested with Blender `4.3.2`)
- **SB3UGS**: [SB3UGS (`enimaroah-cubic/Sb3UGS`)](https://github.com/enimaroah-cubic/Sb3UGS) `v21.0.3+` extracted locally
- **Game**: A legitimate copy of Honey Select 2 (solely to copy the 4 read-only template bundles listed above)

> **Legal & Copyright Notice**: This repository contains **only** original scripts, documentation, and configuration templates. It does **not** include any copyrighted game assets, `.unity3d` files, 3D models, or third-party binaries.

---

## Repository Structure

```text
hs2-map-mod-pipeline/
├── assets/
│   └── logo.svg                                # Vector emblem for Antigravity UI & README
├── examples/
│   └── hs2_mod_config.example.json             # Ready-to-edit build config template
├── skills/
│   └── hs2-map-mod-pipeline/
│       ├── SKILL.md                            # Main AI agent runbook & workflow
│       ├── references/
│       │   ├── hs2-specs-and-gotchas.md        # Unity 2018.4.11f1 specs, 10 gotchas & CSV schemas
│       │   └── template-bundles-guide.md       # Anatomy of the 4 read-only vanilla HS2 templates
│       └── scripts/
│           ├── export_blender_hs2.py           # Blender 4.x 10× UInt16-safe exporter
│           └── build_hs2_zipmod.cs             # SB3UGS builder, ZIP Store packer & verifier
├── plugin.json                                 # Antigravity Plugin manifest
├── .gitignore
├── LICENSE                                     # MIT License
└── README.md
```

---

## Contributing & Feedback

Issues, pull requests, and improvements (such as automated PBR texture map wiring for `_MainTex` / `_BumpMap` or custom light presets) are welcome! If this saved you from installing Unity 2018.4.11f1, consider giving the repository a ⭐.

---

## License

Released under the [MIT License](LICENSE).
