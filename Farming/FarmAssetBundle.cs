using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Loads the optional Meshy-authored art bundle (see the Unity bundle-builder project referenced
    // in the mod's plan doc). Every call here is a deliberate no-op when the bundle isn't embedded
    // yet, so the mod ships and works today with donor meshes and swaps to real art the moment
    // Bundles/letitgrow_kit exists and is rebuilt in.
    public static class FarmAssetBundle
    {
        private const string BundleName = "letitgrow_kit";

        private static bool _tried;
        private static AssetBundle _bundle;
        private static readonly Dictionary<string, Mesh> MeshCache = new Dictionary<string, Mesh>();

        public static bool Available => _bundle != null;

        public static bool Load()
        {
            if (_tried)
            {
                return _bundle != null;
            }
            _tried = true;

            try
            {
                Assembly assembly = Assembly.GetExecutingAssembly();
                string resourceName = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(BundleName));
                if (resourceName != null)
                {
                    using (Stream stream = assembly.GetManifestResourceStream(resourceName))
                    {
                        _bundle = AssetBundle.LoadFromStream(stream);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"LetItGrow: failed to load '{BundleName}', using donor meshes. {e}");
                _bundle = null;
            }

            if (_bundle == null)
            {
                Plugin.Log.LogInfo($"LetItGrow: no '{BundleName}' embedded resource yet - pieces will use donor meshes.");
            }
            return _bundle != null;
        }

        // Hides every donor MeshRenderer (across every LOD level, if any) and adds ONE fresh visual
        // child - with our mesh + a material painted onto a cloned copy of the donor's own material,
        // never a new shader - parented DIRECTLY to the piece root. No-ops completely - donor mesh/
        // material untouched - if the bundle or this module isn't found.
        //
        // CORRECTION: the first version of this method repositioned the donor's OWN MeshFilter
        // transform in place. That transform's height above the piece's placement point depends on
        // the WHOLE ancestor chain up to the root, not just its immediate parent - and a donor like
        // wood_pole2 nests its mesh inside an LODGroup with its own pre-existing offset, so writing a
        // "corrected" localPosition on top of an unknown existing ancestor offset over- or
        // under-corrected depending on the donor (reported in-game: the Scarecrow went too HIGH, the
        // Farm Silo stayed too LOW - two different donors, two different ancestor chains, opposite
        // errors from the same bug). Parenting a fresh object directly to the root removes the
        // ancestor chain from the equation entirely: `SetParent(root, false)` guarantees the new
        // child's local space IS root space, so the only offset that exists is the one this method
        // itself applies.
        public static void TryDressMesh(GameObject prefab, string moduleName)
        {
            if (prefab == null || _bundle == null)
            {
                return;
            }

            Mesh mesh = GetMesh(moduleName);
            if (mesh == null)
            {
                return;
            }

            MeshRenderer[] donorRenderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
            if (donorRenderers.Length == 0)
            {
                return;
            }

            Material donorMaterial = PickDonorMaterial(prefab, donorRenderers);
            Material dressedMaterial = BuildMaterial(moduleName, donorMaterial);
            if (dressedMaterial == null)
            {
                return;
            }
            Plugin.Log.LogInfo(
                $"LetItGrow: {moduleName} wears a clone of donor material '{donorMaterial.name}' " +
                $"(shader '{donorMaterial.shader?.name}').");

            // Hide rather than destroy - donors like wood_pole2 carry an LODGroup with more than one
            // MeshRenderer (one per LOD level); leaving any of them visible would show the donor's own
            // mesh at distance once the piece switched LODs. Hiding (not destroying) also leaves
            // whatever else those GameObjects might carry (colliders, VFX anchors) untouched.
            foreach (MeshRenderer donorRenderer in donorRenderers)
            {
                donorRenderer.enabled = false;
            }

            GameObject visual = new GameObject("LetItGrow_Visual");
            visual.transform.SetParent(prefab.transform, false);

            // The Meshy-authored mesh is centred on its own origin (bounds.center == (0,0,0)), but a
            // Valheim piece's origin is the point placed ON the terrain surface - drawn unmodified,
            // roughly half of it would sit underground. Lift it by however far its own lowest point
            // sits below its own origin, computed from the mesh itself so this stays correct if the
            // art is ever regenerated at a different height or pivot. This is now the ONLY transform
            // in play, since `visual` has no other ancestor between it and the piece root.
            //
            // That bounds-based lift is still a GEOMETRIC GUESS at where "the ground" is meant to be,
            // and it measurably guessed wrong for the Scarecrow (a tall, pole-shaped model whose
            // lowest vertices are a buried-post tip rather than the visible ground contact point) while
            // landing correctly for the Farm Silo (a squat, self-contained shape where the two coincide)
            // - reported in-game: "silo is perfect, scarecrow still too high". Rather than hardcode a
            // blind correction with no way to verify it, ApplyOffset applies a small per-module MANUAL
            // nudge on top of the auto-guess, live-tunable via ConfigManager (section 11) with no
            // rebuild required.
            visual.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = visual.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = dressedMaterial;

            ApplyOffset(visual.transform, mesh, moduleName);
        }

        // THE DONOR MATERIAL. Valheim 1.0 gave every snow-capable piece a snow-cap child, and on both
        // donors it is the FIRST MeshRenderer in the hierarchy: wood_pole2's 'pole_top_snow' and
        // piece_chest_wood's 'floor_2x2_snow', wearing 'Valheim/Snow Mesh' - a shader that extrudes
        // geometry into a snow shell. Cloning "the first renderer's material" painted the whole model
        // with it and every triangle stretched into a strip (first 1.0 client look, 2026-09-12; the
        // Keeper Stone next to it was fine because sign_notext has no snow child). Choose by what the
        // renderer wears, never by position: the piece's own surface shader, Custom/Piece - the same
        // one AwayFromHome's stone ends up on - preferring the WearNTear 'new' visual, the piece as
        // built. The Snow Mesh material is never a candidate.
        private const string PieceShaderName = "Custom/Piece";
        private const string SnowShaderName = "Valheim/Snow Mesh";

        private static Material PickDonorMaterial(GameObject prefab, MeshRenderer[] renderers)
        {
            WearNTear wearNTear = prefab.GetComponent<WearNTear>();
            if (wearNTear != null && wearNTear.m_new != null)
            {
                MeshRenderer fresh = wearNTear.m_new.GetComponentInChildren<MeshRenderer>(true);
                if (fresh != null && WearsShader(fresh.sharedMaterial, PieceShaderName))
                {
                    return fresh.sharedMaterial;
                }
            }

            foreach (MeshRenderer renderer in renderers)
            {
                if (WearsShader(renderer.sharedMaterial, PieceShaderName))
                {
                    return renderer.sharedMaterial;
                }
            }

            foreach (MeshRenderer renderer in renderers)
            {
                Material material = renderer.sharedMaterial;
                if (material != null && !WearsShader(material, SnowShaderName))
                {
                    return material;
                }
            }

            return renderers[0].sharedMaterial;
        }

        private static bool WearsShader(Material material, string shaderName) =>
            material != null && material.shader != null && material.shader.name == shaderName;

        // Repositions the already-built "LetItGrow_Visual" child in place (no mesh/material rebuild)
        // so a config change to the manual nudge takes effect immediately on the shared piece
        // template - only pieces placed AFTER the change pick it up; anything already placed in the
        // world keeps whatever position it was instantiated with.
        public static void ReapplyOffset(GameObject prefab, string moduleName)
        {
            if (prefab == null)
            {
                return;
            }

            Transform visual = prefab.transform.Find("LetItGrow_Visual");
            Mesh mesh = MeshCache.TryGetValue(moduleName, out Mesh cached) ? cached : null;
            if (visual == null || mesh == null)
            {
                return;
            }

            ApplyOffset(visual, mesh, moduleName);
        }

        private static float GetManualOffset(string moduleName)
        {
            switch (moduleName)
            {
                case "scarecrow": return ConfigManager.ScarecrowVisualYOffset.Value;
                case "farm_silo": return ConfigManager.FarmSiloVisualYOffset.Value;
                default: return 0f;
            }
        }

        private static void ApplyOffset(Transform visual, Mesh mesh, string moduleName)
        {
            float autoLift = -mesh.bounds.min.y;
            float manualNudge = GetManualOffset(moduleName);
            float finalY = autoLift + manualNudge;
            visual.localPosition = new Vector3(0f, finalY, 0f);

            if (ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo(
                    $"LetItGrow: {moduleName} visual Y - mesh.bounds.min.y={mesh.bounds.min.y:F4}, auto lift={autoLift:F4}, " +
                    $"manual nudge={manualNudge:F4}, final={finalY:F4}. Tune via the '{moduleName}' entry in config " +
                    "section '11 - Visual Tuning (Local)' and re-place a test piece to see it move.");
            }
        }

        // Clones the donor's own material (never swaps shader - stays pipeline-proof, can't render
        // pink) and paints the bundle's albedo/normal onto it. A missing texture never breaks the
        // mesh swap - the donor material is returned as-is if nothing could be bound.
        private static Material BuildMaterial(string moduleName, Material donorMaterial)
        {
            if (donorMaterial == null)
            {
                return null;
            }

            try
            {
                Texture2D albedo = _bundle.LoadAsset<Texture2D>(moduleName + "_albedo");
                Texture2D normal = _bundle.LoadAsset<Texture2D>(moduleName + "_normal");
                if (albedo == null && normal == null)
                {
                    return donorMaterial;
                }

                Material material = new Material(donorMaterial) { name = moduleName + "_mat" };

                if (albedo != null)
                {
                    material.mainTexture = albedo;
                }

                if (normal != null)
                {
                    // Valheim's piece shaders vary which normal-map property they expose; probe the
                    // usual names rather than assuming one. Without this the model has a mesh and a
                    // colour but no relief at all - the exact "looks flat" symptom this addresses.
                    foreach (string prop in new[] { "_BumpMap", "_NormalMap", "_NormalTex" })
                    {
                        if (!material.HasProperty(prop))
                        {
                            continue;
                        }
                        material.SetTexture(prop, normal);
                        material.EnableKeyword("_NORMALMAP");
                        if (material.HasProperty("_BumpScale"))
                        {
                            material.SetFloat("_BumpScale", 1f);
                        }
                        break;
                    }
                }

                NeutraliseDonorSurface(material, moduleName);
                DumpMaterial(material, moduleName);
                return material;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"LetItGrow: could not dress {moduleName}'s material, it will wear the donor's as-is. {e}");
                return donorMaterial;
            }
        }

        // THE MODELS LOOKED WRONG, AND THIS IS WHY - the lesson AwayFromHome paid four releases for
        // (1.0.2 -> 1.0.6, its Keeper Stone; see AwayFromHome/KeeperStone.cs NeutraliseDonorSurface and
        // its CHANGELOG "[1.0.6] The Texture Was Never the Problem"), ported here verbatim in intent.
        //
        // Cloning the donor keeps Valheim's own shader - which is the point - but a clone keeps the
        // donor's ENTIRE surface description, and only the albedo/normal slots were being overwritten.
        // Both donors here are WOODEN PLANK pieces (wood_pole2, piece_chest_wood), which is the worst case:
        //
        //   * TEXTURE TILING. Every texture slot carries a hidden scale/offset (_MainTex_ST and friends)
        //     that is not a declared shader property - no property dump shows it, SetTexture does not
        //     reset it. A plank texture is TILED along a pole or across a chest; a Meshy asset is one
        //     fragmented atlas mapped 1:1 onto the mesh. Any tiling slides every UV island onto the wrong
        //     part of the atlas: not a stretched texture but confetti - hard-edged patches of the wrong
        //     colours all over the model, while the mesh, UVs and texture are each byte-perfect.
        //   * THE TINT. Custom/Piece multiplies _Color into _MainTex, re-colouring the artwork with
        //     whatever the plank was authored with. A glTF with no baseColorFactor means white.
        //   * VALUE NOISE. Custom/Piece multiplies world-space noise into the albedo so a wall of identical
        //     planks does not read as tiled. On a one-off hand-textured model it is just mottle.
        //   * GLOSS / DETAIL MAPS and metallic/smoothness, describing varnished wood sampled through our
        //     unrelated UVs - the "wet, faceted, pale" look. Cleared to a matte, non-metallic surface,
        //     which is right for straw, cloth and weathered planks and impossible to get subtly wrong
        //     (binding the glTF's metallicRoughness would need a per-shader channel repack).
        //
        // Old values are LOGGED BEFORE THE RESET, so a client log states what the donor had.
        private static void NeutraliseDonorSurface(Material m, string moduleName)
        {
            try
            {
                string[] leftoverMaps =
                {
                    "_MetallicGlossMap", "_MetalGlossMap", "_SpecGlossMap", "_GlossMap",
                    "_OcclusionMap", "_ParallaxMap", "_DetailAlbedoMap", "_DetailNormalMap", "_DetailMask",
                    "_StyleTex", "_PaintMask", "_MossTex"
                };
                var cleared = new List<string>();
                foreach (string prop in leftoverMaps)
                {
                    if (!m.HasProperty(prop) || m.GetTexture(prop) == null) continue;
                    m.SetTexture(prop, null);
                    cleared.Add(prop);
                }

                var set = new List<string>();
                foreach (string prop in new[] { "_Metallic", "_MetalGloss", "_Metallicness" })
                    if (m.HasProperty(prop)) { m.SetFloat(prop, 0f); set.Add(prop + "=0"); }
                // Slightly above zero so rain still reads on it; a dead-flat 0 looks like paper when wet.
                foreach (string prop in new[] { "_Glossiness", "_Smoothness", "_Gloss" })
                    if (m.HasProperty(prop)) { m.SetFloat(prop, 0.15f); set.Add(prop + "=0.15"); }

                foreach (string prop in new[] { "_Color", "_BaseColor", "_TintColor" })
                    if (m.HasProperty(prop)) { m.SetColor(prop, Color.white); set.Add(prop + "=white"); }

                foreach (string prop in new[] { "_ValueNoise", "_ValueNoiseVertex" })
                    if (m.HasProperty(prop)) { m.SetFloat(prop, 0f); set.Add(prop + "=0"); }

                var tiling = new List<string>();
                foreach (string prop in new[] { "_MainTex", "_BumpMap", "_NormalMap", "_EmissionMap", "_MetallicTex", "_MetallicGlossMap" })
                {
                    if (!m.HasProperty(prop)) continue;
                    Vector2 scale = m.GetTextureScale(prop), offset = m.GetTextureOffset(prop);
                    if (scale != Vector2.one || offset != Vector2.zero)
                        tiling.Add($"{prop} was scale={scale} offset={offset}");
                    m.SetTextureScale(prop, Vector2.one);
                    m.SetTextureOffset(prop, Vector2.zero);
                }
                set.Add(tiling.Count == 0
                    ? "texture tiling already identity"
                    : "texture tiling reset to identity (" + string.Join("; ", tiling.ToArray()) + ")");

                Plugin.Log.LogInfo(
                    $"LetItGrow: {moduleName} - neutralised the donor's surface: cleared [{(cleared.Count == 0 ? "nothing" : string.Join(", ", cleared.ToArray()))}], " +
                    $"set [{(set.Count == 0 ? "nothing" : string.Join(", ", set.ToArray()))}]." + HeadlessNote);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"LetItGrow: could not neutralise {moduleName}'s donor surface (non-fatal, it may look tiled or glossy). {e}");
            }
        }

        // What the shader ACTUALLY carries after dressing - textures WITH their scale/offset, scalars and
        // colours. AwayFromHome's dump left colours and tiling out for a whole release cycle, and those
        // were exactly the two things wrong; this prints both so an appearance report can be read off a
        // client log instead of guessed at.
        private static void DumpMaterial(Material m, string moduleName)
        {
            try
            {
                Shader sh = m.shader;
                if (sh == null) return;

                var textures = new List<string>();
                var numbers = new List<string>();
                var colours = new List<string>();
                int count = sh.GetPropertyCount();
                for (int i = 0; i < count; i++)
                {
                    string name = sh.GetPropertyName(i);
                    switch (sh.GetPropertyType(i))
                    {
                        case UnityEngine.Rendering.ShaderPropertyType.Texture:
                            Texture t = m.GetTexture(name);
                            textures.Add($"{name}={(t != null ? t.name : "-")}[st {m.GetTextureScale(name)}/{m.GetTextureOffset(name)}]");
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Float:
                        case UnityEngine.Rendering.ShaderPropertyType.Range:
                            numbers.Add($"{name}={m.GetFloat(name):0.##}");
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Color:
                        case UnityEngine.Rendering.ShaderPropertyType.Vector:
                            colours.Add($"{name}={m.GetColor(name)}");
                            break;
                    }
                }

                Plugin.Log.LogInfo($"LetItGrow: {moduleName} shader '{sh.name}' textures: {string.Join(", ", textures.ToArray())}{HeadlessNote}");
                Plugin.Log.LogInfo($"LetItGrow: {moduleName} shader '{sh.name}' scalars: {string.Join(", ", numbers.ToArray())}");
                Plugin.Log.LogInfo($"LetItGrow: {moduleName} shader '{sh.name}' colours: {string.Join(", ", colours.ToArray())}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"LetItGrow: could not dump {moduleName}'s material (non-fatal, diagnostics only). {e}");
            }
        }

        // On a dedicated server Valheim's shaders do not load: the donor falls back to
        // Hidden/InternalErrorShader, which declares no properties, so every line above reads as
        // "nothing set". Labelled, because AwayFromHome had this exact line mistaken for the cause of an
        // appearance bug - it says nothing about how a client draws the piece.
        private static string HeadlessNote =>
            SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null
                ? " (no graphics device - shaders do not load headlessly, so this says nothing about how a client renders it)"
                : "";

        private static Mesh GetMesh(string moduleName)
        {
            if (MeshCache.TryGetValue(moduleName, out Mesh cached))
            {
                return cached;
            }

            Mesh mesh = null;
            try
            {
                mesh = _bundle.LoadAsset<Mesh>(moduleName);
            }
            catch
            {
                // Module not in the bundle - leave the donor mesh alone.
            }

            MeshCache[moduleName] = mesh;
            return mesh;
        }
    }
}
