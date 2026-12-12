using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ShaderTest
{
    /// <summary>
    /// B案を本番の共通マテリアルへ反映する一時ツール（#215）。
    /// マテリアルをその場で ToonLit に切り替えるので GUID は変わらず、参照する Prefab はすべてそのまま追従する。
    /// Prefab・シーンは変更しない（キャラの差し替えとシーン設定は人が Unity で行う）。
    /// </summary>
    internal static class PresetBProductionMenu
    {
        private const string MenuPath = "Assets/ShaderTest/B案を本番に反映";
        private const string ToonShaderPath = "Assets/_Project/Art/Shaders/ToonLit.shader";
        private const string MaterialsFolder = "Assets/_Project/Art/Materials/";
        private const string LaserFolder = "Assets/_Project/Art/VFX/SciFiLaser/";
        private const string RunnerPrefabPath = "Assets/_Project/Prefabs/Player/Runner_Mvp.prefab";
        private const string RunnerMaterialPath = MaterialsFolder + "M_Runner_Toon.mat";
        private const string ProfilePath = "Assets/_Project/Data/VP_EscapeStage.asset";

        // その場で切り替える本番マテリアルと、かけるスタイル。
        private static readonly (string Path, ToonSelectiveApplyMenu.ToonStyle Style)[] Targets =
        {
            (MaterialsFolder + "M_Enemy_VesperMud_01.mat", ToonSelectiveApplyMenu.ToonStyle.Chaser),
            (MaterialsFolder + "M_Enemy_GroundedMud_01.mat", ToonSelectiveApplyMenu.ToonStyle.ChaserMud),
            (MaterialsFolder + "M_Enemy_WetMud_01.mat", ToonSelectiveApplyMenu.ToonStyle.ChaserMud),
            (MaterialsFolder + "tripo_mat_11ab337d.mat", ToonSelectiveApplyMenu.ToonStyle.Environment),
            (MaterialsFolder + "tripo_mat_3c7206a6.001.mat", ToonSelectiveApplyMenu.ToonStyle.Environment),
            (LaserFolder + "LaserHousing.mat", ToonSelectiveApplyMenu.ToonStyle.Device),
            (LaserFolder + "LaserTrim.mat", ToonSelectiveApplyMenu.ToonStyle.Device),
        };

        [MenuItem(MenuPath)]
        private static void ApplyToProduction()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("B案の本番反映は再生を停止してから行ってください。");
                return;
            }

            Shader toon = AssetDatabase.LoadAssetAtPath<Shader>(ToonShaderPath);
            if (toon == null)
            {
                Debug.LogError($"先に ToonLit.shader を {ToonShaderPath} へ Unity 上で移動してください。");
                return;
            }

            string list = string.Join("\n", Targets.Select(target => target.Path)
                .Append(RunnerMaterialPath + "（新規）").Append(ProfilePath + "（新規）"));
            if (!EditorUtility.DisplayDialog("B案を本番に反映",
                    $"次の本番マテリアルを ToonLit（B案）に切り替え、不足分を作成します。元に戻すときは Git で戻してください。\n\n{list}",
                    "反映する", "キャンセル"))
                return;

            int converted = Targets.Count(target => ConvertInPlace(toon, target.Path, target.Style));
            Material runner = CreateRunnerMaterial(toon, RunnerMaterialPath);
            VolumeProfilePresetMenu.CreateOrUpdatePresetB(ProfilePath);
            AssetDatabase.SaveAssets();

            Debug.Log($"B案を本番に反映しました。切り替え {converted}/{Targets.Length} 件、" +
                $"キャラ用 {(runner != null ? RunnerMaterialPath : "作成失敗")}、Profile {ProfilePath}。" +
                "続けて Runner_Mvp.prefab と EscapeStage.unity を手順どおり設定してください。");
        }

        // 本番マテリアルのシェーダーを ToonLit に切り替え、B案の値をかける。2回目以降は値だけを上書きする。
        private static bool ConvertInPlace(Shader toon, string path, ToonSelectiveApplyMenu.ToonStyle style)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Debug.LogWarning($"本番マテリアルが見つかりません。{path}");
                return false;
            }

            bool isToon = material.shader == toon;
            if (!isToon)
            {
                string reason = ToonMaterialCopyMenu.GetSkipReason(material);
                if (reason != null)
                {
                    Debug.LogWarning($"{path} は切り替えませんでした。{reason}", material);
                    return false;
                }

                // 同じ名前の値（_BaseMap・_BaseColor・_BumpMap など）はシェーダーを替えても残る。
                material.shader = toon;
                material.shaderKeywords = Array.Empty<string>();
                material.renderQueue = -1;
            }

            ToonSelectiveApplyMenu.ApplyStyle(material, style, ToonPalette.PresetB, !isToon);
            return true;
        }

        // キャラの担当色マテリアルはモデルに埋め込まれているため、値を引き継いだ ToonLit を新規に作る。
        private static Material CreateRunnerMaterial(Shader toon, string path)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                ToonSelectiveApplyMenu.ApplyStyle(existing, ToonSelectiveApplyMenu.ToonStyle.Runner, ToonPalette.PresetB, false);
                return existing;
            }

            Material source = FindRunnerColorMaterial();
            if (source == null)
            {
                Debug.LogError($"キャラの担当色マテリアルが見つかりません。{RunnerPrefabPath} の RunnerIdentity を確認してください。");
                return null;
            }

            bool isStandard = source.shader.name == "Standard";
            string textureProperty = isStandard ? "_MainTex" : "_BaseMap";
            var material = new Material(toon);
            material.SetTexture("_BaseMap", source.GetTexture(textureProperty));
            material.SetTextureScale("_BaseMap", source.GetTextureScale(textureProperty));
            material.SetTextureOffset("_BaseMap", source.GetTextureOffset(textureProperty));
            material.SetColor("_BaseColor", source.GetColor(isStandard ? "_Color" : "_BaseColor"));
            if (source.HasProperty("_BumpMap"))
            {
                material.SetTexture("_BumpMap", source.GetTexture("_BumpMap"));
                material.SetFloat("_BumpScale", source.GetFloat("_BumpScale"));
            }

            material.SetFloat("_Smoothness", source.GetFloat(isStandard ? "_Glossiness" : "_Smoothness"));
            if (source.HasProperty("_Metallic"))
                material.SetFloat("_Metallic", source.GetFloat("_Metallic"));

            AssetDatabase.CreateAsset(material, path);
            ToonSelectiveApplyMenu.ApplyStyle(material, ToonSelectiveApplyMenu.ToonStyle.Runner, ToonPalette.PresetB);
            return material;
        }

        // Runner_Mvp の RunnerIdentity が参照する担当色マテリアル（先頭）を読み取る。Prefab は変更しない。
        private static Material FindRunnerColorMaterial()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RunnerPrefabPath);
            RunnerIdentity identity = prefab != null ? prefab.GetComponent<RunnerIdentity>() : null;
            if (identity == null)
                return null;

            SerializedProperty colors = new SerializedObject(identity).FindProperty("_colorMaterials");
            var materials = new List<Material>();
            for (int index = 0; index < colors.arraySize; index++)
            {
                if (colors.GetArrayElementAtIndex(index).objectReferenceValue is Material material)
                    materials.Add(material);
            }

            return materials.FirstOrDefault();
        }
    }
}
