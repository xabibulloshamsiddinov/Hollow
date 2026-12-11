using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Hallow.EditorTools
{
    /// <summary>The user's Nature models (Asset/Nature, prepared by Tools/blender/build_nature.py):
    /// the pine, three wind-animated trees and the big festive tree. Builds their URP materials from
    /// nature_manifest.json, remaps the FBX materials to them and makes the trees' wind clips from the
    /// model's own morph animation (sampled into the manifest).</summary>
    public static class NatureAssets
    {
        const string Root = NatureImportPostprocessor.Root;
        const string MatDir = "Assets/Hallow/Materials/Nature";

        [Serializable] class Manifest { public List<ModelInfo> models; }

        [Serializable]
        class ModelInfo
        {
            public string name, fbx;
            public List<MatInfo> materials;
            public MorphInfo morph;
        }

        [Serializable]
        class MatInfo
        {
            public string name, kind, albedo, normal;
            public float[] color, emission;
            public float smoothness, metallic;
        }

        [Serializable]
        class MorphInfo
        {
            public float fps;
            public int frames;
            public string[] keys;
            public float[] weights;
        }

        static Manifest manifest;
        static readonly Dictionary<string, AnimationClip> Clips = new();

        public static Material Outline { get; private set; }

        /// <summary>Materials, remaps and wind clips. Call once per setup, before building the scene.</summary>
        public static void Prepare()
        {
            string path = Root + "nature_manifest.json";
            if (!File.Exists(path)) throw new Exception("nature manifest missing: run Tools/blender/build_nature.py");
            manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(path));
            Directory.CreateDirectory(MatDir);
            Clips.Clear();

            foreach (var model in manifest.models)
            {
                var importer = (ModelImporter)AssetImporter.GetAtPath(model.fbx) ?? throw new Exception($"{model.fbx} not imported");
                bool changed = false;
                foreach (var info in model.materials)
                {
                    var mat = MakeMaterial(info);
                    var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), info.name);
                    if (importer.GetExternalObjectMap().TryGetValue(id, out var cur) && cur == mat) continue;
                    importer.AddRemap(id, mat);
                    changed = true;
                }
                if (changed) importer.SaveAndReimport();
            }
            AssetDatabase.SaveAssets();

            foreach (var model in manifest.models)
                if (model.morph != null && model.morph.frames > 0 && model.morph.keys != null && model.morph.keys.Length > 0)
                    Clips[model.name] = WindClip(model);

            foreach (var model in manifest.models)
            {
                var go = Model(model.name);
                var b = Bounds(go);
                Debug.Log($"[NatureAssets] {model.name}: size {b.size} min {b.min} renderers {go.GetComponentsInChildren<Renderer>(true).Length}");
            }
        }

        public static GameObject Model(string name)
        {
            foreach (var m in manifest.models)
                if (m.name == name)
                    return AssetDatabase.LoadAssetAtPath<GameObject>(m.fbx) ?? throw new Exception($"{m.fbx} missing");
            throw new Exception($"nature model {name} not in the manifest");
        }

        public static AnimationClip Wind(string name) => Clips.TryGetValue(name, out var c) ? c : null;

        /// <summary>World-space bounds of all renderers of a model asset (at the identity transform).</summary>
        public static Bounds Bounds(GameObject asset)
        {
            var go = Object.Instantiate(asset);
            try
            {
                var rs = go.GetComponentsInChildren<Renderer>(true);
                var b = rs.Length > 0 ? rs[0].bounds : new Bounds();
                foreach (var r in rs) b.Encapsulate(r.bounds);
                return b;
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // ------------------------------------------------------------------ materials

        static Texture2D Tex(string path, bool normal)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return null;
            var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (ti.textureType != type || ti.maxTextureSize != 2048 || (!normal && !ti.alphaIsTransparency && ti.DoesSourceTextureHaveAlpha()))
            {
                ti.textureType = type;
                ti.maxTextureSize = 2048;
                ti.mipmapEnabled = true;
                if (!normal)
                {
                    ti.sRGBTexture = true;
                    ti.alphaIsTransparency = ti.DoesSourceTextureHaveAlpha();
                    ti.mipMapsPreserveCoverage = ti.alphaIsTransparency;
                    ti.alphaTestReferenceValue = 0.5f;
                }
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Color C(float[] a, float alpha = 1f) =>
            a == null || a.Length < 3 ? Color.white : new Color(a[0], a[1], a[2], a.Length > 3 ? a[3] : alpha);

        static Material Load(string name, string shaderName)
        {
            string path = $"{MatDir}/{name}.mat";
            var shader = Shader.Find(shaderName) ?? throw new Exception($"shader {shaderName} missing");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            else if (m.shader != shader) m.shader = shader;
            m.enableInstancing = true;
            return m;
        }

        /// <summary>Leaves and pine needles carry their shape in the texture alpha.</summary>
        static bool IsFoliage(MatInfo info) =>
            info.kind == "cutout" || info.name == "Tree_Leaf" || info.name == "Tree_Branch" || info.name == "Pine_Leaves";

        static Material MakeMaterial(MatInfo info)
        {
            Material m;
            switch (info.kind)
            {
                case "twinkle":
                {
                    m = Load(info.name, "Hallow/Twinkle");
                    var e = C(info.emission);
                    // the bulbs carry their own colour in the vertex colours; the strings are one colour
                    float k = info.name == "Xmas_Bulbs" ? 2.2f : 1.1f;
                    m.SetColor("_Color", new Color(e.r * k, e.g * k, e.b * k, 1f));
                    m.SetFloat("_Speed", info.name == "Xmas_Bulbs" ? 2.6f : 1.6f);
                    m.SetFloat("_Min", info.name == "Xmas_Bulbs" ? 0.18f : 0.35f);
                    break;
                }
                case "snow":
                    m = Load(info.name, "Hallow/Snowfall");
                    m.SetColor("_Color", new Color(1.6f, 1.7f, 1.9f, 1f));
                    break;
                case "outline":
                    m = Load(info.name, "Universal Render Pipeline/Unlit");
                    m.SetColor("_BaseColor", new Color(0.01f, 0.012f, 0.01f, 1f));
                    m.SetFloat("_Cull", (float)CullMode.Back);
                    Outline = m;
                    break;
                default:
                {
                    m = Load(info.name, "Universal Render Pipeline/Lit");
                    bool foliage = IsFoliage(info);
                    var albedo = Tex(info.albedo, false);
                    var normal = Tex(info.normal, true);
                    m.SetColor("_BaseColor", C(info.color));
                    m.SetTexture("_BaseMap", albedo);
                    m.SetTextureScale("_BaseMap", Vector2.one);
                    if (normal != null)
                    {
                        m.SetTexture("_BumpMap", normal);
                        m.SetFloat("_BumpScale", 1f);
                        m.EnableKeyword("_NORMALMAP");
                    }
                    else
                    {
                        m.SetTexture("_BumpMap", null);
                        m.DisableKeyword("_NORMALMAP");
                    }
                    // glossy leaves look plastic at dusk: keep foliage matte
                    m.SetFloat("_Smoothness", foliage ? Mathf.Min(info.smoothness, 0.12f) : Mathf.Min(info.smoothness, 0.7f));
                    m.SetFloat("_Metallic", Mathf.Min(info.metallic, 0.8f));
                    var em = C(info.emission);
                    if (em.maxColorComponent > 0.001f)
                    {
                        m.EnableKeyword("_EMISSION");
                        m.SetColor("_EmissionColor", em);
                        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                        if (albedo != null) m.SetTexture("_EmissionMap", albedo);
                    }
                    else
                    {
                        m.DisableKeyword("_EMISSION");
                        m.SetColor("_EmissionColor", Color.black);
                    }
                    if (foliage && albedo != null)
                    {
                        m.SetFloat("_AlphaClip", 1f);
                        m.SetFloat("_Cutoff", 0.45f);
                        m.EnableKeyword("_ALPHATEST_ON");
                        m.SetFloat("_Cull", (float)CullMode.Off);
                        m.renderQueue = (int)RenderQueue.AlphaTest;
                        m.SetOverrideTag("RenderType", "TransparentCutout");
                    }
                    else
                    {
                        m.SetFloat("_AlphaClip", 0f);
                        m.DisableKeyword("_ALPHATEST_ON");
                        m.SetFloat("_Cull", (float)CullMode.Back);
                        m.renderQueue = -1;
                        m.SetOverrideTag("RenderType", "");
                    }
                    break;
                }
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        // ------------------------------------------------------------------ wind

        /// <summary>Legacy looping clip that drives the tree's shape keys with the model's own wind animation.</summary>
        static AnimationClip WindClip(ModelInfo model)
        {
            var asset = Model(model.name);
            var (host, mesh) = MorphMesh(asset);
            if (host == null)
            {
                Debug.LogWarning($"[NatureAssets] {model.name}: no mesh with blend shapes (shape keys not imported?)");
                return null;
            }
            Debug.Log($"[NatureAssets] {model.name}: {mesh.blendShapeCount} blend shapes on {host.name} " +
                      $"({(host.GetComponent<SkinnedMeshRenderer>() != null ? "skinned" : "mesh")} renderer)");
            string relPath = AnimationUtility.CalculateTransformPath(host, asset.transform);
            var morph = model.morph;
            int keys = morph.keys.Length;
            var clip = new AnimationClip { name = model.name + "_Wind", legacy = true, frameRate = morph.fps, wrapMode = WrapMode.Loop };
            for (int k = 0; k < keys; k++)
            {
                if (mesh.GetBlendShapeIndex(morph.keys[k]) < 0)
                {
                    Debug.LogWarning($"[NatureAssets] {model.name}: blend shape {morph.keys[k]} missing");
                    continue;
                }
                var curve = new AnimationCurve();
                for (int f = 0; f < morph.frames; f++)
                {
                    int i = f * keys + k;
                    if (i >= morph.weights.Length) break;
                    curve.AddKey(new Keyframe(f / morph.fps, morph.weights[i] * 100f));
                }
                for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
                clip.SetCurve(relPath, typeof(SkinnedMeshRenderer), "blendShape." + morph.keys[k], curve);
            }
            string path = Path.GetDirectoryName(model.fbx)!.Replace('\\', '/') + $"/{model.name}_Wind.anim";
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(clip, existing);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(clip, path);
            return clip;
        }

        /// <summary>The part of a model that carries the wind blend shapes (skinned or plain renderer).</summary>
        static (Transform host, Mesh mesh) MorphMesh(GameObject root)
        {
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr.sharedMesh != null && smr.sharedMesh.blendShapeCount > 0)
                    return (smr.transform, smr.sharedMesh);
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null && mf.sharedMesh.blendShapeCount > 0)
                    return (mf.transform, mf.sharedMesh);
            return (null, null);
        }

        // ------------------------------------------------------------------ placement

        /// <summary>One nature model in the scene. Animated trees keep their skinned renderer and sway in the
        /// wind; static ones (far away) get plain mesh renderers, which are much cheaper.</summary>
        public static GameObject Place(string name, Transform parent, Vector3 pos, float yaw, float scale, bool animate)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(Model(name));
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = Vector3.one * scale;
            go.layer = Hallow.Core.Layers.Environment;
            var clip = Wind(name);
            if (go.TryGetComponent(out Animation imported)) Object.DestroyImmediate(imported); // legacy rig leftovers
            if (animate && clip != null)
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    // blend shapes need a skinned renderer to be animated
                    if (mf.sharedMesh == null || mf.sharedMesh.blendShapeCount == 0) continue;
                    var host = mf.gameObject;
                    var mesh = mf.sharedMesh;
                    var mats = host.GetComponent<MeshRenderer>().sharedMaterials;
                    Object.DestroyImmediate(host.GetComponent<MeshRenderer>());
                    Object.DestroyImmediate(mf);
                    var skinned = host.AddComponent<SkinnedMeshRenderer>();
                    skinned.sharedMesh = mesh;
                    skinned.sharedMaterials = mats;
                    var bounds = mesh.bounds;
                    bounds.Expand(2.5f); // room for the sway
                    skinned.localBounds = bounds;
                }
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                smr.gameObject.layer = Hallow.Core.Layers.Environment;
                if (animate && clip != null)
                {
                    smr.updateWhenOffscreen = false;
                    smr.skinnedMotionVectors = false;
                    continue;
                }
                // static copy: same mesh drawn without skinning
                var host = smr.gameObject;
                var mesh = smr.sharedMesh;
                var mats = smr.sharedMaterials;
                Object.DestroyImmediate(smr);
                host.AddComponent<MeshFilter>().sharedMesh = mesh;
                host.AddComponent<MeshRenderer>().sharedMaterials = mats;
            }
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Hallow.Core.Layers.Environment;
            if (animate && clip != null)
            {
                var anim = go.AddComponent<Animation>();
                anim.clip = clip;
                anim.AddClip(clip, clip.name);
                anim.playAutomatically = false;
                anim.cullingType = AnimationCullingType.BasedOnRenderers;
                go.AddComponent<Hallow.Util.MorphSway>();
            }
            return go;
        }
    }
}
