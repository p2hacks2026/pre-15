using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 【一時Editorツール】#117 ギミックのランダム配置を本番シーンへ反映する。実行後に人が削除する。
/// 設定アセット Assets/_Project/Data/GimmickPlacementSettings.asset を作り、本番の EscapeStage.unity に
/// GimmickSpawner を追加する(ステージ長・出口は変えない)。既存のファイルは上書きせず、存在すれば中止する。
/// </summary>
public static class RandomPlacementTestCreator
{
    private const string SrcScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string DoorPrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab";
    private const string ProdSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";

    [MenuItem("Tools/RandomPlacementTest/本番シーンへ反映")]
    private static void ApplyToProduction()
    {
        if (!EditorUtility.DisplayDialog("RandomPlacementTest(一時ツール)",
                "設定アセット " + ProdSettings + " を作り、本番の EscapeStage.unity にGimmickSpawnerを追加します。", "実行", "キャンセル")) return;
        if (AssetDatabase.LoadMainAssetAtPath(ProdSettings) != null)
        {
            Debug.LogError("[RandomPlacementTest] すでに存在するため中止しました(上書きしません): " + ProdSettings);
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (!AssetDatabase.IsValidFolder("Assets/_Project/Data")) AssetDatabase.CreateFolder("Assets/_Project", "Data");
        Scene scene = EditorSceneManager.OpenScene(SrcScene, OpenSceneMode.Single);
        if (!CanAddSpawner()) return;
        CreateSettings();
        AddSpawner();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[RandomPlacementTest] 本番へ反映しました: " + SrcScene);
    }

    /// <summary>追加前に必要な参照とスポナーの有無を確認し、不足があれば何も作らず中止する。</summary>
    private static bool CanAddSpawner()
    {
        if (Object.FindFirstObjectByType<RunnerVoiceSync>(FindObjectsInactive.Include) == null ||
            Object.FindFirstObjectByType<StageGenerator>(FindObjectsInactive.Include) == null ||
            Object.FindFirstObjectByType<RunnerTrain>(FindObjectsInactive.Include) == null ||
            Object.FindFirstObjectByType<LeaderSwitch>(FindObjectsInactive.Include) == null ||
            Object.FindFirstObjectByType<VoiceAbilityInput>(FindObjectsInactive.Include) == null)
        {
            Debug.LogError("[RandomPlacementTest] RunnerVoiceSync・StageGenerator・RunnerTrain・LeaderSwitch・VoiceAbilityInput のいずれかが見つかりません");
            return false;
        }
        if (Object.FindFirstObjectByType<GimmickSpawner>(FindObjectsInactive.Include) != null)
        {
            Debug.LogError("[RandomPlacementTest] すでに GimmickSpawner があるため中止しました");
            return false;
        }
        return true;
    }

    /// <summary>設定アセットを作る。候補は扉(色あり)のみ。</summary>
    private static void CreateSettings()
    {
        var settings = ScriptableObject.CreateInstance<GimmickPlacementSettings>();
        AssetDatabase.CreateAsset(settings, ProdSettings);
        var door = AssetDatabase.LoadAssetAtPath<GameObject>(DoorPrefab).GetComponent<Gimmick>();
        var so = new SerializedObject(settings);
        SerializedProperty entries = so.FindProperty("_entries");
        entries.arraySize = 1;
        SerializedProperty entry = entries.GetArrayElementAtIndex(0);
        entry.FindPropertyRelative("_name").stringValue = "Door_Color";
        entry.FindPropertyRelative("_prefab").objectReferenceValue = door;
        entry.FindPropertyRelative("_weight").floatValue = 3f;
        entry.FindPropertyRelative("_maxCount").intValue = 0;
        entry.FindPropertyRelative("_words").arraySize = 0;
        entry.FindPropertyRelative("_usePlayerColor").boolValue = true;
        so.FindProperty("_minCount").intValue = 2;
        so.FindProperty("_maxCount").intValue = 3;
        so.FindProperty("_sectionStart").floatValue = 35f;
        so.FindProperty("_sectionEnd").floatValue = 0f;
        so.FindProperty("_minSpacing").floatValue = 8f;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
    }

    /// <summary>GimmickSpawner を作り、シーンの参照を張って RunnerVoiceSync に渡す。</summary>
    private static void AddSpawner()
    {
        var sync = Object.FindFirstObjectByType<RunnerVoiceSync>(FindObjectsInactive.Include);
        var go = new GameObject("GimmickSpawner");
        var spawner = go.AddComponent<GimmickSpawner>();
        var so = new SerializedObject(spawner);
        so.FindProperty("_settings").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(ProdSettings);
        so.FindProperty("_stage").objectReferenceValue = Object.FindFirstObjectByType<StageGenerator>(FindObjectsInactive.Include);
        so.FindProperty("_train").objectReferenceValue = Object.FindFirstObjectByType<RunnerTrain>(FindObjectsInactive.Include);
        so.FindProperty("_leaderSwitch").objectReferenceValue = Object.FindFirstObjectByType<LeaderSwitch>(FindObjectsInactive.Include);
        so.FindProperty("_voiceInput").objectReferenceValue = Object.FindFirstObjectByType<VoiceAbilityInput>(FindObjectsInactive.Include);
        so.FindProperty("_voiceSync").objectReferenceValue = sync;
        so.ApplyModifiedPropertiesWithoutUndo();

        var syncSo = new SerializedObject(sync);
        syncSo.FindProperty("_spawner").objectReferenceValue = spawner;
        syncSo.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(sync);
    }
}
