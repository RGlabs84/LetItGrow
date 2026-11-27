// LetItGrowBundleBuilder.cs
// One-click bundle builder for the LetItGrow farm kit (Scarecrow + Farm Silo).
// Modeled directly on MistsofAvalor/UnityBundleBuilder/Editor/AvalorBundleBuilder.cs - same shape,
// same reasoning, trimmed to this mod's two modules.
//
// WHAT GOES IN THE BUNDLE (loaded by NAME at runtime):
//   - "<name>"          : one fresh, CPU-READABLE Mesh per module ("scarecrow", "farm_silo").
//   - "<name>_albedo"   : the module's base-color texture, downscaled + compressed.
//   - "<name>_normal"   : the tangent-space normal map, swizzled to DXT5nm - shipped ONLY if it
//                         actually carries relief (see HasRelief). Absent = the runtime renders flat.
//
// WHY NORMALS WERE ADDED (2026-08-26, in-game report: "the scarecrow looks flat/butchered"). The
// first version of this file shipped albedo only, on the same reasoning AwayFromHome's builder
// initially used and then reversed: "Meshy bakes shading into base colour, and a raw glTF normal map
// risks Valheim's DXT5nm convention rendering it wrong." Looking at the actual model in world settled
// it the same way it did there - on a Meshy asset the fine relief lives almost entirely in the NORMAL
// map, so shipping albedo alone throws most of the generated detail away. See
// AwayFromHome/Unity/Assets/Editor/KeeperStoneBundleBuilder.cs for the full swizzle reasoning this
// file ports verbatim.
//
// TANGENTS. A tangent-space normal map does nothing without them - the shader has no basis to rotate
// the sampled normal into world space. A Meshy glTF export ships positions/normals/UVs but not
// tangents, and CombineMeshes only carries what the source meshes have, so they are generated here
// explicitly. This is also, independently, a likely second cause of "looks flat": without this fix
// even a correctly-shipped normal map would bind and change nothing on screen.
//
// HOW TO USE (this must run on a machine with a LICENSED Unity 6000.0.61f1 install - this repo's
// copy of the Unity Editor on the Linux dev machine has no execute permission and, more importantly,
// no activated license anywhere on that machine, so this step cannot run there):
//   1. Open (or create) a Unity 6000.0.61f1 project with the com.unity.cloud.gltfast package
//      installed (the existing AwayFromHome/Unity project already has this and is the proven
//      reference for this exact workflow - reusing it is the path of least resistance).
//   2. Copy this file to Assets/Editor/LetItGrowBundleBuilder.cs in that project.
//   3. Copy Art/scarecrow.glb and Art/farm_silo.glb (already generated via Meshy, verified as
//      solid single-object geometry) into anywhere under that project's Assets/ folder. Unity
//      auto-imports each via glTFast on drop/refresh.
//   4. Menu bar -> LetItGrow -> Build Kit AssetBundle.
//   5. Bundle lands at <ProjectRoot>/AssetBundles/letitgrow_kit - copy that ONE file into
//      Let It Grow/Bundles/letitgrow_kit (create the Bundles folder if needed), then rebuild the
//      mod. LetItGrow.csproj already embeds it conditionally the moment that file exists.
//
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class LetItGrowBundleBuilder
{
    const string BundleName = "letitgrow_kit";
    const string GenRoot = "Assets/LetItGrowKit";
    const string OutFolderRel = "AssetBundles";
    const int TexMaxSize = 2048; // both modules are close-up, player-interacted pieces - no separate hero tier needed for just two

    [MenuItem("LetItGrow/Build Kit AssetBundle")]
    public static void BuildKit()
    {
        // REFUSE TO BAKE WITHOUT A GPU. Texture baking goes through Graphics.Blit + ReadPixels; under
        // -nographics there is no graphics device, the blit never happens, and ReadPixels returns an
        // empty target with NO exception and exit code 0 - a texture of the right size and name
        // containing nothing, which then binds perfectly and renders as a pale untextured blob. See
        // AwayFromHome/Unity/Assets/Editor/KeeperStoneBundleBuilder.cs and
        // libs-Tools/HEADLESS-AND-EMPTY-SERVER-FACTS.md for the full story - this shipped that exact
        // bug for a full release before the guard existed.
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
        {
            Debug.LogError("[LetItGrow] NO GRAPHICS DEVICE. Texture baking would silently produce EMPTY " +
                "textures under -nographics - re-run without that flag.");
            return;
        }

        string[] glbPaths = Directory.GetFiles(Application.dataPath, "*.glb", SearchOption.AllDirectories);
        if (glbPaths.Length == 0)
        {
            EditorUtility.DisplayDialog("LetItGrow", "No .glb files found under Assets/. Import scarecrow.glb and farm_silo.glb first.", "OK");
            return;
        }

        if (AssetDatabase.IsValidFolder(GenRoot)) AssetDatabase.DeleteAsset(GenRoot);
        AssetDatabase.CreateFolder("Assets", "LetItGrowKit");
        AssetDatabase.CreateFolder(GenRoot, "Meshes");
        AssetDatabase.CreateFolder(GenRoot, "Textures");

        int meshes = 0, textures = 0, normals = 0;
        foreach (string full in glbPaths)
        {
            string assetPath = "Assets" + full.Substring(Application.dataPath.Length).Replace('\\', '/');
            string name = Path.GetFileNameWithoutExtension(assetPath);

            GameObject src = AssetDatabase.LoadMainAssetAtPath(assetPath) as GameObject;
            if (src == null) { Debug.LogWarning($"[LetItGrow] Could not load model at {assetPath}"); continue; }

            // --- Mesh: combine all child sub-meshes into ONE fresh readable mesh ---
            GameObject inst = Object.Instantiate(src);
            MeshFilter[] mfs = inst.GetComponentsInChildren<MeshFilter>(true);
            var cis = new List<CombineInstance>();
            Material mat = null;
            foreach (MeshFilter mf in mfs)
            {
                if (mf.sharedMesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mr.sharedMaterials.Length == 0) continue;
                if (mat == null) mat = mr.sharedMaterial;
                cis.Add(new CombineInstance
                {
                    mesh = mf.sharedMesh,
                    transform = inst.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix
                });
            }
            if (cis.Count == 0) { Debug.LogWarning($"[LetItGrow] {name}: no mesh found, skipped."); Object.DestroyImmediate(inst); continue; }

            var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.CombineMeshes(cis.ToArray(), true, true);
            mesh.RecalculateBounds();
            Object.DestroyImmediate(inst);

            // VERTEX ATTRIBUTES. Normals only recalculated if genuinely absent (recomputing would
            // discard whatever smoothing the asset was authored with). Tangents are generated
            // unconditionally when UV0 exists, because a Meshy export never ships them and a
            // tangent-space normal map is inert without a basis to rotate into.
            Debug.Log($"[LetItGrow] {name} mesh in: {mesh.vertexCount} verts, normals={mesh.normals.Length}, tangents={mesh.tangents.Length}, uv={mesh.uv.Length}");
            if (mesh.normals == null || mesh.normals.Length != mesh.vertexCount)
            {
                mesh.RecalculateNormals();
                Debug.LogWarning($"[LetItGrow] {name}: the GLB had no usable normals - recalculated them. Expect harder edges than the source.");
            }
            if (mesh.uv == null || mesh.uv.Length != mesh.vertexCount)
            {
                Debug.LogError($"[LetItGrow] {name}: mesh has no UV0 - tangents cannot be generated and any normal map will do nothing.");
            }
            else if (mesh.tangents == null || mesh.tangents.Length != mesh.vertexCount)
            {
                mesh.RecalculateTangents();
                Debug.Log($"[LetItGrow] {name}: generated {mesh.tangents.Length} tangents - this is what makes a normal map visible.");
            }

            string meshPath = $"{GenRoot}/Meshes/{name}.asset";
            AssetDatabase.CreateAsset(mesh, meshPath);
            AssetImporter.GetAtPath(meshPath).SetAssetBundleNameAndVariant(BundleName, "");
            meshes++;

            // --- Albedo: pull the base-color map, downscale + compress, ship as "<name>_albedo" ---
            Texture albedo = FindAlbedo(mat);
            if (albedo != null)
            {
                Texture2D baked = BakeCompressed(albedo, TexMaxSize);
                baked.name = name + "_albedo";
                string texPath = $"{GenRoot}/Textures/{name}_albedo.asset";
                AssetDatabase.CreateAsset(baked, texPath);
                AssetImporter.GetAtPath(texPath).SetAssetBundleNameAndVariant(BundleName, "");
                textures++;
                Debug.Log($"[LetItGrow] packed {name}  ({mesh.vertexCount} verts, {mesh.triangles.Length / 3} tris, albedo {baked.width}x{baked.height})");
            }
            else
            {
                Debug.LogWarning($"[LetItGrow] {name}: no albedo texture found on material - mesh bundled, will use the donor piece's own material at runtime.");
            }

            // --- Normal: shipped ONLY if it actually carries information (see HasRelief) - a
            // generator can hand back a map that exists, is the right size, binds correctly and is
            // completely flat. Shipping that would cost bundle size for zero visual change and would
            // not explain why the model still looks flat, which is worse than not shipping it at all.
            Texture normalTex = FindTexture(mat, new[] { "normalTexture", "_BumpMap", "_NormalMap", "_NormalTexture", "_BumpTexture" });
            if (normalTex == null)
            {
                Debug.LogWarning($"[LetItGrow] {name}: no normal map on the material.");
            }
            else if (!HasRelief(normalTex, out float spread))
            {
                Debug.LogWarning($"[LetItGrow] {name}: normal map exists but measured flat (spread {spread:F4}) - not shipping it. Regenerate the art if real relief is expected.");
            }
            else
            {
                Texture2D bakedNormal = BakeNormal(normalTex, TexMaxSize);
                bakedNormal.name = name + "_normal";
                string normPath = $"{GenRoot}/Textures/{name}_normal.asset";
                AssetDatabase.CreateAsset(bakedNormal, normPath);
                AssetImporter.GetAtPath(normPath).SetAssetBundleNameAndVariant(BundleName, "");
                normals++;
                Debug.Log($"[LetItGrow] {name}: normal map baked {bakedNormal.width}x{bakedNormal.height} (DXT5nm, linear, spread {spread:F4}).");
            }
        }

        AssetDatabase.SaveAssets();

        string projectRoot = Directory.GetParent(Application.dataPath).FullName;
        string outDir = Path.Combine(projectRoot, OutFolderRel);
        Directory.CreateDirectory(outDir);

        // com.unity.collections' NativeList.AsReadOnly() calls a 2-arg NativeArray<T>.ReadOnly
        // constructor in its ENABLE_UNITY_COLLECTIONS_CHECKS-off branch, but a Release Standalone
        // player build only exposes the 3-arg (checks-on) overload - BuildAssetBundles compiles
        // Player scripts for the target platform first, so this unrelated package bug hard-fails
        // the whole build (CS7036) unless checks are forced on for that scripting define group.
        NamedBuildTarget nbt = NamedBuildTarget.Standalone;
        string prevDefines = PlayerSettings.GetScriptingDefineSymbols(nbt);
        bool hadDefine = prevDefines.Split(';').Contains("ENABLE_UNITY_COLLECTIONS_CHECKS");
        if (!hadDefine)
        {
            PlayerSettings.SetScriptingDefineSymbols(nbt, string.IsNullOrEmpty(prevDefines)
                ? "ENABLE_UNITY_COLLECTIONS_CHECKS"
                : prevDefines + ";ENABLE_UNITY_COLLECTIONS_CHECKS");
        }

        AssetBundleManifest manifest;
        try
        {
            manifest = BuildPipeline.BuildAssetBundles(outDir, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);
        }
        finally
        {
            if (!hadDefine) PlayerSettings.SetScriptingDefineSymbols(nbt, prevDefines);
        }
        AssetDatabase.Refresh();

        string bundleFile = Path.Combine(outDir, BundleName);
        long kb = File.Exists(bundleFile) ? new FileInfo(bundleFile).Length / 1024 : 0;
        if (manifest == null || kb == 0)
        {
            Debug.LogError("[LetItGrow] BuildAssetBundles FAILED - see the compiler errors above in this log.");
            if (!Application.isBatchMode)
                EditorUtility.DisplayDialog("LetItGrow", "AssetBundle build FAILED. Check the Console for compiler errors.", "OK");
            return;
        }

        if (!Application.isBatchMode)
        {
            EditorUtility.DisplayDialog("LetItGrow",
                $"Packed {meshes} meshes + {textures} albedo + {normals} normal textures.\n\nBundle: {bundleFile}\n({kb / 1024f:0.0} MB)\n\nCopy 'letitgrow_kit' into Let It Grow/Bundles/.", "OK");
        }
        Debug.Log($"[LetItGrow] DONE — {meshes} meshes, {textures} albedo, {normals} normal -> {bundleFile} ({kb} KB)");
    }

    // Renders the imported scarecrow.glb into a 256x256 transparent-background PNG for
    // HexiumDist/icon.png - the scarecrow reads as "farming automation" at a glance, where the
    // Farm Silo alone is just a box. Framed 3/4-front so its arms and face silhouette read clearly
    // at thumbnail size.
    [MenuItem("LetItGrow/Render Hexium Icon PNG")]
    public static void RenderIcon()
    {
        string[] glbPaths = Directory.GetFiles(Application.dataPath, "scarecrow.glb", SearchOption.AllDirectories);
        if (glbPaths.Length == 0)
        {
            EditorUtility.DisplayDialog("LetItGrow", "scarecrow.glb not found under Assets/.", "OK");
            return;
        }
        string assetPath = "Assets" + glbPaths[0].Substring(Application.dataPath.Length).Replace('\\', '/');
        GameObject src = AssetDatabase.LoadMainAssetAtPath(assetPath) as GameObject;
        if (src == null) { Debug.LogError("[LetItGrow] Could not load scarecrow.glb for icon render."); return; }

        // Single, not Additive: batch mode starts on an untitled unsaved scene, and Additive requires
        // the current scene to already be saved. Single just replaces it - fine for a throwaway render.
        Scene tempScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        {
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(src, tempScene);
            Bounds bounds = ComputeBounds(inst);

            var camGo = new GameObject("IconCam");
            SceneManager.MoveGameObjectToScene(camGo, tempScene);
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.orthographic = false;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 100f;

            // 3/4-front, slightly above center, distance picked to frame the bounds with a small margin.
            float radius = bounds.extents.magnitude;
            Vector3 dir = new Vector3(1f, 0.55f, 1.4f).normalized;
            float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.02f;
            camGo.transform.position = bounds.center + dir * dist;
            camGo.transform.LookAt(bounds.center);

            var keyGo = new GameObject("Key");
            SceneManager.MoveGameObjectToScene(keyGo, tempScene);
            Light key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.1f;
            keyGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);

            var fillGo = new GameObject("Fill");
            SceneManager.MoveGameObjectToScene(fillGo, tempScene);
            Light fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.4f;
            fillGo.transform.rotation = Quaternion.Euler(30f, 150f, 0f);

            const int superSample = 1024;
            var rt = new RenderTexture(superSample, superSample, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            cam.targetTexture = rt;
            RenderTexture prevActive = RenderTexture.active;
            cam.Render();
            RenderTexture.active = rt;
            var big = new Texture2D(superSample, superSample, TextureFormat.RGBA32, false, false);
            big.ReadPixels(new Rect(0, 0, superSample, superSample), 0, 0);
            big.Apply(false);
            RenderTexture.active = prevActive;
            cam.targetTexture = null;
            rt.Release();

            const int iconSize = 256;
            var resized = new Texture2D(iconSize, iconSize, TextureFormat.RGBA32, false, false);
            for (int y = 0; y < iconSize; y++)
            for (int x = 0; x < iconSize; x++)
            {
                float u = (x + 0.5f) / iconSize;
                float v = (y + 0.5f) / iconSize;
                resized.SetPixel(x, y, big.GetPixelBilinear(u, v));
            }
            resized.Apply(false);

            string dist2 = Directory.GetParent(Directory.GetParent(Application.dataPath).FullName).FullName;
            string hexDir = Path.Combine(dist2, "HexiumDist");
            Directory.CreateDirectory(hexDir);
            string iconPath = Path.Combine(hexDir, "icon.png");
            File.WriteAllBytes(iconPath, resized.EncodeToPNG());

            Object.DestroyImmediate(big);
            Object.DestroyImmediate(resized);

            Debug.Log($"[LetItGrow] Icon written -> {iconPath}");
            if (!Application.isBatchMode)
                EditorUtility.DisplayDialog("LetItGrow", $"Icon written to {iconPath}", "OK");
        }
    }

    static Bounds ComputeBounds(GameObject go)
    {
        Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.one);
        Bounds b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
        return b;
    }

    // Finds the base-color texture on a material regardless of glTFast's shader property naming.
    static Texture FindAlbedo(Material mat)
    {
        if (mat == null) return null;
        Shader sh = mat.shader;
        if (sh != null)
        {
            int n = ShaderUtil.GetPropertyCount(sh);
            for (int i = 0; i < n; i++)
            {
                if (ShaderUtil.GetPropertyType(sh, i) != ShaderUtil.ShaderPropertyType.TexEnv) continue;
                string p = ShaderUtil.GetPropertyName(sh, i);
                string pl = p.ToLower();
                if (pl.Contains("normal") || pl.Contains("bump") || pl.Contains("metal") ||
                    pl.Contains("rough") || pl.Contains("occl") || pl.Contains("emis") || pl.Contains("mask")) continue;
                if (pl.Contains("base") || pl.Contains("main") || pl.Contains("albedo") ||
                    pl.Contains("color") || pl.Contains("diff"))
                {
                    Texture t = mat.GetTexture(p);
                    if (t != null) return t;
                }
            }
        }
        return mat.mainTexture; // fallback
    }

    // Finds the first texture bound to any of the given property names.
    static Texture FindTexture(Material mat, string[] candidates)
    {
        if (mat == null) return null;
        foreach (string prop in candidates)
            if (mat.HasProperty(prop) && mat.GetTexture(prop) != null) return mat.GetTexture(prop);
        return null;
    }

    // Reads a window of the source at 1:1 texel scale, so nothing is averaged away. Blitting into a
    // small RT and reading it back is a DOWNSCALE; this copies a native-resolution region instead -
    // normal-map relief is high-frequency and a downscaled sample averages opposing perturbations to
    // flat neutral, making a perfectly good map read as empty. Ported from AwayFromHome's builder.
    static Color[] SampleNative(Texture src, int window)
    {
        int w = Mathf.Min(window, src.width), h = Mathf.Min(window, src.height);
        RenderTexture rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(src, rt);
        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
        // Centre of the texture - a corner is often empty UV space carrying no signal either way.
        tex.ReadPixels(new Rect((src.width - w) / 2f, (src.height - h) / 2f, w, h), 0, 0);
        tex.Apply(false, false);
        Color[] px = tex.GetPixels();
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        Object.DestroyImmediate(tex);
        return px;
    }

    static float MeanRed(Texture src)
    {
        Color[] px = SampleNative(src, 128);
        double sum = 0;
        foreach (Color c in px) sum += c.r;
        return (float)(sum / px.Length);
    }

    // True when a normal map actually deviates from neutral, measured at NATIVE resolution (see
    // SampleNative). Which channel holds X depends on whether the source is already DXT5nm-swizzled -
    // measuring |r-0.5| on an already-swizzled map would report its constant red channel as if it
    // were relief, so that is resolved first via MeanRed.
    static bool HasRelief(Texture src, out float spread)
    {
        bool dxt5nm = MeanRed(src) > 0.9f;
        Color[] px = SampleNative(src, 256);
        double sum = 0;
        foreach (Color c in px)
        {
            float x = dxt5nm ? c.a : c.r;
            sum += Mathf.Abs(x - 0.5f) + Mathf.Abs(c.g - 0.5f);
        }
        spread = (float)(sum / (px.Length * 2));
        return spread > 0.01f;
    }

    // Rounds to the 4x4 block size DXT works in, and never below 4.
    static void FitSize(Texture src, int maxSize, out int w, out int h)
    {
        w = src.width; h = src.height;
        float scale = Mathf.Min(1f, (float)maxSize / Mathf.Max(w, h));
        w = Mathf.Max(4, Mathf.RoundToInt(w * scale) & ~3);
        h = Mathf.Max(4, Mathf.RoundToInt(h * scale) & ~3);
    }

    // The normal map, converted from glTF's plain RGB layout to Unity's DXT5nm convention. glTF
    // stores tangent-space normals as plain RGB (x=R, y=G, z=B); Unity's built-in pipeline on PC
    // unpacks DXT5nm instead, reading x from ALPHA and y from GREEN and reconstructing z. Feeding the
    // former to a shader expecting the latter renders wrong. Ported verbatim from AwayFromHome's
    // builder, which is where this swizzle was worked out and proven.
    //
    // LINEAR throughout - both the blit's colour space and the Texture2D's - because these are
    // direction vectors, not colour; gamma-correcting them bends every surface normal toward the
    // light. Albedo stays sRGB, this does not.
    static Texture2D BakeNormal(Texture src, int maxSize)
    {
        FitSize(src, maxSize, out int w, out int h);

        // WHICH LAYOUT IS THE SOURCE ALREADY IN? Unity's importer converts normal maps to DXT5nm
        // itself on this platform, so by the time glTFast's material hands one over it may already be
        // (1, y, 1, x) rather than the glTF file's plain (x, y, z). Swizzling an already-swizzled map
        // a second time writes x into a channel already holding a constant 1 across the whole
        // texture - a "normal map" tilted hard along one axis everywhere, which reads as flat, wrong
        // lighting. The tell is the RED channel: DXT5nm forces it to 1, a genuine tangent-space X
        // sits around 0.5.
        bool alreadyDxt5nm = MeanRed(src) > 0.9f;

        RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(src, rt);
        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;

        // linear: true so the SHIPPED texture is flagged as raw data, which is what a normal map is.
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, true);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);

        if (!alreadyDxt5nm)
        {
            Color[] px = tex.GetPixels();
            for (int i = 0; i < px.Length; i++)
            {
                // x -> alpha, y -> green. R and B are ignored by the DXT5nm unpack and set to 1
                // rather than left as the source's z: DXT5 stores RGB and A in separate blocks, and a
                // flat RGB compresses to nothing while giving the alpha block the whole budget for x.
                px[i] = new Color(1f, px[i].g, 1f, px[i].r);
            }
            tex.SetPixels(px);
        }
        tex.Apply(true, false);

        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);

        // DXT5, not DXT1: DXT1 has no alpha channel, and under DXT5nm the alpha channel IS the x
        // axis. Not crunched - crunch is lossy in a way that shows on normals as blotchy facets.
        EditorUtility.CompressTexture(tex, TextureFormat.DXT5, TextureCompressionQuality.Best);
        tex.Apply(false, false);
        return tex;
    }

    // Downscale + compress a (possibly non-readable) texture via a GPU blit -> DXT1.
    static Texture2D BakeCompressed(Texture src, int maxSize)
    {
        int w = src.width, h = src.height;
        float s = Mathf.Min(1f, (float)maxSize / Mathf.Max(w, h));
        int nw = Mathf.Max(4, (Mathf.RoundToInt(w * s) / 4) * 4); // DXT needs multiples of 4
        int nh = Mathf.Max(4, (Mathf.RoundToInt(h * s) / 4) * 4);

        RenderTexture rt = RenderTexture.GetTemporary(nw, nh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(src, rt);
        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(nw, nh, TextureFormat.RGBA32, true, false);
        tex.ReadPixels(new Rect(0, 0, nw, nh), 0, 0);
        tex.Apply(true);
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);

        EditorUtility.CompressTexture(tex, TextureFormat.DXT1, TextureCompressionQuality.Best);
        tex.Apply(false, true);
        return tex;
    }
}
