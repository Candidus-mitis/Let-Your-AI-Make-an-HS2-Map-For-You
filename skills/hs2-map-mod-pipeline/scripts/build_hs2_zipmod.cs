// Generic Honey Select 2 (Unity 2018.4.11f1) Map + Studio Item Zipmod Builder & Round-Trip Verifier.
// Compiles cleanly with 64-bit .NET Framework csc.exe against SB3UGS v21.0.3+.
// Usage:
//   build_hs2_zipmod.exe <config.json>
//   build_hs2_zipmod.exe --verify-only <config.json>

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using SlimDX;
using SB3Utility;
using UnityPlugin;
using Mesh = UnityPlugin.Mesh;

class BuildHS2Zipmod
{
    static string Sb3uDir;

    class HeadlessScripting : IScripting
    {
        public string PluginDirectory { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plugins"); } }
        public Dictionary<string, object> Variables { get; private set; }
        public HeadlessScripting() { Variables = new Dictionary<string, object>(); }
        public object RunScript(string command, bool show = true) { return null; }
        public string GetNextVariable(string prefix) { return prefix + "_" + Variables.Count; }
    }

    class ModConfig
    {
        public string slug { get; set; }
        public string display_name { get; set; }
        public string guid { get; set; }
        public string version { get; set; }
        public string author { get; set; }
        public string description { get; set; }
        public int map_id { get; set; }
        public int studio_group_id { get; set; }
        public int studio_category_id { get; set; }
        public string studio_category_name { get; set; }
        public int studio_item_id { get; set; }
        public string studio_item_name { get; set; }
        public string visual_fbx { get; set; }
        public string collision_fbx { get; set; }
        public string materials_json { get; set; }
        public string thumb_large_png { get; set; }
        public string thumb_small_png { get; set; }
        public string thumb_studio_png { get; set; }
        public string template_scene { get; set; }
        public string template_item { get; set; }
        public string template_thumb { get; set; }
        public string template_mapinfo { get; set; }
        public string work_dir { get; set; }
        public string output_zipmod { get; set; }
        public string[] spawn_zone_prefixes { get; set; }
        public string[] light_zone_prefixes { get; set; }
        public float ceiling_light_y { get; set; }
    }

    class MatInfo
    {
        public string name;
        public float r, g, b, a;
        public float metallic;
        public float glossiness;
        public float em_r, em_g, em_b;
    }

