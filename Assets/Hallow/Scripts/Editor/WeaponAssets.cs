using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Hallow.EditorTools
{
    /// <summary>The user's weapon models (Asset/spec_assets, prepared by Tools/blender/build_weapons.py):
    /// the rifle, M16, AK-47 and minigun the players carry (one per weapon tier) and the machine gun turret.
    /// Builds their URP materials from weapons_manifest.json and remaps the FBX materials to them.</summary>
    public static class WeaponAssets
    {
        const string Root = WeaponImportPostprocessor.Root;
        const string MatDir = "Assets/Hallow/Materials/Weapons";

        /// <summary>Hand weapons by tier (index = <c>PlayerWeapon.Tier</c>).</summary>
        public static readonly string[] TierModels = { "Rifle", "M16", "AK47", "MachineGun" };

        [Serializable]
        class Manifest
        {
            public List<HandInfo> weapons;
            public TurretInfo turret;
        }

        [Serializable]
        class HandInfo
        {
            public string name, fbx;
            public float length, muzzle, bore, bottom, top;
            public List<MatInfo> materials;
        }

        [Serializable]
        class TurretInfo
        {
            public string name, fbx;
            public float height;
            public float[] swivel, gun, muzzle;
            public List<MatInfo> materials;
        }

        [Serializable]
        class MatInfo
        {
            public string name, kind, albedo, normal, metallicMap;
            public float[] color, emission;
            public float smoothness, metallic;
        }

        static Manifest manifest;

        /// <summary>Materials and remaps. Call once per setup, before building the prefabs.</summary>
        public static void Prepare()
        {
            string path = Root + "weapons_manifest.json";
            if (!File.Exists(path)) throw new Exception("weapons manifest missing: run Tools/blender/build_weapons.py");
            manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(path));
            Directory.CreateDirectory(MatDir);
            foreach (var w in manifest.weapons) Remap(w.fbx, w.materials);
            Remap(manifest.turret.fbx, manifest.turret.materials);
            AssetDatabase.SaveAssets();

            foreach (var w in manifest.weapons)
            {
                var b = NatureAssets.Bounds(Load(w.fbx));
                Debug.Log($"[WeaponAssets] {w.name} root rotation {Load(w.fbx).transform.localEulerAngles}");
                Debug.Log($"[WeaponAssets] {w.name}: size {b.size} min {b.min} max {b.max} muzzle z {w.muzzle} bore {w.bore}");
            }
            var t = Load(manifest.turret.fbx);
            var tb = NatureAssets.Bounds(t);
            var kids = new List<string>();
            foreach (Transform c in t.transform) kids.Add($"{c.name}@{c.localPosition}");
            Debug.Log($"[WeaponAssets] Turret: size {tb.size} min {tb.min} max {tb.max} parts {string.Join(", ", kids)}");
        }

        static GameObject Load(string fbx) => AssetDatabase.LoadAssetAtPath<GameObject>(fbx) ?? throw new Exception($"{fbx} missing");

        static void Remap(string fbx, List<MatInfo> mats)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx) ?? throw new Exception($"{fbx} not imported");
            bool changed = false;
            foreach (var info in mats)
            {
                var mat = MakeMaterial(info);
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), info.name);
                if (importer.GetExternalObjectMap().TryGetValue(id, out var cur) && cur == mat) continue;
                importer.AddRemap(id, mat);
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
        }

        static HandInfo Hand(string name)
        {
            if (manifest == null) throw new Exception("WeaponAssets.Prepare() was not called");
            foreach (var w in manifest.weapons)
                if (w.name == name)
                    return w;
            throw new Exception($"weapon {name} not in the manifest");
        }

        /// <summary>Where the left hand holds the gun (distance in front of the grip, metres).</summary>
        public static float ForeGrip(string name) => name switch
        {
            "Rifle" => 0.36f,
            "M16" => 0.34f,
            "AK47" => 0.3f,
            _ => 0.3f,
        };

        /// <summary>A hand weapon under `parent`: origin at the pistol grip, barrel along +Z.</summary>
        public static Transform Gun(string name, Transform parent, string goName, out Transform muzzle)
        {
            var info = Hand(name);
            var src = Load(info.fbx);
            var go = Object.Instantiate(src, parent, false);
            go.name = goName;
            go.transform.localPosition = Vector3.zero;
            // keep the model root's own rotation: it carries the Blender -> Unity axis fix (resetting it to
            // identity stood the guns on end, barrel up)
            go.transform.localRotation = src.transform.localRotation;
            go.transform.localScale = src.transform.localScale;
            muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(go.transform, false);
            // the manifest gives the muzzle in the gun's frame (barrel along +Z); undo the root's own rotation/scale
            var t = go.transform;
            Vector3 m = new Vector3(0f, info.bore, info.muzzle + 0.02f);
            Vector3 sc = t.localScale;
            muzzle.localPosition = Vector3.Scale(Quaternion.Inverse(t.localRotation) * m, new Vector3(1f / sc.x, 1f / sc.y, 1f / sc.z));
            muzzle.localRotation = Quaternion.Inverse(t.localRotation);
            return go.transform;
        }

        static Vector3 V(float[] a) => a == null || a.Length < 3 ? Vector3.zero : new Vector3(a[0], a[1], a[2]);

        /// <summary>The machine gun turret under `parent`: the stand stays, the swivel turns (yaw) and the gun
        /// tilts (pitch) around the model's own pivots.</summary>
        public static Transform Turret(Transform parent, out Transform yaw, out Transform pitch, out Transform muzzle)
        {
            if (manifest == null) throw new Exception("WeaponAssets.Prepare() was not called");
            var info = manifest.turret;
            var src = Load(info.fbx);
            var go = Object.Instantiate(src, parent, false);
            go.name = "TurretModel";
            var t = go.transform;
            t.localPosition = Vector3.zero;
            t.localRotation = src.transform.localRotation;
            t.localScale = src.transform.localScale;
            Debug.Log($"[WeaponAssets] turret root rotation {src.transform.localEulerAngles}");
            Transform Find(string n) => t.Find(n) ?? throw new Exception($"turret part {n} missing");
            var swivel = Find("Swivel");
            var gun = Find("Gun");
            yaw = new GameObject("YawPivot").transform;
            yaw.SetParent(t, false);
            yaw.localPosition = swivel.localPosition;
            swivel.SetParent(yaw, true);
            pitch = new GameObject("PitchPivot").transform;
            pitch.SetParent(yaw, false);
            pitch.position = gun.position;
            gun.SetParent(pitch, true);
            muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(pitch, false);
            muzzle.position = t.TransformPoint(V(info.muzzle) + new Vector3(0f, 0f, 0.04f));
            return t;
        }

        // ------------------------------------------------------------------ materials

        static Texture2D Tex(string path, TextureImporterType type, bool srgb)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return null;
            if (ti.textureType != type || ti.sRGBTexture != srgb || ti.maxTextureSize != 2048 || ti.alphaIsTransparency)
            {
                ti.textureType = type;
                ti.sRGBTexture = srgb;
                ti.maxTextureSize = 2048;
                ti.mipmapEnabled = true;
                ti.alphaIsTransparency = false;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Color C(float[] a) => a == null || a.Length < 3 ? Color.white : new Color(a[0], a[1], a[2], a.Length > 3 ? a[3] : 1f);

        static Material MakeMaterial(MatInfo info)
        {
            string path = $"{MatDir}/{info.name}.mat";
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? throw new Exception("URP Lit missing");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = info.name };
                AssetDatabase.CreateAsset(m, path);
            }
            else if (m.shader != shader) m.shader = shader;
            m.enableInstancing = true;

            var albedo = Tex(info.albedo, TextureImporterType.Default, true);
            var normal = Tex(info.normal, TextureImporterType.NormalMap, false);
            var ms = Tex(info.metallicMap, TextureImporterType.Default, false);
            m.SetColor("_BaseColor", C(info.color));
            m.SetTexture("_BaseMap", albedo);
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
            if (ms != null)
            {
                m.SetTexture("_MetallicGlossMap", ms);
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                m.SetFloat("_SmoothnessTextureChannel", 0f);
                m.SetFloat("_Smoothness", 0.85f);
                m.SetFloat("_Metallic", 1f);
            }
            else
            {
                m.SetTexture("_MetallicGlossMap", null);
                m.DisableKeyword("_METALLICSPECGLOSSMAP");
                m.SetFloat("_Smoothness", Mathf.Min(info.smoothness, 0.75f));
                m.SetFloat("_Metallic", Mathf.Min(info.metallic, 0.9f));
            }
            m.DisableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", Color.black);
            m.SetFloat("_AlphaClip", 0f);
            m.DisableKeyword("_ALPHATEST_ON");
            m.SetFloat("_Cull", (float)CullMode.Back);
            m.renderQueue = -1;
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
