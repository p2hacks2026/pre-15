using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ShaderTest
{
    internal static class ToonMaterialCopyMenu
    {
        private const string MenuPath = "Assets/ShaderTest/トゥーン検証用マテリアルを複製";
        private const string ShaderName = "P2Hacks/ShaderTest/ToonLit";
        private const string SandboxFolder = "Assets/_Sandbox/ShaderTest";
        private const string MaterialsFolder = SandboxFolder + "/Materials";

        [MenuItem(MenuPath, true)]
        private static bool CanCreateToonCopies()
        {
            return Selection.objects.OfType<Material>().Any(AssetDatabase.Contains);
        }

        [MenuItem(MenuPath)]
        private static void CreateToonCopies()
        {
            int copyCount = 0;
            foreach (Material source in Selection.objects.OfType<Material>())
            {
                if (AssetDatabase.Contains(source) && TryCreateToonCopy(source, out _))
                {
                    copyCount++;
                }
            }

            if (copyCount > 0)
            {
                Debug.Log($"トゥーン検証用マテリアル {copyCount} 件を {MaterialsFolder} に作成しました。");
            }
        }

        internal static bool TryCreateToonCopy(Material source, out Material copy, string materialsFolder = MaterialsFolder)
        {
            copy = null;
            if (source == null)
            {
                return false;
            }

            string skipReason = GetSkipReason(source);
            if (skipReason != null)
            {
                Debug.LogWarning($"{source.name} の複製を省略しました。{skipReason}", source);
                return false;
            }

            Shader shader = Shader.Find(ShaderName);
            if (shader == null || !shader.isSupported)
            {
                Debug.LogError($"検証用シェーダー「{ShaderName}」を使用できません。インポート結果を確認してください。", source);
                return false;
            }

            if (materialsFolder == MaterialsFolder && !AssetDatabase.IsValidFolder(MaterialsFolder))
            {
                AssetDatabase.CreateFolder(SandboxFolder, "Materials");
            }

            string folderPath = !string.IsNullOrEmpty(materialsFolder) && AssetDatabase.IsValidFolder(materialsFolder)
                ? AssetDatabase.GUIDToAssetPath(AssetDatabase.AssetPathToGUID(materialsFolder))
                : "";
            if (!folderPath.StartsWith(SandboxFolder + "/", System.StringComparison.Ordinal))
            {
                Debug.LogError($"保存先「{materialsFolder}」が見つからないか、検証フォルダの外にあります。", source);
                return false;
            }

            bool isStandard = source.shader.name == "Standard";
            string baseTextureProperty = isStandard ? "_MainTex" : "_BaseMap";
            string baseColorProperty = isStandard ? "_Color" : "_BaseColor";
            string smoothnessProperty = isStandard ? "_Glossiness" : "_Smoothness";

            // 描画状態やキーワードの引き継ぎを避け、対応する材質値だけを新規マテリアルに設定する。
            copy = new Material(shader);
            copy.SetTexture("_BaseMap", source.GetTexture(baseTextureProperty));
            copy.SetTextureScale("_BaseMap", source.GetTextureScale(baseTextureProperty));
            copy.SetTextureOffset("_BaseMap", source.GetTextureOffset(baseTextureProperty));
            copy.SetColor("_BaseColor", source.GetColor(baseColorProperty));
            copy.SetTexture("_BumpMap", source.GetTexture("_BumpMap"));
            copy.SetFloat("_BumpScale", source.GetFloat("_BumpScale"));
            copy.SetTexture("_EmissionMap", source.GetTexture("_EmissionMap"));
            copy.SetColor("_EmissionColor", source.GetColor("_EmissionColor"));
            copy.SetFloat("_Smoothness", source.GetFloat(smoothnessProperty));

            if (source.HasProperty("_Metallic"))
            {
                copy.SetFloat("_Metallic", source.GetFloat("_Metallic"));
            }

            if (source.HasProperty("_Cull"))
            {
                float cull = source.GetFloat("_Cull");
                if (cull == (float)CullMode.Off || cull == (float)CullMode.Front || cull == (float)CullMode.Back)
                {
                    copy.SetFloat("_Cull", cull);
                }
            }

            new ToonLitShaderGUI().ValidateMaterial(copy);
            string path = GetUniqueCopyPath(source.name, folderPath);
            copy.name = System.IO.Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(copy, path);
            if (AssetDatabase.Contains(copy))
            {
                return true;
            }

            Debug.LogError($"{source.name} の複製を {path} に保存できません。", source);
            Object.DestroyImmediate(copy);
            copy = null;
            return false;
        }

        internal static string GetSkipReason(Material source)
        {
            if (source == null)
            {
                return "元のマテリアルが設定されていません。";
            }

            string shaderName = source.shader != null ? source.shader.name : "";
            if (shaderName != "Universal Render Pipeline/Lit" &&
                shaderName != "Universal Render Pipeline/Simple Lit" && shaderName != "Standard")
            {
                return "対応シェーダーは URP Lit、URP Simple Lit、Standard です。";
            }

            if (source.renderQueue > (int)RenderQueue.GeometryLast ||
                source.GetTag("RenderType", false, "Opaque") != "Opaque" ||
                (source.HasProperty("_Surface") && source.GetFloat("_Surface") != 0f) ||
                (source.HasProperty("_Mode") && source.GetFloat("_Mode") != 0f) ||
                (source.HasProperty("_AlphaClip") && source.GetFloat("_AlphaClip") > 0.5f) ||
                source.IsKeywordEnabled("_ALPHATEST_ON") || source.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
            {
                return "透明またはアルファクリップの設定を使用しています。";
            }

            // 発光マップがあっても、発光色が黒なら描画に発光は加わらない。
            if (source.GetColor("_EmissionColor").maxColorComponent > 0f)
            {
                return "非黒の発光色が設定されています。";
            }

            return null;
        }

        private static string GetUniqueCopyPath(string sourceName, string materialsFolder)
        {
            string name = Regex.Replace(sourceName, "[^A-Za-z0-9_]+", "_").Trim('_');
            if (name.Length == 0)
            {
                name = "Material";
            }

            string path = $"{materialsFolder}/M_Toon_{name}.mat";
            for (int number = 2; AssetDatabase.GenerateUniqueAssetPath(path) != path; number++)
            {
                path = $"{materialsFolder}/M_Toon_{name}_{number:D2}.mat";
            }

            return path;
        }
    }
}
