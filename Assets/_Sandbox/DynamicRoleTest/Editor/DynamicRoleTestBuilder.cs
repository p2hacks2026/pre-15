using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#140の検証用。共有Prefab・設定・本番シーンを変更しない。</summary>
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
