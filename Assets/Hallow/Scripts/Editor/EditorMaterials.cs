using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hallow.EditorTools
{
    /// <summary>Creates (or updates) the blockout and FX materials in Assets/Hallow/Materials.</summary>
    public static class EditorMaterials
    {
        public const string Folder = "Assets/Hallow/Materials";

        static Material Load(string name, string shaderName)
        {
            Directory.CreateDirectory(Folder);
            string path = $"{Folder}/{name}.mat";
            var shader = Shader.Find(shaderName);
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

        public static Material Lit(string name, Color color, float smoothness = 0.25f, float metallic = 0f, Color? emission = null)
        {
            var m = Load(name, "Universal Render Pipeline/Lit");
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                m.DisableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", Color.black);
            }
            // plain colour unless LitTex adds maps afterwards
            m.SetTexture("_BaseMap", null);
            m.SetTexture("_BumpMap", null);
            m.DisableKeyword("_NORMALMAP");
            m.SetTexture("_DetailAlbedoMap", null);
            m.DisableKeyword("_DETAIL_MULX2");
            m.SetFloat("_AlphaClip", 0f);
            m.DisableKeyword("_ALPHATEST_ON");
            m.SetFloat("_Cull", 2f);
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Lit material with albedo (+ optional normal) map. Blockout boxes carry UVs in metres,
        /// so <paramref name="tileMeters"/> is the size one texture repeat covers in the world.</summary>
        public static Material LitTex(string name, Texture2D albedo, Texture2D normal, float tileMeters, Color tint,
            float smoothness = 0.2f, float metallic = 0f, float normalScale = 1f, Color? emission = null)
        {
            var m = Lit(name, tint, smoothness, metallic, emission);
            var tiling = Vector2.one / Mathf.Max(0.01f, tileMeters);
            m.SetTexture("_BaseMap", albedo);
            m.SetTextureScale("_BaseMap", tiling);
            if (normal != null)
            {
                m.SetTexture("_BumpMap", normal);
                m.SetFloat("_BumpScale", normalScale);
                m.EnableKeyword("_NORMALMAP");
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Large-scale colour variation on top of a tiling material (breaks visible repeats).</summary>
        public static void AddMacroVariation(Material m, Texture2D macro, float tileMeters)
        {
            m.SetTexture("_DetailAlbedoMap", macro);
            m.SetTextureScale("_DetailAlbedoMap", Vector2.one / tileMeters);
            m.SetFloat("_DetailAlbedoMapScale", 1f);
            m.EnableKeyword("_DETAIL_MULX2");
            EditorUtility.SetDirty(m);
        }

        /// <summary>Alpha-tested, two-sided lit material (grass tufts, foliage cards).</summary>
        public static Material LitCutout(string name, Texture2D albedo, Color tint, float cutoff = 0.5f)
        {
            var m = Lit(name, tint, 0.05f);
            m.SetTexture("_BaseMap", albedo);
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", cutoff);
            m.EnableKeyword("_ALPHATEST_ON");
            m.SetFloat("_Cull", 0f);
            m.renderQueue = (int)RenderQueue.AlphaTest;
            m.SetOverrideTag("RenderType", "TransparentCutout");
            EditorUtility.SetDirty(m);
            return m;
        }

        public static Material LitTransparent(string name, Color color, float smoothness = 0.8f)
        {
            var m = Lit(name, color, smoothness);
            MakeTransparent(m);
            return m;
        }

        public static Material Unlit(string name, Color color, bool transparent = false)
        {
            var m = Load(name, "Universal Render Pipeline/Unlit");
            m.SetColor("_BaseColor", color);
            if (transparent) MakeTransparent(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        public static Material Particle(string name, Color color, Texture2D texture = null, bool additive = false)
        {
            var m = Load(name, "Universal Render Pipeline/Particles/Unlit");
            m.SetColor("_BaseColor", color);
            m.SetTexture("_BaseMap", texture);
            MakeTransparent(m);
            if (additive)
            {
                m.SetFloat("_Blend", 2f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.One);
                if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Alpha-blended lit quad lying on the ground (blood, stains).</summary>
        public static Material Decal(string name, Texture2D texture, Color tint, float smoothness = 0.6f)
        {
            var m = Lit(name, tint, smoothness);
            m.SetTexture("_BaseMap", texture);
            MakeTransparent(m);
            if (m.HasProperty("_BlendModePreserveSpecular")) m.SetFloat("_BlendModePreserveSpecular", 0f);
            m.DisableKeyword("_ALPHAMODULATE_ON");
            m.SetFloat("_EnvironmentReflections", 0f);
            m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            m.renderQueue = (int)RenderQueue.Transparent - 50;
            EditorUtility.SetDirty(m);
            return m;
        }

        static void MakeTransparent(Material m)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent;
            m.SetShaderPassEnabled("ShadowCaster", false);
            m.SetShaderPassEnabled("DepthOnly", false);
        }
    }
}