    static int Main(string[] args)
    {
        Sb3uDir = AppDomain.CurrentDomain.BaseDirectory;
        string pluginsDir = Path.Combine(Sb3uDir, "plugins");
        Environment.SetEnvironmentVariable("PATH", Sb3uDir + ";" + pluginsDir + ";" + Environment.GetEnvironmentVariable("PATH"));

        var inFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string shortName = new AssemblyName(e.Name).Name;
            if (shortName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;
            if (!inFlight.Add(shortName)) return null;
            try
            {
                string p1 = Path.Combine(Sb3uDir, shortName + ".dll");
                if (File.Exists(p1)) return Assembly.LoadFrom(p1);
                string p2 = Path.Combine(pluginsDir, shortName + ".dll");
                if (File.Exists(p2)) return Assembly.LoadFrom(p2);
            }
            finally { inFlight.Remove(shortName); }
            return null;
        };

        return RunMain(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RunMain(string[] args)
    {
        Report.Log += s =>
        {
            if (!s.Contains("non-Identity transformation") && !s.Contains("is split by material"))
                Console.WriteLine("  [SB3U] " + s);
        };

        if (args.Length < 1)
        {
            Console.WriteLine("Usage: build_hs2_zipmod.exe [--verify-only] <config.json>");
            return 1;
        }

        try
        {
            bool verifyOnly = args[0] == "--verify-only";
            string cfgPath = verifyOnly ? args[1] : args[0];
            var cfg = LoadConfig(cfgPath);
            Gui.Scripting = new HeadlessScripting();

            if (verifyOnly)
            {
                string verifyDir = Path.Combine(cfg.work_dir, "verify_extract");
                if (Directory.Exists(verifyDir)) Directory.Delete(verifyDir, true);
                Directory.CreateDirectory(verifyDir);
                int expectedChunks = 0;
                if (!string.IsNullOrEmpty(cfg.visual_fbx) && File.Exists(cfg.visual_fbx))
                {
                    var visFbx = new SB3Utility.Fbx.Importer(cfg.visual_fbx, false, false, false);
                    expectedChunks = visFbx.MeshList.Count;
                }
                VerifyZipmodAndBundles(cfg, verifyDir, expectedChunks);
            }
            else
            {
                Run(cfg);
            }
            Console.WriteLine("\nALL CHECKS PASSED SUCCESSFULLY!");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FATAL ERROR: " + ex);
            return 1;
        }
    }

    static ModConfig LoadConfig(string path)
    {
        var js = new JavaScriptSerializer();
        var cfg = js.Deserialize<ModConfig>(File.ReadAllText(path, Encoding.UTF8));
        if (string.IsNullOrEmpty(cfg.slug)) throw new Exception("config.slug is required");
        if (cfg.ceiling_light_y <= 0) cfg.ceiling_light_y = 30f;
        if (cfg.studio_category_id <= 0) cfg.studio_category_id = 1;
        if (string.IsNullOrEmpty(cfg.studio_category_name)) cfg.studio_category_name = "Maps";
        if (string.IsNullOrEmpty(cfg.version)) cfg.version = "1.0.0";
        return cfg;
    }

    static void Run(ModConfig cfg)
    {
        string workSub = Path.Combine(cfg.work_dir, "work");
        string stageDir = Path.Combine(cfg.work_dir, "stage");
        string verifyDir = Path.Combine(cfg.work_dir, "verify_extract");

        if (Directory.Exists(workSub)) Directory.Delete(workSub, true);
        if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true);
        if (Directory.Exists(verifyDir)) Directory.Delete(verifyDir, true);
        Directory.CreateDirectory(workSub);
        Directory.CreateDirectory(stageDir);
        Directory.CreateDirectory(verifyDir);

        Console.WriteLine("=== STEP 1: Load Materials & FBX Assets ===");
        var matsJson = LoadMaterials(cfg.materials_json);
        var visFbx = new SB3Utility.Fbx.Importer(cfg.visual_fbx, false, false, false);
        bool hasCol = !string.IsNullOrEmpty(cfg.collision_fbx) && File.Exists(cfg.collision_fbx);
        var colFbx = hasCol ? new SB3Utility.Fbx.Importer(cfg.collision_fbx, false, false, false) : null;

        Vector3 visMin, visMax;
        Dictionary<string, Tuple<Vector3, Vector3>> groupBounds;
        ValidateFbx(visFbx, "Visual", out visMin, out visMax, out groupBounds);

        ImportedMesh colImpMesh = null;
        if (colFbx != null && colFbx.MeshList.Count > 0)
        {
            Vector3 cMin, cMax;
            Dictionary<string, Tuple<Vector3, Vector3>> cBounds;
            ValidateFbx(colFbx, "Collision", out cMin, out cMax, out cBounds);
            colImpMesh = colFbx.MeshList[0];
        }

        Vector3 spawnPos = colImpMesh != null
            ? FindClearSpawnPoint(colImpMesh, groupBounds, cfg.spawn_zone_prefixes)
            : new Vector3((visMin.X + visMax.X) * 0.5f, 0f, (visMin.Z + visMax.Z) * 0.5f);
        Console.WriteLine(string.Format("Verified HPoint spawn position: ({0:F2}, {1:F2}, {2:F2})", spawnPos.X, spawnPos.Y, spawnPos.Z));

        string sceneOut = Path.Combine(stageDir, @"abdata\map\scene\" + cfg.slug + ".unity3d");
        string itemOut = Path.Combine(stageDir, @"abdata\studio\" + cfg.slug + @"\" + cfg.slug + "_item.unity3d");
        string thumbOut = Path.Combine(stageDir, @"abdata\map\thumbnail\" + cfg.slug + ".unity3d");
        string mapInfoOut = Path.Combine(stageDir, @"abdata\map\list\mapinfo\" + cfg.slug + ".unity3d");

        Console.WriteLine("\n=== STEP 2: Build Scene Bundle ===");
        BuildSceneBundle(cfg, Path.Combine(workSub, "scene.unity3d"), sceneOut, visFbx, colImpMesh, matsJson, groupBounds, visMin, visMax, spawnPos);

        Console.WriteLine("\n=== STEP 3: Build Studio Item Bundle ===");
        BuildItemBundle(cfg, Path.Combine(workSub, "item.unity3d"), itemOut, visFbx, matsJson);

        Console.WriteLine("\n=== STEP 4: Build Thumbnail Bundle ===");
        BuildThumbnailBundle(cfg, Path.Combine(workSub, "thumb.unity3d"), thumbOut);

        Console.WriteLine("\n=== STEP 5: Build MapInfo Bundle ===");
        BuildMapInfoBundle(cfg, Path.Combine(workSub, "mapinfo.unity3d"), mapInfoOut);

        Console.WriteLine("\n=== STEP 6: Write Metadata, CSVs & Pack Pure Store .zipmod ===");
        WriteMetadataAndCsvs(cfg, stageDir);
        PackUncompressedZipmod(stageDir, cfg.output_zipmod);
        Console.WriteLine("Created zipmod: " + cfg.output_zipmod + " (" + new FileInfo(cfg.output_zipmod).Length + " bytes)");

        Console.WriteLine("\n=== STEP 7: Round-Trip Verification ===");
        VerifyZipmodAndBundles(cfg, verifyDir, visFbx.MeshList.Count);
    }

    static Dictionary<string, MatInfo> LoadMaterials(string jsonPath)
    {
        var js = new JavaScriptSerializer();
        var raw = js.Deserialize<Dictionary<string, Dictionary<string, object>>>(File.ReadAllText(jsonPath, Encoding.UTF8));
        var res = new Dictionary<string, MatInfo>(StringComparer.Ordinal);
        foreach (var kv in raw)
        {
            var d = kv.Value;
            res[kv.Key] = new MatInfo
            {
                name = kv.Key,
                r = Convert.ToSingle(d["r"]),
                g = Convert.ToSingle(d["g"]),
                b = Convert.ToSingle(d["b"]),
                a = Convert.ToSingle(d["a"]),
                metallic = Convert.ToSingle(d["metallic"]),
                glossiness = Convert.ToSingle(d["glossiness"]),
                em_r = Convert.ToSingle(d["em_r"]),
                em_g = Convert.ToSingle(d["em_g"]),
                em_b = Convert.ToSingle(d["em_b"])
            };
        }
        return res;
    }

    static void ValidateFbx(SB3Utility.Fbx.Importer imp, string label, out Vector3 gmin, out Vector3 gmax, out Dictionary<string, Tuple<Vector3, Vector3>> groupBounds)
    {
        gmin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        gmax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        groupBounds = new Dictionary<string, Tuple<Vector3, Vector3>>();
        int maxV = 0, totalV = 0, totalF = 0;
        string maxName = "";

        foreach (var m in imp.MeshList)
        {
            int mv = 0, mf = 0;
            Vector3 mmin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 mmax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var sm in m.SubmeshList)
            {
                mv += sm.VertexList.Count;
                mf += sm.FaceList.Count;
                foreach (var v in sm.VertexList)
                {
                    Vector3 p = new Vector3(-v.Position.X, v.Position.Y, v.Position.Z);
                    mmin = Vector3.Minimize(mmin, p);
                    mmax = Vector3.Maximize(mmax, p);
                }
            }
            if (mv <= 0 || mv > 65534)
                throw new Exception(label + " mesh '" + m.Name + "' has " + mv + " vertices (must be 1..65534 for Unity 2018.4 UInt16)!");
            if (mv > maxV) { maxV = mv; maxName = m.Name; }
            totalV += mv; totalF += mf;
            gmin = Vector3.Minimize(gmin, mmin);
            gmax = Vector3.Maximize(gmax, mmax);

            string gKey = m.Name;
            int pIdx = gKey.IndexOf("_Part", StringComparison.Ordinal);
            if (pIdx > 0) gKey = gKey.Substring(0, pIdx);
            if (!groupBounds.ContainsKey(gKey)) groupBounds[gKey] = Tuple.Create(mmin, mmax);
            else groupBounds[gKey] = Tuple.Create(Vector3.Minimize(groupBounds[gKey].Item1, mmin), Vector3.Maximize(groupBounds[gKey].Item2, mmax));
        }
        Console.WriteLine(string.Format("  {0}: {1} meshes, {2:N0} verts, {3:N0} tris, maxVerts={4} ({5}), bounds X=[{6:F1},{7:F1}] Y=[{8:F1},{9:F1}] Z=[{10:F1},{11:F1}]",
            label, imp.MeshList.Count, totalV, totalF, maxV, maxName, gmin.X, gmax.X, gmin.Y, gmax.Y, gmin.Z, gmax.Z));
    }

    static Vector3 FindClearSpawnPoint(ImportedMesh colMesh, Dictionary<string, Tuple<Vector3, Vector3>> groupBounds, string[] zonePrefixes)
    {
        var tris = new List<Tuple<Vector3, Vector3, Vector3>>();
        foreach (var sm in colMesh.SubmeshList)
        {
            foreach (var f in sm.FaceList)
            {
                var v0 = sm.VertexList[f.VertexIndices[0]].Position;
                var v1 = sm.VertexList[f.VertexIndices[2]].Position;
                var v2 = sm.VertexList[f.VertexIndices[1]].Position;
                tris.Add(Tuple.Create(new Vector3(-v0.X, v0.Y, v0.Z), new Vector3(-v1.X, v1.Y, v1.Z), new Vector3(-v2.X, v2.Y, v2.Z)));
            }
        }

        var zones = new List<Tuple<Vector3, Vector3>>();
        if (zonePrefixes != null)
        {
            foreach (string pref in zonePrefixes)
                foreach (var kv in groupBounds)
                    if (kv.Key.StartsWith(pref, StringComparison.OrdinalIgnoreCase)) zones.Add(kv.Value);
        }
        if (zones.Count == 0)
            foreach (var kv in groupBounds) zones.Add(kv.Value);

        Vector3 best = new Vector3(0, 0, 0);
        float bestClearance = -1f;
        foreach (var zone in zones)
        {
            for (float x = zone.Item1.X + 8f; x <= zone.Item2.X - 8f; x += 4f)
            {
                for (float z = zone.Item1.Z + 8f; z <= zone.Item2.Z - 8f; z += 4f)
                {
                    bool hasFloor = false;
                    float floorY = 0f;
                    foreach (var t in tris)
                    {
                        float tyMax = Math.Max(t.Item1.Y, Math.Max(t.Item2.Y, t.Item3.Y));
                        float tyMin = Math.Min(t.Item1.Y, Math.Min(t.Item2.Y, t.Item3.Y));
                        if (tyMin > 1.5f || tyMax < -2.0f) continue;
                        if (PointInTriXZ(x, z, t.Item1, t.Item2, t.Item3))
                        {
                            hasFloor = true;
                            floorY = Math.Max(floorY, (t.Item1.Y + t.Item2.Y + t.Item3.Y) / 3f);
                        }
                    }
                    if (!hasFloor) continue;

                    float minDistSq = float.MaxValue;
                    foreach (var t in tris)
                    {
                        float tyMax = Math.Max(t.Item1.Y, Math.Max(t.Item2.Y, t.Item3.Y));
                        float tyMin = Math.Min(t.Item1.Y, Math.Min(t.Item2.Y, t.Item3.Y));
                        if (tyMax < 2.0f || tyMin > 20.0f) continue;
                        float d2 = DistSqPointToTriXZ(x, z, t.Item1, t.Item2, t.Item3);
                        if (d2 < minDistSq) minDistSq = d2;
                    }
                    float cl = (float)Math.Sqrt(minDistSq);
                    if (cl > bestClearance)
                    {
                        bestClearance = cl;
                        best = new Vector3(x, Math.Abs(floorY) < 0.5f ? 0f : floorY, z);
                    }
                }
            }
            if (bestClearance >= 10f) break;
        }
        return best;
    }

    static bool PointInTriXZ(float px, float pz, Vector3 a, Vector3 b, Vector3 c)
    {
        float d1 = (px - b.X) * (a.Z - b.Z) - (a.X - b.X) * (pz - b.Z);
        float d2 = (px - c.X) * (b.Z - c.Z) - (b.X - c.X) * (pz - c.Z);
        float d3 = (px - a.X) * (c.Z - a.Z) - (c.X - a.X) * (pz - a.Z);
        return !(((d1 < 0) || (d2 < 0) || (d3 < 0)) && ((d1 > 0) || (d2 > 0) || (d3 > 0)));
    }

    static float DistSqPointToTriXZ(float px, float pz, Vector3 a, Vector3 b, Vector3 c)
    {
        if (PointInTriXZ(px, pz, a, b, c)) return 0f;
        return Math.Min(DistSqSeg(px, pz, a.X, a.Z, b.X, b.Z), Math.Min(DistSqSeg(px, pz, b.X, b.Z, c.X, c.Z), DistSqSeg(px, pz, c.X, c.Z, a.X, a.Z)));
    }

    static float DistSqSeg(float px, float pz, float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
        float t = l2 > 1e-8f ? Math.Max(0f, Math.Min(1f, ((px - ax) * dx + (pz - az) * dz) / l2)) : 0f;
        float cx = ax + t * dx, cz = az + t * dz;
        return (px - cx) * (px - cx) + (pz - cz) * (pz - cz);
    }

    static void AssignSequentialPathIDs(AssetCabinet cab)
    {
        for (int i = 0; i < cab.Components.Count; i++) cab.Components[i].pathID = i + 1;
        cab.RebuildFindComponent();
    }

    static string UniqueCabName(string seed)
    {
        using (var md5 = MD5.Create())
        {
            byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(seed));
            var sb = new StringBuilder("CAB-");
            for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
            return sb.ToString();
        }
    }

    static Mesh CreateUnityMesh(AssetCabinet targetCab, ImportedMesh impMesh, out List<string> submeshMatNames)
    {
        submeshMatNames = new List<string>(impMesh.SubmeshList.Count);
        int totVerts = 0, totFaces = 0;
        foreach (var sm in impMesh.SubmeshList) { totVerts += sm.VertexList.Count; totFaces += sm.FaceList.Count; submeshMatNames.Add(sm.Material); }
        if (totVerts <= 0 || totVerts > 65534) throw new Exception("Mesh '" + impMesh.Name + "' vert count out of UInt16 range: " + totVerts);

        Mesh uMesh = new Mesh(targetCab);
        uMesh.m_Name = impMesh.Name;
        uMesh.m_BindPose = new List<Matrix>();
        uMesh.m_BoneNameHashes = new List<uint>();
        uMesh.m_RootBoneNameHash = 0;
        uMesh.m_MeshCompression = 0;
        uMesh.m_StreamCompression = 1;
        uMesh.m_IsReadable = true;
        uMesh.m_KeepVertices = true;
        uMesh.m_KeepIndices = true;
        uMesh.m_IndexFormat = 0;
        uMesh.m_MeshUsageFlags = 1;
        uMesh.m_MeshMetrics = new float[] { 1f, 1f };
        uMesh.m_StreamData = new StreamingInfo() { offset = 0, size = 0, path = String.Empty };
        uMesh.m_VertexData = new VertexData((uint)totVerts, false, 1, false, targetCab.VersionNumber);
        uMesh.m_IndexBuffer = new byte[totFaces * 3 * sizeof(ushort)];
        uMesh.m_SubMeshes = new List<SubMesh>(impMesh.SubmeshList.Count);

        Vector3 meshMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 meshMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        using (var vw = new BinaryWriter(new MemoryStream(uMesh.m_VertexData.m_DataSize)))
        using (var iw = new BinaryWriter(new MemoryStream(uMesh.m_IndexBuffer)))
        {
            int vertBase = 0;
            for (int i = 0; i < impMesh.SubmeshList.Count; i++)
            {
                var srcSm = impMesh.SubmeshList[i];
                var sub = new SubMesh { firstByte = (uint)iw.BaseStream.Position, indexCount = (uint)srcSm.FaceList.Count * 3, topology = 0, baseVertex = 0, firstVertex = (uint)vertBase, vertexCount = (uint)srcSm.VertexList.Count };
                Vector3 sMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 sMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

                for (int str = 0; str < uMesh.m_VertexData.m_Streams.Count; str++)
                {
                    var sInfo = uMesh.m_VertexData.m_Streams[str];
                    if (sInfo.channelMask == 0) continue;
                    for (int j = 0; j < srcSm.VertexList.Count; j++)
                    {
                        var v = srcSm.VertexList[j];
                        for (int chn = 0; chn < uMesh.m_VertexData.m_Channels.Count; chn++)
                        {
                            if ((sInfo.channelMask & (1 << chn)) == 0) continue;
                            vw.BaseStream.Position = sInfo.offset + (j + vertBase) * sInfo.stride + uMesh.m_VertexData.m_Channels[chn].offset;
                            switch (chn)
                            {
                                case 0:
                                    Vector3 pos = new Vector3(-v.Position.X, v.Position.Y, v.Position.Z);
                                    vw.Write(pos); sMin = Vector3.Minimize(sMin, pos); sMax = Vector3.Maximize(sMax, pos);
                                    break;
                                case 1:
                                    Vector3 nrm = new Vector3(-v.Normal.X, v.Normal.Y, v.Normal.Z);
                                    if (nrm.LengthSquared() < 1e-8f) nrm = new Vector3(0, 1, 0); else nrm.Normalize();
                                    vw.Write(nrm);
                                    break;
                                case 2:
                                    Vector4 tan = new Vector4(-v.Tangent.X, v.Tangent.Y, v.Tangent.Z, -v.Tangent.W);
                                    if (tan.X * tan.X + tan.Y * tan.Y + tan.Z * tan.Z < 1e-8f) tan = new Vector4(1, 0, 0, 1);
                                    vw.Write(tan);
                                    break;
                                case 4:
                                    vw.Write(v.UV != null && v.UV.Length >= 2 ? v.UV[0] : 0f);
                                    vw.Write(v.UV != null && v.UV.Length >= 2 ? v.UV[1] : 0f);
                                    break;
                            }
                        }
                    }
                }
                sub.localAABB.m_Extent = (sMax - sMin) * 0.5f;
                sub.localAABB.m_Center = sMin + sub.localAABB.m_Extent;
                meshMin = Vector3.Minimize(meshMin, sMin); meshMax = Vector3.Maximize(meshMax, sMax);
                uMesh.m_SubMeshes.Add(sub);
                for (int j = 0; j < srcSm.FaceList.Count; j++)
                {
                    int[] fi = srcSm.FaceList[j].VertexIndices;
                    iw.Write((ushort)(fi[0] + vertBase));
                    iw.Write((ushort)(fi[2] + vertBase));
                    iw.Write((ushort)(fi[1] + vertBase));
                }
                vertBase += srcSm.VertexList.Count;
            }
        }
        uMesh.m_LocalAABB.m_Extent = (meshMax - meshMin) * 0.5f;
        uMesh.m_LocalAABB.m_Center = meshMin + uMesh.m_LocalAABB.m_Extent;
        return uMesh;
    }

    static Material CreateCleanStandardMaterial(AssetCabinet targetCab, Material templateMat, MatInfo info)
    {
        Material mat = new Material(targetCab);
        mat.m_Name = info.name;
        mat.m_Shader = new PPtr<Shader>(templateMat.m_Shader.instance != null ? (Component)templateMat.m_Shader.instance : templateMat.m_Shader.asset, targetCab);
        if (mat.m_Shader.asset == null) { mat.m_Shader.m_FileID = templateMat.m_Shader.m_FileID; mat.m_Shader.m_PathID = templateMat.m_Shader.m_PathID; }

        bool isTrans = info.a < 0.99f;
        bool isEm = (info.em_r + info.em_g + info.em_b) > 0.001f;
        mat.m_ShaderKeywords = new List<string>();
        if (isEm) mat.m_ShaderKeywords.Add("_EMISSION");
        if (isTrans) mat.m_ShaderKeywords.Add("_ALPHABLEND_ON");
        mat.m_LightmapFlags = isEm ? 2u : 4u;
        mat.m_EnableInstancingVariants = true;
        mat.m_DoubleSidedGI = false;
        mat.m_CustomRenderQueue = isTrans ? 3000 : -1;
        mat.stringTagMap = new List<KeyValuePair<FastPropertyName, FastPropertyName>>();
        if (isTrans) mat.stringTagMap.Add(new KeyValuePair<FastPropertyName, FastPropertyName>(new FastPropertyName("RenderType"), new FastPropertyName("Transparent")));
        mat.disabledShaderPasses = new List<string>();

        string[] texSlots = { "_BumpMap", "_DetailAlbedoMap", "_DetailMask", "_DetailNormalMap", "_EmissionMap", "_MainTex", "_MetallicGlossMap", "_OcclusionMap", "_ParallaxMap" };
        foreach (string slot in texSlots)
            mat.m_SavedProperties.m_TexEnvs.Add(new KeyValuePair<FastPropertyName, UnityTexEnv>(new FastPropertyName(slot), new UnityTexEnv(targetCab) { m_Texture = new PPtr<Texture2D>((Component)null), m_Scale = new Vector2(1, 1), m_Offset = new Vector2(0, 0) }));

        var floats = new Dictionary<string, float>
        {
            { "_BumpScale", 1f }, { "_Cutoff", 0.5f }, { "_DetailNormalMapScale", 1f },
            { "_DstBlend", isTrans ? 10f : 0f }, { "_GlossMapScale", info.glossiness }, { "_Glossiness", info.glossiness },
            { "_GlossyReflections", 1f }, { "_Metallic", info.metallic }, { "_Mode", isTrans ? 2f : 0f },
            { "_OcclusionStrength", 1f }, { "_Parallax", 0.02f }, { "_SmoothnessTextureChannel", 0f },
            { "_SpecularHighlights", 1f }, { "_SrcBlend", isTrans ? 5f : 1f }, { "_UVSec", 0f }, { "_ZWrite", isTrans ? 0f : 1f }
        };
        foreach (var kv in floats) mat.m_SavedProperties.m_Floats.Add(new KeyValuePair<FastPropertyName, float>(new FastPropertyName(kv.Key), kv.Value));

        // NOTE: SlimDX.Color4 constructor is (alpha, r, g, b) — ALWAYS use property initializers!
        mat.m_SavedProperties.m_Colors.Add(new KeyValuePair<FastPropertyName, Color4>(new FastPropertyName("_Color"), new Color4 { Red = info.r, Green = info.g, Blue = info.b, Alpha = info.a }));
        mat.m_SavedProperties.m_Colors.Add(new KeyValuePair<FastPropertyName, Color4>(new FastPropertyName("_EmissionColor"), new Color4 { Red = info.em_r, Green = info.em_g, Blue = info.em_b, Alpha = 1f }));
        return mat;
    }

    static GameObject AddStaticMeshObject(AssetCabinet sceneCab, AssetCabinet sharedCab, Transform parent, ImportedMesh impMesh, Dictionary<string, Material> matMap, Material fallbackMat, uint layer)
    {
        List<string> smMats;
        Mesh uMesh = CreateUnityMesh(sharedCab, impMesh, out smMats);
        GameObject go = new GameObject(sceneCab) { m_Name = impMesh.Name, m_Layer = layer, m_Tag = 0, m_isActive = true };
        Transform tr = new Transform(sceneCab) { m_LocalPosition = Vector3.Zero, m_LocalRotation = Quaternion.Identity, m_LocalScale = new Vector3(1, 1, 1) };
        tr.InitChildren(0); go.AddLinkedComponent(tr); parent.AddChild(tr);

        MeshFilter mf = new MeshFilter(sceneCab) { m_Mesh = new PPtr<Mesh>(uMesh, sceneCab) };
        go.AddLinkedComponent(mf);

        MeshRenderer mr = new MeshRenderer(sceneCab);
        mr.m_Enabled = true; mr.m_CastShadows = 1; mr.m_ReceiveShadows = 1; mr.m_DynamicOccludee = 1; mr.m_MotionVectors = 1;
        mr.m_LightProbeUsage = 1; mr.m_ReflectionProbeUsage = 1; mr.m_RenderingLayerMask = 0xFFFFFFFF; mr.m_RendererPriority = 0;
        mr.m_LightmapIndex = -1; mr.m_LightmapTilingOffset = new Vector4(1, 1, 0, 0); mr.m_LightmapTilingOffsetDynamic = new Vector4(1, 1, 0, 0);
        mr.m_Materials = new List<PPtr<Material>>(smMats.Count);
        foreach (string mn in smMats) { Material m; if (mn == null || !matMap.TryGetValue(mn, out m)) m = fallbackMat; mr.m_Materials.Add(new PPtr<Material>(m, sceneCab)); }
        go.AddLinkedComponent(mr);
        return go;
    }

    static void CollectSubtreeTransforms(Transform tr, List<Transform> list) { list.Add(tr); foreach (Transform ch in tr) CollectSubtreeTransforms(ch, list); }

    static void DeleteTransformSubtree(AssetCabinet cab, Transform tr)
    {
        if (tr.Parent != null) tr.Parent.RemoveChild(tr);
        var all = new List<Transform>(); CollectSubtreeTransforms(tr, all);
        foreach (var t in all)
        {
            var go = t.m_GameObject.instance;
            if (go != null)
            {
                var comps = new List<Component>();
                foreach (var kv in go.m_Component) if (kv.Value != null && kv.Value.asset != null) comps.Add(kv.Value.asset);
                foreach (var c in comps) cab.RemoveSubfile(c);
                cab.RemoveSubfile(go);
            }
            cab.RemoveSubfile(t);
        }
    }

    static Transform FindTransformByName(AssetCabinet cab, string name)
    {
        for (int i = 0; i < cab.Components.Count; i++)
            if (cab.Components[i].classID() == UnityClassID.Transform)
            {
                Transform tr = cab.LoadComponent(cab.Components[i].pathID);
                if (tr != null && tr.m_GameObject != null && tr.m_GameObject.instance != null && tr.m_GameObject.instance.m_Name == name) return tr;
            }
        return null;
    }

    static void SetUFloat(UClass c, string n, float v) { var m = c.Find(n); if (m is Ufloat) ((Ufloat)m).Value = v; }
    static void SetUInt(UClass c, string n, int v) { var m = c.Find(n); if (m is Uint32) ((Uint32)m).Value = v; }
    static void SetUByte(UClass c, string n, byte v) { var m = c.Find(n); if (m is Uint8) ((Uint8)m).Value = v; }
    static void SetUColor(UClass c, string n, float r, float g, float b, float a) { var x = c.Find(n) as UClass; if (x != null) { SetUFloat(x, "r", r); SetUFloat(x, "g", g); SetUFloat(x, "b", b); SetUFloat(x, "a", a); } }
    static void SetUVec3(UClass c, string n, float x, float y, float z) { var v = c.Find(n) as UClass; if (v != null) { SetUFloat(v, "x", x); SetUFloat(v, "y", y); SetUFloat(v, "z", z); } }
    static void SetParamFloat(UClass mb, string p, float v) { var x = mb.Find(p) as UClass; if (x != null) SetUFloat(x, "value", v); }

    static void BuildSceneBundle(ModConfig cfg, string workPath, string outPath, SB3Utility.Fbx.Importer visFbx, ImportedMesh colImpMesh, Dictionary<string, MatInfo> matsJson, Dictionary<string, Tuple<Vector3, Vector3>> groupBounds, Vector3 visMin, Vector3 visMax, Vector3 spawnPos)
    {
        File.Copy(cfg.template_scene, workPath, true);
        var parser = new UnityParser(workPath);
        var editor = new Unity3dEditor(parser, false);
        Gui.Scripting.Variables["sceneEd"] = editor;
        Gui.Scripting.Variables["sceneParser"] = parser;
        try
        {
            editor.SwitchCabinet(0); editor.GetAssetNames(false);
            editor.SwitchCabinet(1); editor.GetAssetNames(false);
            var cab0 = parser.FileInfos[0].Cabinet;
            var cab1 = parser.FileInfos[1].Cabinet;

            foreach (var cab in new[] { cab0, cab1 })
            {
                cab.BeginLoadingSkippedComponents();
                for (int i = 0; i < cab.Components.Count; i++) if (cab.Components[i] is NotLoaded) cab.LoadComponent(cab.Components[i].pathID);
                cab.EndLoadingSkippedComponents();
            }

            editor.RenameCabinet(0, "BuildPlayer-" + cfg.slug + ".sharedAssets");
            editor.RenameCabinet(1, "BuildPlayer-" + cfg.slug);
            if (cab1.References.Count > 0) cab1.References[0].assetPath = "archive:/buildplayer-" + cfg.slug + "/buildplayer-" + cfg.slug + ".sharedassets";

            var ab = cab0.Bundle;
            ab.m_Name = "map/scene/" + cfg.slug + ".unity3d";
            ab.m_AssetBundleName = ab.m_Name;
            ab.m_IsStreamedSceneAssetBundle = true;
            ab.m_PreloadTable.Clear();
            ab.m_Container.Clear();
            ab.m_Container.Add(new KeyValuePair<string, AssetInfo>("Assets/" + cfg.slug + "/" + cfg.slug + ".unity", new AssetInfo(cab0) { preloadIndex = 0, preloadSize = 0, asset = new PPtr<UnityPlugin.Object>((Component)null) }));
            if (ab.m_SceneHashes != null) ab.m_SceneHashes.Clear();

            Material stdTpl = null;
            var oldCab0 = new List<Component>();
            for (int i = 0; i < cab0.Components.Count; i++)
            {
                var c = cab0.Components[i];
                if (c is Material)
                {
                    var m = (Material)c;
                    if (stdTpl == null && m.m_Shader != null && m.m_Shader.instance != null && m.m_Shader.instance.m_ParsedForm != null && m.m_Shader.instance.m_ParsedForm.m_Name == "Standard") stdTpl = m;
                    oldCab0.Add(m);
                }
                else if (c is Mesh) oldCab0.Add(c);
                else if (c is Texture2D && !(c is Cubemap) && ((Texture2D)c).m_Name != "Lut_Default") oldCab0.Add(c);
                else if (c is MonoBehaviour)
                {
                    var mb = (MonoBehaviour)c;
                    if (mb.m_Name == "ColorGrading" && mb.Parser != null) { SetParamFloat(mb.Parser.type, "postExposure", 0f); SetParamFloat(mb.Parser.type, "brightness", 0f); SetParamFloat(mb.Parser.type, "contrast", 12f); SetParamFloat(mb.Parser.type, "saturation", 0f); }
                    else if (mb.m_Name == "Bloom" && mb.Parser != null) { SetParamFloat(mb.Parser.type, "intensity", 0.8f); SetParamFloat(mb.Parser.type, "threshold", 1.2f); }
                    else if (mb.m_Name == "Vignette" && mb.Parser != null) SetParamFloat(mb.Parser.type, "intensity", 0.15f);
                }
            }
            if (stdTpl == null) throw new Exception("No Standard shader material found in scene template!");

            var usedMats = new HashSet<string>();
            foreach (var m in visFbx.MeshList) foreach (var sm in m.SubmeshList) if (!string.IsNullOrEmpty(sm.Material)) usedMats.Add(sm.Material);
            var matMap = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (string mn in usedMats)
            {
                MatInfo info; if (!matsJson.TryGetValue(mn, out info)) info = new MatInfo { name = mn, r = 0.7f, g = 0.7f, b = 0.7f, a = 1f, metallic = 0f, glossiness = 0.35f };
                matMap[mn] = CreateCleanStandardMaterial(cab0, stdTpl, info);
            }
            var fallbackMat = CreateCleanStandardMaterial(cab0, stdTpl, new MatInfo { name = cfg.slug + "_Default", r = 0.65f, g = 0.65f, b = 0.65f, a = 1f, metallic = 0f, glossiness = 0.25f });

            Mesh colMesh = null;
            if (colImpMesh != null) { List<string> dm; colMesh = CreateUnityMesh(cab0, colImpMesh, out dm); colMesh.m_Name = cfg.slug + "_Collision"; }

            var mapObjGroupTr = FindTransformByName(cab1, "MapObjectGroup");
            var reflProbeTr = FindTransformByName(cab1, "Reflection Probe");
            var postVolTr = FindTransformByName(cab1, "PostVolume_japan toilet");
            var colGpTr = FindTransformByName(cab1, "map_JapanesestyleToilet_colgp");
            var rootMapTr = FindTransformByName(cab1, "p_h2_mi_JapanesestyleToilet_00_00");
            var lightGroupTr = FindTransformByName(cab1, "JapanesestyleToilet_light");
            var dirLightTr = FindTransformByName(cab1, "Directional Light_01");
            var ptLightTr = FindTransformByName(cab1, "Point Light_01");
            var startHpointTr = FindTransformByName(cab1, "start_hpoint");
            var metaGroupTr = FindTransformByName(cab1, "metaball_colider");
            var mc1Tr = FindTransformByName(cab1, "mo_hs02_wasiki_01_meta");
            var mc2Tr = FindTransformByName(cab1, "mo_hs02_wasiki_02_meta");

            if (postVolTr != null) postVolTr.m_GameObject.instance.m_Name = "PostVolume_" + cfg.slug;
            colGpTr.m_GameObject.instance.m_Name = "colGroup_" + cfg.slug;
            rootMapTr.m_GameObject.instance.m_Name = "p_" + cfg.slug + "_00_00";
            if (lightGroupTr != null) lightGroupTr.m_GameObject.instance.m_Name = cfg.slug + "_light";

            var rmCol = new List<Transform>(); foreach (Transform ch in colGpTr) rmCol.Add(ch); foreach (var ch in rmCol) DeleteTransformSubtree(cab1, ch);
            foreach (string gn in new[] { "N_JapanesestyleToilet_k_00", "N_JapanesestyleToilet_k_01", "N_JapanesestyleToilet_k_02", "N_JapanesestyleToilet_k_03", "N_JapanesestyleToilet_t_00", "N_JapanesestyleToilet_y_00" })
            { var t = FindTransformByName(cab1, gn); if (t != null) DeleteTransformSubtree(cab1, t); }
            var rmMeta = new List<Transform>(); foreach (Transform ch in metaGroupTr) if (ch != mc1Tr && ch != mc2Tr) rmMeta.Add(ch); foreach (var ch in rmMeta) DeleteTransformSubtree(cab1, ch);

            if (colMesh != null && mc1Tr != null && mc2Tr != null)
            {
                mc1Tr.Parent.RemoveChild(mc1Tr); colGpTr.AddChild(mc1Tr);
                var g1 = mc1Tr.m_GameObject.instance; g1.m_Name = cfg.slug + "_CameraCol"; g1.m_Layer = 19;
                mc1Tr.m_LocalPosition = Vector3.Zero; mc1Tr.m_LocalRotation = Quaternion.Identity; mc1Tr.m_LocalScale = new Vector3(1, 1, 1);
                var strip = new List<Component>(); LoadedByTypeDefinition mc1 = null;
                foreach (var kv in g1.m_Component) { if (kv.Key == UnityClassID.MeshFilter || kv.Key == UnityClassID.MonoBehaviour) strip.Add(kv.Value.asset); else if (kv.Key == UnityClassID.MeshCollider) mc1 = kv.Value.asset as LoadedByTypeDefinition; }
                foreach (var s in strip) { g1.RemoveLinkedComponent(s); cab1.RemoveSubfile(s); }
                ((UPPtr)mc1.parser.type.Find("m_Mesh")).Value = new PPtr<UnityPlugin.Object>(colMesh, cab1);
                SetUByte(mc1.parser.type, "m_Convex", 0); SetUByte(mc1.parser.type, "m_Enabled", 1);

                var g2 = mc2Tr.m_GameObject.instance; g2.m_Name = cfg.slug + "_MetaCol"; g2.m_Layer = 21;
                mc2Tr.m_LocalPosition = Vector3.Zero; mc2Tr.m_LocalRotation = Quaternion.Identity; mc2Tr.m_LocalScale = new Vector3(1, 1, 1);
                var mf2 = g2.FindLinkedComponent(UnityClassID.MeshFilter) as Component; if (mf2 != null) { g2.RemoveLinkedComponent(mf2); cab1.RemoveSubfile(mf2); }
                var mc2 = g2.FindLinkedComponent(UnityClassID.MeshCollider) as LoadedByTypeDefinition;
                ((UPPtr)mc2.parser.type.Find("m_Mesh")).Value = new PPtr<UnityPlugin.Object>(colMesh, cab1);
                SetUByte(mc2.parser.type, "m_Convex", 0); SetUByte(mc2.parser.type, "m_Enabled", 1);
            }
            else
            {
                if (mc1Tr != null) DeleteTransformSubtree(cab1, mc1Tr);
                if (mc2Tr != null) DeleteTransformSubtree(cab1, mc2Tr);
            }

            foreach (var m in visFbx.MeshList) AddStaticMeshObject(cab1, cab0, mapObjGroupTr, m, matMap, fallbackMat, 11);

            Vector3 mapCenter = (visMin + visMax) * 0.5f;
            if (reflProbeTr != null)
            {
                reflProbeTr.m_LocalPosition = new Vector3(mapCenter.X, cfg.ceiling_light_y * 0.7f, mapCenter.Z);
                var rp = reflProbeTr.m_GameObject.instance.FindLinkedComponent(UnityClassID.ReflectionProbe) as LoadedByTypeDefinition;
                if (rp != null && rp.parser != null) { SetUVec3(rp.parser.type, "m_BoxSize", (visMax.X - visMin.X) + 40f, 100f, (visMax.Z - visMin.Z) + 40f); SetUFloat(rp.parser.type, "m_FarClip", 500f); SetUByte(rp.parser.type, "m_BoxProjection", 0); }
            }
            if (dirLightTr != null)
            {
                dirLightTr.m_LocalPosition = new Vector3(mapCenter.X, 60f, mapCenter.Z);
                dirLightTr.m_LocalRotation = FbxUtility.EulerToQuaternion(new Vector3(48f, -35f, 0f));
                var dl = dirLightTr.m_GameObject.instance.FindLinkedComponent(UnityClassID.Light) as LoadedByTypeDefinition;
                if (dl != null && dl.parser != null) { ((UPPtr)dl.parser.type.Find("m_Cookie")).Value = new PPtr<UnityPlugin.Object>((Component)null); SetUColor(dl.parser.type, "m_Color", 1f, 0.96f, 0.90f, 1f); SetUFloat(dl.parser.type, "m_Intensity", 1.05f); SetUInt(dl.parser.type, "m_Lightmapping", 4); }
            }

            // Place interior ceiling point lights
            var lightPositions = new List<Vector3>();
            if (cfg.light_zone_prefixes != null)
            {
                foreach (string pref in cfg.light_zone_prefixes)
                    foreach (var kv in groupBounds)
                        if (kv.Key.StartsWith(pref, StringComparison.OrdinalIgnoreCase))
                        {
                            var c = (kv.Value.Item1 + kv.Value.Item2) * 0.5f;
                            lightPositions.Add(new Vector3(c.X, cfg.ceiling_light_y, c.Z));
                            break;
                        }
            }
            if (lightPositions.Count == 0) lightPositions.Add(new Vector3(mapCenter.X, cfg.ceiling_light_y, mapCenter.Z));

            if (ptLightTr != null)
            {
                ptLightTr.m_LocalPosition = lightPositions[0];
                var pl = ptLightTr.m_GameObject.instance.FindLinkedComponent(UnityClassID.Light) as LoadedByTypeDefinition;
                if (pl != null && pl.parser != null)
                {
                    SetUColor(pl.parser.type, "m_Color", 1f, 0.96f, 0.88f, 1f); SetUFloat(pl.parser.type, "m_Intensity", 1.0f); SetUFloat(pl.parser.type, "m_Range", 180f); SetUInt(pl.parser.type, "m_Lightmapping", 4);
                    var mask = pl.parser.type.Find("m_CullingMask") as UClass; if (mask != null && mask.Find("m_Bits") is Uuint32) ((Uuint32)mask.Find("m_Bits")).Value = 0xFFFFFFFF;
                }
                for (int i = 1; i < lightPositions.Count && lightGroupTr != null && pl != null; i++)
                    AddClonedPointLight(cab1, lightGroupTr, pl, "Point Light_" + (i + 1).ToString("D2"), lightPositions[i], 160f, 0.95f);
            }
            if (startHpointTr != null) { startHpointTr.m_LocalPosition = spawnPos; startHpointTr.m_LocalRotation = Quaternion.Identity; }

            for (int i = 0; i < cab1.Components.Count; i++)
                if (cab1.Components[i].classID() == UnityClassID.RenderSettings)
                {
                    var rs = cab1.Components[i] as LoadedByTypeDefinition;
                    if (rs != null && rs.parser != null) { SetUByte(rs.parser.type, "m_Fog", 0); SetUInt(rs.parser.type, "m_AmbientMode", 1); SetUColor(rs.parser.type, "m_AmbientSkyColor", 0.58f, 0.61f, 0.66f, 1f); SetUColor(rs.parser.type, "m_AmbientEquatorColor", 0.48f, 0.49f, 0.50f, 1f); SetUColor(rs.parser.type, "m_AmbientGroundColor", 0.36f, 0.34f, 0.32f, 1f); SetUFloat(rs.parser.type, "m_AmbientIntensity", 1f); }
                }

            var rmSet = new HashSet<Component>(oldCab0);
            foreach (var c in oldCab0) { cab0.RemoveSubfile(c); if (c is Texture2D) parser.Textures.Remove(c); }
            for (int i = 0; i < cab0.Components.Count; i++)
                if (cab0.Components[i].classID() == UnityClassID.PreloadData)
                {
                    var pd = cab0.Components[i] as LoadedByTypeDefinition;
                    var av = pd != null && pd.parser != null ? pd.parser.type.Find("m_Assets") as UClass : null;
                    if (av != null && av.Members.Count > 0 && av.Members[0] is Uarray)
                    {
                        var arr = (Uarray)av.Members[0]; var kept = new List<UType>();
                        if (arr.Value != null) foreach (var it in arr.Value) { var pp = it as UPPtr; if (pp != null && pp.Value != null && pp.Value.asset != null && !rmSet.Contains(pp.Value.asset)) kept.Add(it); }
                        arr.Value = kept.ToArray();
                    }
                }

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            editor.SaveUnity3d(outPath, false, ".bak", false, false, 0, 1, 0x20000);
            Console.WriteLine("  Saved scene bundle: " + outPath + " (" + new FileInfo(outPath).Length + " bytes)");
        }
        finally { Gui.Scripting.Variables.Remove("sceneEd"); Gui.Scripting.Variables.Remove("sceneParser"); editor.Dispose(); }
    }

    static void AddClonedPointLight(AssetCabinet cab, Transform parent, LoadedByTypeDefinition tpl, string name, Vector3 pos, float range, float intensity)
    {
        var go = new GameObject(cab) { m_Name = name, m_Layer = 11, m_Tag = 0, m_isActive = true };
        var tr = new Transform(cab) { m_LocalPosition = pos, m_LocalRotation = Quaternion.Identity, m_LocalScale = new Vector3(1, 1, 1) };
        tr.InitChildren(0); go.AddLinkedComponent(tr); parent.AddChild(tr);
        var lt = new LoadedByTypeDefinition(cab, UnityClassID.Light, UnityClassID.Light);
        lt.parser = new TypeParser(cab, cab.GetTypeDefinition(UnityClassID.Light, UnityClassID.Light));
        tpl.parser.type.CopyToRootClass(lt.parser.type);
        SetUFloat(lt.parser.type, "m_Range", range); SetUFloat(lt.parser.type, "m_Intensity", intensity);
        go.AddLinkedComponent(lt);
    }

    static void BuildItemBundle(ModConfig cfg, string workPath, string outPath, SB3Utility.Fbx.Importer visFbx, Dictionary<string, MatInfo> matsJson)
    {
        File.Copy(cfg.template_item, workPath, true);
        var parser = new UnityParser(workPath);
        var editor = new Unity3dEditor(parser, false);
        Gui.Scripting.Variables["itemEd"] = editor; Gui.Scripting.Variables["itemParser"] = parser;
        try
        {
            editor.SwitchCabinet(0); editor.GetAssetNames(false);
            var cab = parser.FileInfos[0].Cabinet;
            cab.BeginLoadingSkippedComponents();
            for (int i = 0; i < cab.Components.Count; i++) if (cab.Components[i] is NotLoaded) cab.LoadComponent(cab.Components[i].pathID);
            cab.EndLoadingSkippedComponents();

            for (int i = parser.FileInfos.Count - 1; i >= 0; i--) if (parser.FileInfos[i].Type != 4) parser.FileInfos.RemoveAt(i);
            editor.RenameCabinet(0, UniqueCabName(cfg.guid + "_item_v1"));

            Material stdTpl = null; var old = new List<Component>();
            for (int i = 0; i < cab.Components.Count; i++)
            {
                var c = cab.Components[i];
                if (c.classID() == UnityClassID.AssetBundle || c.classID() == UnityClassID.Shader) continue;
                if (c is Material && stdTpl == null && ((Material)c).m_Shader != null && ((Material)c).m_Shader.instance != null && ((Material)c).m_Shader.instance.m_ParsedForm != null && ((Material)c).m_Shader.instance.m_ParsedForm.m_Name == "Standard") stdTpl = (Material)c;
                old.Add(c);
            }
            if (stdTpl == null) throw new Exception("No Standard material in item template!");

            var usedMats = new HashSet<string>();
            foreach (var m in visFbx.MeshList) foreach (var sm in m.SubmeshList) if (!string.IsNullOrEmpty(sm.Material)) usedMats.Add(sm.Material);
            var matMap = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (string mn in usedMats) { MatInfo info; if (!matsJson.TryGetValue(mn, out info)) info = new MatInfo { name = mn, r = 0.7f, g = 0.7f, b = 0.7f, a = 1f, metallic = 0f, glossiness = 0.35f }; matMap[mn] = CreateCleanStandardMaterial(cab, stdTpl, info); }
            var fallbackMat = CreateCleanStandardMaterial(cab, stdTpl, new MatInfo { name = cfg.slug + "_Default", r = 0.65f, g = 0.65f, b = 0.65f, a = 1f, metallic = 0f, glossiness = 0.25f });

            string itemObjName = cfg.slug + "_item";
            var rootGo = new GameObject(cab) { m_Name = itemObjName, m_Layer = 11, m_Tag = 0, m_isActive = true };
            var rootTr = new Transform(cab) { m_LocalPosition = Vector3.Zero, m_LocalRotation = Quaternion.Identity, m_LocalScale = new Vector3(1, 1, 1) };
            rootTr.InitChildren(visFbx.MeshList.Count); rootGo.AddLinkedComponent(rootTr);
            foreach (var m in visFbx.MeshList) AddStaticMeshObject(cab, cab, rootTr, m, matMap, fallbackMat, 11);

            foreach (var c in old) if (c.classID() != UnityClassID.MonoScript) { cab.RemoveSubfile(c); if (c is Texture2D) parser.Textures.Remove(c); }
            foreach (var c in old) if (c.classID() == UnityClassID.MonoScript) cab.RemoveSubfile(c);

            AssignSequentialPathIDs(cab);
            var ab = cab.Bundle;
            ab.m_Name = "studio/" + cfg.slug + "/" + itemObjName + ".unity3d"; ab.m_AssetBundleName = ab.m_Name; ab.m_IsStreamedSceneAssetBundle = false;
            ab.m_Dependencies.Clear(); ab.m_PreloadTable.Clear(); ab.m_Container.Clear();
            ab.m_MainAsset = new AssetInfo(cab) { asset = new PPtr<UnityPlugin.Object>((Component)null) };
            ab.AddComponent(itemObjName, rootGo);

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            editor.SaveUnity3d(outPath, false, ".bak", false, true, 1, 1, 0x20000);
            Console.WriteLine("  Saved item bundle: " + outPath + " (" + new FileInfo(outPath).Length + " bytes)");
        }
        finally { Gui.Scripting.Variables.Remove("itemEd"); Gui.Scripting.Variables.Remove("itemParser"); editor.Dispose(); }
    }

    static byte[] LoadPngAsUnityRgba32BottomUp(string pngPath, out int w, out int h)
    {
        using (var bmp = new Bitmap(pngPath))
        {
            w = bmp.Width; h = bmp.Height;
            var rect = new Rectangle(0, 0, w, h);
            using (var rgbaBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(rgbaBmp)) g.DrawImage(bmp, rect, rect, GraphicsUnit.Pixel);
                var bd = rgbaBmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int stride = Math.Abs(bd.Stride); byte[] src = new byte[stride * h]; Marshal.Copy(bd.Scan0, src, 0, src.Length);
                    byte[] dst = new byte[w * h * 4];
                    for (int y = 0; y < h; y++)
                    {
                        int sr = (h - 1 - y) * stride, dr = y * w * 4;
                        for (int x = 0; x < w; x++) { dst[dr + x * 4 + 0] = src[sr + x * 4 + 2]; dst[dr + x * 4 + 1] = src[sr + x * 4 + 1]; dst[dr + x * 4 + 2] = src[sr + x * 4 + 0]; dst[dr + x * 4 + 3] = src[sr + x * 4 + 3]; }
                    }
                    return dst;
                }
                finally { rgbaBmp.UnlockBits(bd); }
            }
        }
    }

    static void ReplaceTextureInlineRgba32(Texture2D tex, string name, string pngPath)
    {
        int w, h; byte[] rgba = LoadPngAsUnityRgba32BottomUp(pngPath, out w, out h);
        tex.m_Name = name; tex.m_Width = w; tex.m_Height = h; tex.m_TextureFormat = TextureFormat.RGBA32;
        tex.m_MipCount = 1; tex.m_CompleteImageSize = rgba.Length; tex.m_ImageCount = 1; tex.m_TextureDimension = 2;
        tex.m_ColorSpace = 1; tex.m_isReadable = false; tex.m_StreamingMipmaps = false; tex.image_data = rgba;
        tex.m_StreamData = new StreamingInfo() { offset = 0, size = 0, path = String.Empty };
    }

    static void RandomizeSpriteKey(LoadedByTypeDefinition sprite, string seed)
    {
        var key = sprite.parser.type.Find("m_RenderDataKey") as UClass;
        var guid = key != null ? key.Find("first") as UClass : null;
        if (guid == null) return;
        using (var md5 = MD5.Create())
        {
            byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(seed));
            for (int i = 0; i < 4 && i < guid.Members.Count; i++) if (guid.Members[i] is Uuint32) ((Uuint32)guid.Members[i]).Value = BitConverter.ToUInt32(h, i * 4);
        }
    }

