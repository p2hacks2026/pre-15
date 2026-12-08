using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// #53 の確認用シーン(EscapeTest.unity)を一括作成するエディタ拡張。
/// #64 の RunnerTest.unity を複製し、ゲームの流れ・脱出地点・結果画面を足す。
/// 作成後に Unity 上でこのファイルを含む Editor フォルダを削除し、PR には含めない。
/// </summary>
public static class EscapeTestCreator
{
    const string SourceScenePath = "Assets/_Sandbox/RunnerTest/RunnerTest.unity";
    const string Folder = "Assets/_Sandbox/EscapeTest";
    const string ScenePath = Folder + "/EscapeTest.unity";
    const string ResultScreenPath = "Assets/_Project/Prefabs/UI/ResultScreen.prefab";

    [MenuItem("Tools/Create Escape Test")]
    static void CreateAll()
    {
        if (AssetDatabase.LoadMainAssetAtPath(ScenePath) != null)
        {
            Debug.LogWarning($"[EscapeTestCreator] 既にあるため中止しました: {ScenePath}");
            return;
        }

        if (AssetDatabase.LoadMainAssetAtPath(SourceScenePath) == null
            || AssetDatabase.LoadAssetAtPath<GameObject>(ResultScreenPath) == null)
        {
            Debug.LogError("[EscapeTestCreator] RunnerTest.unity か ResultScreen.prefab が見つからないため中止しました。#64 の取り込みを確認してください。");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.Log("[EscapeTestCreator] キャンセルしました。");
            return;
        }

        if (!AssetDatabase.CopyAsset(SourceScenePath, ScenePath))
        {
            Debug.LogError($"[EscapeTestCreator] シーンの複製に失敗しました: {ScenePath}");
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        // ゲームの流れと脱出地点(出口までの距離は短め 30m)
        GameObject system = new GameObject("GameSystem");
        system.AddComponent<GameFlow>();
        ExitPoint exit = system.AddComponent<ExitPoint>();
        SerializedObject so = new SerializedObject(exit);
        so.FindProperty("_distance").floatValue = 30f;
        so.ApplyModifiedPropertiesWithoutUndo();

        // 結果画面
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ResultScreenPath);
        PrefabUtility.InstantiatePrefab(prefab, scene);

        if (EditorSceneManager.SaveScene(scene, ScenePath))
        {
            Debug.Log($"[EscapeTestCreator] 作成しました: {ScenePath}");
        }
        else
        {
            Debug.LogError($"[EscapeTestCreator] シーンの保存に失敗しました: {ScenePath}");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }
}
