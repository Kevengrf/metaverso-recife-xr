using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Helper central de Shaders e Propriedades PBR compatíveis com Universal Render Pipeline (URP)
    /// e fallback transparente para Built-in Standard, garantindo compatibilidade entre Apple M1 e Meta Quest 3S.
    /// </summary>
    public static class RecifeShaderHelper
    {
        public static Shader GetLitShader()
        {
            return Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                ?? Shader.Find("Standard");
        }

        public static Shader GetUnlitShader()
        {
            return Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Unlit/Color")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Standard");
        }

        public static Shader GetTransparentShader()
        {
            return Shader.Find("Sprites/Default")
                ?? Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Unlit/Transparent")
                ?? Shader.Find("Standard");
        }

        public static Material CreateLitMaterial(Color color, float smoothness = 0.20f, float metallic = 0.0f)
        {
            Material m = new Material(GetLitShader());
            ApplyPbrProperties(m, color, null, smoothness, metallic);
            return m;
        }

        public static void ApplyPbrProperties(Material m, Color color, Texture2D mainTex, float smoothness, float metallic = 0f, Texture2D normalMap = null, float bumpScale = 1.0f)
        {
            if (m == null) return;
            m.color = color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (mainTex != null)
            {
                m.mainTexture = mainTex;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", mainTex);
            }
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);

            if (normalMap != null && m.HasProperty("_BumpMap"))
            {
                m.SetTexture("_BumpMap", normalMap);
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", bumpScale);
                m.EnableKeyword("_NORMALMAP");
            }
        }

        public static void SetTransparentMode(Material m, Color color)
        {
            if (m == null) return;
            m.color = color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);

            // Suporte simultâneo URP Lit/Unlit e Standard Built-in
            if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f); // Transparent
                m.SetFloat("_Blend", 0f);   // Alpha
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            else if (m.HasProperty("_Mode"))
            {
                m.SetFloat("_Mode", 3f);
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.DisableKeyword("_ALPHATEST_ON");
                m.EnableKeyword("_ALPHABLEND_ON");
                m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            }
            m.renderQueue = 3000;
        }

        public static void SetAlphaCutoutMode(Material m, float cutoff = 0.45f, bool doubleSided = true)
        {
            if (m == null) return;
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 1f);
            if (m.HasProperty("_Mode")) m.SetFloat("_Mode", 1f);
            if (m.HasProperty("_Cutoff")) m.SetFloat("_Cutoff", cutoff);
            if (doubleSided && m.HasProperty("_Cull")) m.SetInt("_Cull", 0);
            m.SetOverrideTag("RenderType", "TransparentCutout");
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue = 2450;
        }
    }
}