    static void BuildThumbnailBundle(ModConfig cfg, string workPath, string outPath)
    {
        File.Copy(cfg.template_thumb, workPath, true);
        var parser = new UnityParser(workPath);
        var editor = new Unity3dEditor(parser, false);
        Gui.Scripting.Variables["thEd"] = editor; Gui.Scripting.Variables["thParser"] = parser;
        try
        {
            editor.SwitchCabinet(0); editor.GetAssetNames(false);
            var cab = parser.FileInfos[0].Cabinet;
            cab.BeginLoadingSkippedComponents();
            for (int i = 0; i < cab.Components.Count; i++) if (cab.Components[i] is NotLoaded) cab.LoadComponent(cab.Components[i].pathID);
            cab.EndLoadingSkippedComponents();

            for (int i = parser.FileInfos.Count - 1; i >= 0; i--) if (parser.FileInfos[i].Type != 4) parser.FileInfos.RemoveAt(i);
            editor.RenameCabinet(0, UniqueCabName(cfg.guid + "_thumb_v1"));

            Texture2D texL = null, texS = null; LoadedByTypeDefinition sprL = null, sprS = null; var rm = new List<Component>();
            for (int i = 0; i < cab.Components.Count; i++)
            {
                var c = cab.Components[i];
                if (c is Texture2D) { var t = (Texture2D)c; if (t.m_Name == "sp_map_016_00") texL = t; else if (t.m_Name == "sp_map_016_00_s") texS = t; else rm.Add(t); }
                else if (c.classID() == UnityClassID.Sprite) { var s = (LoadedByTypeDefinition)c; if (s.m_Name == "sp_map_016_00") sprL = s; else if (s.m_Name == "sp_map_016_00_s") sprS = s; else rm.Add(s); }
            }
            string nameL = "sp_map_" + cfg.map_id + "_00", nameS = "sp_map_" + cfg.map_id + "_00_s";
            ReplaceTextureInlineRgba32(texL, nameL, cfg.thumb_large_png);
            ReplaceTextureInlineRgba32(texS, nameS, cfg.thumb_small_png);
            sprL.m_Name = nameL; sprS.m_Name = nameS;
            RandomizeSpriteKey(sprL, cfg.guid + "_L"); RandomizeSpriteKey(sprS, cfg.guid + "_S");
            foreach (var c in rm) { cab.RemoveSubfile(c); if (c is Texture2D) parser.Textures.Remove(c); }

            AssignSequentialPathIDs(cab);
            var ab = cab.Bundle;
            ab.m_Name = "map/thumbnail/" + cfg.slug + ".unity3d"; ab.m_AssetBundleName = ab.m_Name; ab.m_IsStreamedSceneAssetBundle = false;
            ab.m_Dependencies.Clear(); ab.m_PreloadTable.Clear(); ab.m_Container.Clear();
            ab.m_MainAsset = new AssetInfo(cab) { asset = new PPtr<UnityPlugin.Object>((Component)null) };
            ab.AddComponents(nameL, new List<Component> { sprL, texL });
            ab.AddComponents(nameS, new List<Component> { sprS, texS });

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            editor.SaveUnity3d(outPath, false, ".bak", false, true, 1, 1, 0x20000);
            Console.WriteLine("  Saved thumbnail bundle: " + outPath + " (" + new FileInfo(outPath).Length + " bytes)");
        }
        finally { Gui.Scripting.Variables.Remove("thEd"); Gui.Scripting.Variables.Remove("thParser"); editor.Dispose(); }
    }

