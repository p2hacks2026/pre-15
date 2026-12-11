using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ShaderTest
{
    public sealed class ToonLitShaderGUI : ShaderGUI
    {
        private const string OutlineLightMode = "SRPDefaultUnlit";

        public override void ValidateMaterial(Material material)
        {
            bool isOutlineEnabled = material.GetFloat("_OutlineWidth") > 0f &&
                                    material.GetFloat("_OutlineStrength") > 0f;
            // 輪郭が見えないマテリアルでは追加描画を省く。
            if (material.GetShaderPassEnabled(OutlineLightMode) != isOutlineEnabled)
            {
                material.SetShaderPassEnabled(OutlineLightMode, isOutlineEnabled);
            }

            bool hasNormalMap = material.GetTexture("_BumpMap") != null &&
                                !Mathf.Approximately(material.GetFloat("_BumpScale"), 0f);
            CoreUtils.SetKeyword(material, "_NORMALMAP", hasNormalMap);

            Color emissionColor = material.GetColor("_EmissionColor");
            CoreUtils.SetKeyword(material, "_EMISSION", emissionColor.maxColorComponent > 0f);
        }
    }
}
