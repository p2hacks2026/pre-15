using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace ShaderTest
{
    /// <summary>
    /// B案（寒色強め）の検証シーンをソロ検証シーンから作る一時ツール（#215）。
    /// 素材をトゥーンで統一し、Global Volume と FXAA を検証シーンだけに設定する。
    /// </summary>
    internal static class PresetBSceneMenu
    {
        private const string MenuPath = "Assets/ShaderTest/B案の検証シーンを作成";
        private const string SourceScenePath = "Assets/_Sandbox/SoloPlayTest/SoloPlayTest.unity";
        private const string OutputFolderName = "PresetB";
        private const string SceneName = "SoloPlayTest_B";
        private const string VolumeName = "GlobalVolume_215B";

        private const string ReapplyMenuPath = "Assets/ShaderTest/B案の値を既存シーンに再適用";
        private const string PresetFolder = "Assets/_Sandbox/ShaderTest/" + OutputFolderName;

        // 既存の PresetB を作り直さず、Profile と検証用マテリアルの値だけを上書きする。
        [MenuItem(ReapplyMenuPath)]
        private static void ReapplyPresetB()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("B案の値は再生を停止してから再適用してください。");
                return;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>($"{PresetFolder}/{SceneName}.unity") == null)
            {
                Debug.LogWarning($"先に「B案の検証シーンを作成」を実行してください。{PresetFolder}");
                return;
            }

            VolumeProfilePresetMenu.CreateOrUpdatePresetB($"{PresetFolder}/VP_215_B.asset");
            ToonSelectiveApplyMenu.RestylePresetMaterials($"{PresetFolder}/Materials", ToonPalette.PresetB);
            AssetDatabase.SaveAssets();
        }

        [MenuItem(MenuPath)]
        private static void CreatePresetBScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("B案の検証シーンは再生を停止してから作成してください。");
                return;
            }

            string scenePath = ToonSelectiveApplyMenu.BuildPreview(SourceScenePath, OutputFolderName, SceneName,
                Array.Empty<Material>(), ToonPalette.PresetB);
            if (scenePath == null)
                return;

            // 生成フォルダは重複時に別名になるため、シーンと同じフォルダに Profile を置く。
            string folder = System.IO.Path.GetDirectoryName(scenePath).Replace('\\', '/');
            VolumeProfile profile = VolumeProfilePresetMenu.CreateOrUpdatePresetB($"{folder}/VP_215_B.asset");
            Scene scene = default;
            try
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                SetupPostProcess(scene, profile);
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException("ポストプロセス設定後のシーンを保存できませんでした。");
                Debug.Log($"B案の検証シーンを作成しました。{scenePath}", AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath));
            }
            catch (Exception exception)
            {
                Debug.LogError($"B案のポストプロセス設定が完了しませんでした。{scenePath}\n{exception}");
            }
            finally
            {
                if (scene.IsValid() && scene.isLoaded)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        // Global Volume を1つ追加し、カメラのポストプロセスと FXAA を有効にする。Overlay の UI には影響しない。
        private static void SetupPostProcess(Scene scene, VolumeProfile profile)
        {
            var volumeObject = new GameObject(VolumeName);
            SceneManager.MoveGameObjectToScene(volumeObject, scene);
            Volume volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;

            Camera[] cameras = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Where(camera => camera.CompareTag("MainCamera"))
                .ToArray();
            if (cameras.Length == 0)
                throw new InvalidOperationException("MainCamera タグのカメラが見つかりません。");

            foreach (Camera camera in cameras)
            {
                UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = true;
                data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
                EditorUtility.SetDirty(data);
            }

            EditorSceneManager.MarkSceneDirty(scene);
        }
    }
}