    static void BuildMapInfoBundle(ModConfig cfg, string workPath, string outPath)
    {
        File.Copy(cfg.template_mapinfo, workPath, true);
        var parser = new UnityParser(workPath);
        var editor = new Unity3dEditor(parser, false);
        Gui.Scripting.Variables["miEd"] = editor; Gui.Scripting.Variables["miParser"] = parser;
        try
        {
            editor.SwitchCabinet(0); editor.GetAssetNames(false);
            var cab = parser.FileInfos[0].Cabinet;
            editor.RenameCabinet(0, UniqueCabName(cfg.guid + "_mapinfo_v1"));

            MonoBehaviour mi = null;
            for (int i = 0; i < cab.Components.Count; i++) if (cab.Components[i].classID() == UnityClassID.MonoBehaviour) { mi = cab.LoadComponent(cab.Components[i].pathID); break; }
            string assetName = cfg.map_id + "_" + cfg.slug;
            mi.m_Name = assetName;
            var paramArr = (Uarray)((UClass)mi.Parser.type.Find("param")).Members[0];
            var entry = (UClass)paramArr.Value[0];
            paramArr.Value = new UType[] { entry };

            var namesArr = (Uarray)((UClass)entry.Find("MapNames")).Members[0];
            var strTpl = (UClass)namesArr.Members[1];
            var n0 = new UClass(strTpl); n0.SetString(cfg.display_name);
            var n1 = new UClass(strTpl); n1.SetString(cfg.display_name);
            namesArr.Value = new UType[] { n0, n1 };

            SetUInt(entry, "No", cfg.map_id);
            ((UClass)entry.Find("AssetBundleName")).SetString("map/scene/" + cfg.slug + ".unity3d");
            ((UClass)entry.Find("AssetName")).SetString(cfg.slug);
            SetUInt(entry, "State", 1); SetUByte(entry, "isOutdoors", 0); SetUInt(entry, "Draw", 2);

            int[] evIds = { -1, 0, 1, 2, 10, 11, 16, 18, 19, 20, 21, 23, 24, 25, 26, 27, 33 };
            var evArr = (Uarray)((UClass)entry.Find("Events")).Members[0];
            var evItems = new UType[evIds.Length];
            for (int i = 0; i < evIds.Length; i++) { var u = new Uint32((Uint32)evArr.Members[1]); u.Value = evIds[i]; evItems[i] = u; }
            evArr.Value = evItems;

            ((UClass)entry.Find("ThumbnailManifest_L")).SetString("abdata");
            ((UClass)entry.Find("ThumbnailBundle_L")).SetString("map/thumbnail/" + cfg.slug + ".unity3d");
            ((UClass)entry.Find("ThumbnailAsset_L")).SetString("sp_map_" + cfg.map_id + "_00");
            ((UClass)entry.Find("ThumbnailManifest_S")).SetString("abdata");
            ((UClass)entry.Find("ThumbnailBundle_S")).SetString("map/thumbnail/" + cfg.slug + ".unity3d");
            ((UClass)entry.Find("ThumbnailAsset_S")).SetString("sp_map_" + cfg.map_id + "_00_s");
            SetUByte(entry, "isADV", 0);

            AssignSequentialPathIDs(cab);
            var ab = cab.Bundle;
            ab.m_Name = "map/list/mapinfo/" + cfg.slug + ".unity3d"; ab.m_AssetBundleName = ab.m_Name; ab.m_IsStreamedSceneAssetBundle = false;
            ab.m_Dependencies.Clear(); ab.m_PreloadTable.Clear(); ab.m_Container.Clear();
            ab.m_MainAsset = new AssetInfo(cab) { asset = new PPtr<UnityPlugin.Object>((Component)null) };
            ab.AddComponent(assetName, mi);

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            editor.SaveUnity3d(outPath, false, ".bak", false, true, 1, 1, 0x20000);
            Console.WriteLine("  Saved MapInfo bundle: " + outPath + " (" + new FileInfo(outPath).Length + " bytes)");
        }
        finally { Gui.Scripting.Variables.Remove("miEd"); Gui.Scripting.Variables.Remove("miParser"); editor.Dispose(); }
    }

