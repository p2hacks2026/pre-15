using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>現在の本番シーンから専用の検証シーンを生成する。共有アセットは書き換えない。</summary>
public static class SoloPlayTestBuilder
{
    public const string SourceScenePath = "Assets/_Project/Scenes/EscapeStage.unity";
    public const string ScenePath = "Assets/_Sandbox/SoloPlayTest/SoloPlayTest.unity";
    private const string MenuPath = "Tools/Solo Play Test/Create or Update Scene";

    [MenuItem(MenuPath)]
    public static void CreateOrUpdateScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScenePath) == null)
        {
            Debug.LogError("[ソロ検証] 本番シーンが見つかりません: " + SourceScenePath);
            return;
        }
        bool exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null;
        if (exists && !EditorUtility.DisplayDialog("ソロ検証シーンの更新",
            "SoloPlayTest.unity を現在の本番シーンで作り直します。検証シーンに行った個別の編集は失われます。本番シーン・共有Prefabは変更しません。",
            "更新する", "キャンセル")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        Scene source = EditorSceneManager.OpenScene(SourceScenePath, OpenSceneMode.Single);
        if (!TryFindNetwork(source, out RunnerNetworkSync sourceNetwork) ||
            sourceNetwork.GetComponent<RunnerVoiceSync>() == null ||
            sourceNetwork.GetComponent<RunnerGameSync>() == null)
        {
            Debug.LogError("[ソロ検証] 本番シーンの通信・音声・ゲーム管理を確認してください。");
            return;
        }
        // Save As Copy を使い、元のシーン・Prefabを変更しない。
        if (!EditorSceneManager.SaveScene(source, ScenePath, true))
        {
            Debug.LogError("[ソロ検証] シーンを複製できませんでした。");
            return;
        }

        Scene solo = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        if (!TryFindNetwork(solo, out RunnerNetworkSync network))
        {
            Debug.LogError("[ソロ検証] 複製先の通信管理が見つかりません。");
            return;
        }
        var serialized = new SerializedObject(network);
        SerializedProperty mode = serialized.FindProperty("_soloMode");
        if (mode == null)
        {
            Debug.LogError("[ソロ検証] ソロモード設定が見つかりません。");
            return;
        }
        mode.boolValue = true;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(network);
        EditorSceneManager.MarkSceneDirty(solo);
        if (!EditorSceneManager.SaveScene(solo))
        {
            Debug.LogError("[ソロ検証] 複製先を保存できませんでした。");
            return;
        }
        Debug.Log("[ソロ検証] 生成完了: " + ScenePath);
        SoloPlayTestWindow.Open();
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateCreateOrUpdateScene() => !EditorApplication.isPlayingOrWillChangePlaymode;

    private static bool TryFindNetwork(Scene scene, out RunnerNetworkSync network)
    {
        var found = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RunnerNetworkSync>(true)).ToArray();
        network = found.Length == 1 ? found[0] : null;
        return network != null;
    }
}
