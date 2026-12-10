using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#140の検証環境生成と、確認済み条件の本番登録。</summary>
public static class DynamicRoleTestBuilder
{
    private const string Folder = "Assets/_Sandbox/DynamicRoleTest";
    private const string ScenePath = Folder + "/DynamicRoleTest.unity";
    private const string PrefabPath = Folder + "/Gimmick_Door_DynamicRole.prefab";
    private const string SettingsPath = Folder + "/GimmickPlacementSettings_DynamicRole.asset";

    [MenuItem("Tools/Dynamic Role Test/Create Scene")]
    public static void CreateScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SoloPlayTestWindow.Open();
            return;
        }
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/_Sandbox", "DynamicRoleTest");
        if (!CopyIfMissing("Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab", PrefabPath) ||
            !CopyIfMissing("Assets/_Project/Data/GimmickPlacementSettings.asset", SettingsPath))
        { Debug.LogError("[役割検証] 検証用アセットを複製できません"); return; }

        var prefabRoot = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var gimmick = prefabRoot.GetComponent<Gimmick>();
            if (gimmick == null) { Debug.LogError("[役割検証] 扉にGimmickがありません"); return; }
            gimmick.SetConditionRoot(CreateCondition());
            PrefabUtility.SaveAsPrefabAsset(prefabRoot, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(prefabRoot); }

        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath).GetComponent<Gimmick>();
        var data = new SerializedObject(settings);
        var entries = data.FindProperty("_entries");
        entries.arraySize = 1;
        var entry = entries.GetArrayElementAtIndex(0);
        entry.FindPropertyRelative("_name").stringValue = "DynamicRole";
        entry.FindPropertyRelative("_prefab").objectReferenceValue = prefab;
        entry.FindPropertyRelative("_weight").floatValue = 1f;
        entry.FindPropertyRelative("_maxCount").intValue = 1;
        entry.FindPropertyRelative("_words").arraySize = 0;
        entry.FindPropertyRelative("_usePlayerColor").boolValue = false;
        entry.FindPropertyRelative("_wordNodeId").intValue = -1;
        entry.FindPropertyRelative("_colorNodeId").intValue = -1;
        data.FindProperty("_minCount").intValue = 1;
        data.FindProperty("_maxCount").intValue = 1;
        data.FindProperty("_waitForRecognizer").boolValue = false;
        data.FindProperty("_fixedSeed").intValue = 140;
        data.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();

        Scene source = EditorSceneManager.OpenScene(SoloPlayTestBuilder.SourceScenePath, OpenSceneMode.Single);
        if (!EditorSceneManager.SaveScene(source, ScenePath, true))
        { Debug.LogError("[役割検証] シーンの複製に失敗しました"); return; }
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var network = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<RunnerNetworkSync>(true)).SingleOrDefault();
        var spawner = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<GimmickSpawner>(true)).SingleOrDefault();
        if (network == null || spawner == null)
        { Debug.LogError("[役割検証] 通信管理またはランダム配置がありません"); return; }
        var net = new SerializedObject(network);
        net.FindProperty("_soloMode").boolValue = true;
        net.ApplyModifiedPropertiesWithoutUndo();
        var spawn = new SerializedObject(spawner);
        spawn.FindProperty("_settings").objectReferenceValue = settings;
        spawn.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(network);
        PrefabUtility.RecordPrefabInstancePropertyModifications(spawner);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        SoloPlayTestWindow.Open();
        Debug.Log("[役割検証] 生成完了: 3～4人で確認してください");
    }

    [MenuItem("Tools/Dynamic Role Test/Apply to Production")]
    public static void ApplyToProduction()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        const string sourcePath = "Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab";
        const string targetPath = "Assets/_Project/Prefabs/Stage/Gimmick_Door_DynamicRole.prefab";
        const string settingsPath = "Assets/_Project/Data/GimmickPlacementSettings.asset";
        const string entryName = "Door_DynamicRole";
        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(settingsPath);
        if (settings == null)
        { Debug.LogError("[役割検証] 本番の配置設定が見つかりません"); return; }
        var data = new SerializedObject(settings);
        var entries = data.FindProperty("_entries");
        if (entries == null)
        { Debug.LogError("[役割検証] 本番の候補一覧が見つかりません"); return; }

        int index = -1;
        for (int i = 0; i < entries.arraySize; i++)
        {
            var existing = entries.GetArrayElementAtIndex(i);
            var existingPrefab = existing.FindPropertyRelative("_prefab").objectReferenceValue;
            bool sameName = existing.FindPropertyRelative("_name").stringValue == entryName;
            bool samePrefab = existingPrefab != null && AssetDatabase.GetAssetPath(existingPrefab) == targetPath;
            if (!sameName && !samePrefab) continue;
            if (!sameName || !samePrefab || index >= 0)
            { Debug.LogError("[役割検証] 同名または同一Prefabの候補が競合しています。設定を確認してください"); return; }
            index = i;
        }
        if (!EditorUtility.DisplayDialog("動的役割条件の本番反映",
            "本番用の扉Prefabを作成し、ランダム配置の候補に登録します。既存候補と全体設定は維持します。",
            "反映する", "キャンセル")) return;

        bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(targetPath) != null;
        if (!exists)
        {
            if (!AssetDatabase.CopyAsset(sourcePath, targetPath))
            { Debug.LogError("[役割検証] 本番用Prefabの複製に失敗しました"); return; }
            var root = PrefabUtility.LoadPrefabContents(targetPath);
            try
            {
                var gimmick = root.GetComponent<Gimmick>();
                if (gimmick == null)
                { Debug.LogError("[役割検証] 本番用PrefabにGimmickがありません"); return; }
                gimmick.SetConditionRoot(CreateCondition());
                EditorUtility.SetDirty(gimmick);
                PrefabUtility.SaveAsPrefabAsset(root, targetPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        var prefabRoot = AssetDatabase.LoadAssetAtPath<GameObject>(targetPath);
        var prefab = prefabRoot != null ? prefabRoot.GetComponent<Gimmick>() : null;
        if (prefab == null || !prefab.HasConditionTree ||
            !prefab.GetConditionNodes().Any(node => node is GimmickRoleCondition) ||
            !GimmickRoleCondition.ValidateRoles(prefab.ConditionRoot, 3, out _) ||
            !GimmickRoleCondition.ValidateRoles(prefab.ConditionRoot, 4, out _) ||
            GimmickRoleCondition.ValidateRoles(prefab.ConditionRoot, 2, out _))
        { Debug.LogError("[役割検証] 本番用Prefabの役割条件を確認してください"); return; }

        // 既存候補の設定を勝手に変更せず、再実行時は追加を省略する。
        if (index >= 0)
        { Debug.Log("[役割検証] 本番候補は登録済みです"); return; }
        index = entries.arraySize;
        entries.InsertArrayElementAtIndex(index);
        var entry = entries.GetArrayElementAtIndex(index);
        entry.FindPropertyRelative("_name").stringValue = entryName;
        entry.FindPropertyRelative("_prefab").objectReferenceValue = prefab;
        entry.FindPropertyRelative("_weight").floatValue = 1f;
        entry.FindPropertyRelative("_maxCount").intValue = 1;
        entry.FindPropertyRelative("_words").arraySize = 0;
        entry.FindPropertyRelative("_usePlayerColor").boolValue = false;
        entry.FindPropertyRelative("_wordNodeId").intValue = -1;
        entry.FindPropertyRelative("_colorNodeId").intValue = -1;
        data.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        Selection.activeObject = settings;
        Debug.Log("[役割検証] 本番反映完了: " + targetPath);
    }

    private static bool CopyIfMissing(string source, string target) =>
        AssetDatabase.LoadMainAssetAtPath(target) != null || AssetDatabase.CopyAsset(source, target);

    private static GimmickConditionNode CreateCondition()
    {
        var recruit = new GimmickRoleCondition();
        recruit.ConfigureRole("押さえる役", 2);
        recruit.ConfigureSpeech("任せろ", GimmickSpeechCondition.SpeakerMode.Any, Color.white, "", VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
        var hold = new GimmickSpeechCondition();
        hold.ConfigureSpeech("押せ", GimmickSpeechCondition.SpeakerMode.Role, Color.white, recruit.Role, VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
        var open = new GimmickSpeechCondition();
        open.ConfigureSpeech("開けろ", GimmickSpeechCondition.SpeakerMode.ExceptRole, Color.white, recruit.Role, VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
        var sequence = new GimmickSequenceCondition();
        sequence.SetChildren(new GimmickConditionNode[] { recruit, hold, open });
        return sequence;
    }
}