    static string XmlEsc(string s) { return System.Security.SecurityElement.Escape(s ?? ""); }

    static void WriteMetadataAndCsvs(ModConfig cfg, string stageDir)
    {
        var utf8 = new UTF8Encoding(false);
        string xml = "<manifest schema-ver=\"1\">\n" +
            "    <guid>" + XmlEsc(cfg.guid) + "</guid>\n" +
            "    <name>" + XmlEsc(cfg.display_name) + "</name>\n" +
            "    <version>" + XmlEsc(cfg.version) + "</version>\n" +
            "    <author>" + XmlEsc(cfg.author) + "</author>\n" +
            "    <description>" + XmlEsc(cfg.description) + "</description>\n" +
            "    <game>Honey Select 2</game>\n" +
            "</manifest>\n";
        File.WriteAllText(Path.Combine(stageDir, "manifest.xml"), xml, utf8);

        string infoDir = Path.Combine(stageDir, @"abdata\studio\info\" + cfg.slug);
        Directory.CreateDirectory(infoDir);
        File.WriteAllText(Path.Combine(infoDir, "Map_" + cfg.slug + ".csv"), "MAPMOD,,,\nMAPMOD,,,\n" + cfg.map_id + "," + cfg.display_name + ",map/scene/" + cfg.slug + ".unity3d," + cfg.slug + ",abdata\n", utf8);
        File.WriteAllText(Path.Combine(infoDir, "ItemGroup_" + cfg.slug + ".csv"), "ID,Name\n" + cfg.studio_group_id + "," + cfg.display_name + "\n", utf8);
        File.WriteAllText(Path.Combine(infoDir, "ItemCategory_01_" + cfg.studio_group_id + ".csv"), "ID,Name\n" + cfg.studio_category_id + "," + cfg.studio_category_name + "\n", utf8);
        File.WriteAllText(Path.Combine(infoDir, "ItemList_01_" + cfg.studio_group_id + "_" + cfg.studio_category_id.ToString("D2") + ".csv"),
            "ID,BigCategory,MidCategory,Name,Manifest,Bundle,Object,Child,IsAnime,IsColor,柄,IsColor2,柄,IsColor3,柄,拡縮判定,Emission\n" +
            cfg.studio_item_id + "," + cfg.studio_group_id + "," + cfg.studio_category_id + "," + cfg.studio_item_name + ",abdata,studio/" + cfg.slug + "/" + cfg.slug + "_item.unity3d," + cfg.slug + "_item\n", utf8);

        string thumbDir = Path.Combine(stageDir, @"abdata\studio\thumbnails");
        Directory.CreateDirectory(thumbDir);
        string thumbName = string.Format("{0:D8}-{1:D8}-{2}.png", cfg.studio_group_id, cfg.studio_category_id, cfg.studio_item_name);
        File.Copy(cfg.thumb_studio_png, Path.Combine(thumbDir, thumbName), true);
    }

    static uint ComputeCrc32(byte[] data)
    {
        uint[] table = new uint[256];
        for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = ((c & 1) != 0) ? (0xEDB88320u ^ (c >> 1)) : (c >> 1); table[i] = c; }
        uint crc = 0xFFFFFFFFu;
        for (int i = 0; i < data.Length; i++) crc = table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    static void PackUncompressedZipmod(string stageDir, string zipmodPath)
    {
        if (File.Exists(zipmodPath)) File.Delete(zipmodPath);
        string[] files = Directory.GetFiles(stageDir, "*", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        var cd = new List<Tuple<byte[], uint, uint, uint>>();
        DateTime now = DateTime.Now;
        ushort dosTime = (ushort)((now.Hour << 11) | (now.Minute << 5) | (now.Second >> 1));
        ushort dosDate = (ushort)(((Math.Max(1980, now.Year) - 1980) << 9) | (now.Month << 5) | now.Day);

        using (var fs = new FileStream(zipmodPath, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            foreach (string fp in files)
            {
                string rel = fp.Substring(stageDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                byte[] nb = Encoding.UTF8.GetBytes(rel), data = File.ReadAllBytes(fp);
                uint crc = ComputeCrc32(data), sz = (uint)data.Length, off = (uint)fs.Position;
                bw.Write(0x04034B50u); bw.Write((ushort)20); bw.Write((ushort)0x0800); bw.Write((ushort)0);
                bw.Write(dosTime); bw.Write(dosDate); bw.Write(crc); bw.Write(sz); bw.Write(sz);
                bw.Write((ushort)nb.Length); bw.Write((ushort)0); bw.Write(nb); bw.Write(data);
                cd.Add(Tuple.Create(nb, crc, sz, off));
            }
            uint cdStart = (uint)fs.Position;
            foreach (var e in cd)
            {
                bw.Write(0x02014B50u); bw.Write((ushort)20); bw.Write((ushort)20); bw.Write((ushort)0x0800); bw.Write((ushort)0);
                bw.Write(dosTime); bw.Write(dosDate); bw.Write(e.Item2); bw.Write(e.Item3); bw.Write(e.Item3);
                bw.Write((ushort)e.Item1.Length); bw.Write((ushort)0); bw.Write((ushort)0); bw.Write((ushort)0); bw.Write((ushort)0); bw.Write((uint)0); bw.Write(e.Item4); bw.Write(e.Item1);
            }
            uint cdSize = (uint)fs.Position - cdStart;
            bw.Write(0x06054B50u); bw.Write((ushort)0); bw.Write((ushort)0); bw.Write((ushort)cd.Count); bw.Write((ushort)cd.Count); bw.Write(cdSize); bw.Write(cdStart); bw.Write((ushort)0);
        }
    }

    static void VerifyZipmodAndBundles(ModConfig cfg, string verifyDir, int expectedChunkCount)
    {
        // 1. Raw ZIP Method 0 (Store) local header assertion
        using (var fs = File.OpenRead(cfg.output_zipmod))
        using (var br = new BinaryReader(fs))
        {
            while (fs.Position + 4 <= fs.Length && br.ReadUInt32() == 0x04034B50)
            {
                br.ReadUInt16(); ushort flags = br.ReadUInt16(); ushort method = br.ReadUInt16();
                br.ReadUInt32(); br.ReadUInt32(); uint cSz = br.ReadUInt32(); uint uSz = br.ReadUInt32();
                ushort nLen = br.ReadUInt16(); ushort eLen = br.ReadUInt16();
                string name = Encoding.UTF8.GetString(br.ReadBytes(nLen)); br.ReadBytes(eLen);
                if (method != 0) throw new Exception("Entry '" + name + "' compression method=" + method + " (MUST be 0/Store)!");
                if ((flags & 0x08) != 0 || cSz != uSz) throw new Exception("Entry '" + name + "' invalid uncompressed header!");
                fs.Position += cSz;
            }
        }

        var extracted = new Dictionary<string, string>();
        using (var zip = ZipFile.OpenRead(cfg.output_zipmod))
        {
            foreach (var e in zip.Entries)
            {
                if (e.FullName.Contains("\\") || e.CompressedLength != e.Length || e.Length == 0)
                    throw new Exception("Invalid ZIP entry: " + e.FullName);
                if (e.FullName.EndsWith(".unity3d", StringComparison.OrdinalIgnoreCase))
                {
                    string outF = Path.Combine(verifyDir, e.FullName.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(outF));
                    e.ExtractToFile(outF, true);
                    extracted[e.FullName] = outF;
                }
            }
        }
        if (extracted.Count != 4) throw new Exception("Expected 4 .unity3d bundles, got " + extracted.Count);

        var seenCabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Verify Scene
        VerifySingleBundle(extracted["abdata/map/scene/" + cfg.slug + ".unity3d"], seenCabs, (p, ed) =>
        {
            var c0 = p.FileInfos[0].Cabinet; var c1 = p.FileInfos[1].Cabinet;
            if (!c0.Bundle.m_IsStreamedSceneAssetBundle) throw new Exception("Scene isStreamedScene=false");
            if (!c1.References[0].assetPath.EndsWith(p.FileInfos[0].Name.ToLower())) throw new Exception("Scene Cab1->Cab0 ref mismatch");
            int mCnt = 0, mrCnt = 0;
            for (int i = 0; i < c0.Components.Count; i++) { Component cp = c0.LoadComponent(c0.Components[i].pathID); if (cp is Mesh) { if (((Mesh)cp).m_VertexData.m_VertexCount > 65534) throw new Exception("Vert overflow"); mCnt++; } }
            for (int i = 0; i < c1.Components.Count; i++) { Component cp = c1.LoadComponent(c1.Components[i].pathID); if (cp is MeshRenderer) mrCnt++; }
            if (expectedChunkCount > 0)
            {
                if (mrCnt != expectedChunkCount) throw new Exception("Scene MeshRenderer count mismatch: " + mrCnt + " vs " + expectedChunkCount);
            }
            else
            {
                if (mrCnt <= 0) throw new Exception("Scene has no MeshRenderers!");
                expectedChunkCount = mrCnt;
            }
            Console.WriteLine("  [OK] Scene: Unity " + c0.Version + ", Meshes=" + mCnt + ", Renderers=" + mrCnt);
        });
        // Verify Item
        VerifySingleBundle(extracted["abdata/studio/" + cfg.slug + "/" + cfg.slug + "_item.unity3d"], seenCabs, (p, ed) =>
        {
            var c0 = p.FileInfos[0].Cabinet;
            if (c0.Bundle.m_PreloadTable.Count < expectedChunkCount * 3) throw new Exception("Item PreloadTable too small: " + c0.Bundle.m_PreloadTable.Count);
            Console.WriteLine("  [OK] Item: Unity " + c0.Version + ", PreloadTable=" + c0.Bundle.m_PreloadTable.Count);
        });
        // Verify Thumbnail
        VerifySingleBundle(extracted["abdata/map/thumbnail/" + cfg.slug + ".unity3d"], seenCabs, (p, ed) =>
        {
            var c0 = p.FileInfos[0].Cabinet;
            if (c0.Bundle.m_PreloadTable.Count != 4) throw new Exception("Thumbnail PreloadTable != 4");
            Console.WriteLine("  [OK] Thumbnail: Unity " + c0.Version + ", PreloadTable=4");
        });
        // Verify MapInfo
        VerifySingleBundle(extracted["abdata/map/list/mapinfo/" + cfg.slug + ".unity3d"], seenCabs, (p, ed) =>
        {
            var c0 = p.FileInfos[0].Cabinet;
            MonoBehaviour mi = null;
            for (int i = 0; i < c0.Components.Count; i++) if (c0.Components[i].classID() == UnityClassID.MonoBehaviour) mi = c0.LoadComponent(c0.Components[i].pathID);
            if (mi == null || mi.Parser == null) throw new Exception("MapInfo failed to parse!");
            Console.WriteLine("  [OK] MapInfo: Unity " + c0.Version + ", MapID=" + cfg.map_id + ", PreloadTable=" + c0.Bundle.m_PreloadTable.Count);
        });
    }

    static void VerifySingleBundle(string path, HashSet<string> seenCabs, Action<UnityParser, Unity3dEditor> check)
    {
        var p = new UnityParser(path);
        var ed = new Unity3dEditor(p, false);
        Gui.Scripting.Variables["vEd"] = ed;
        try
        {
            for (int i = 0; i < p.FileInfos.Count; i++)
            {
                if (p.FileInfos[i].Type != 4) continue;
                if (!seenCabs.Add(p.FileInfos[i].Name)) throw new Exception("Duplicate CAB: " + p.FileInfos[i].Name);
                if (p.FileInfos[i].Cabinet.Version != "2018.4.11f1") throw new Exception("Wrong Unity version: " + p.FileInfos[i].Cabinet.Version);
                ed.SwitchCabinet(i); ed.GetAssetNames(false);
            }
            check(p, ed);
        }
        finally { Gui.Scripting.Variables.Remove("vEd"); ed.Dispose(); }
    }
}
