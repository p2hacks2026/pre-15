using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>ソロ検証シーンのコピーに並行条件だけを配置する。一時ツール。</summary>
public static class GimmickParallelTestBuilder
{
    private const string Folder = "Assets/_Sandbox/GimmickParallelTest";
    private const string ScenePath = Folder + "/GimmickParallelTest.unity";
    private const string PrefabPath = Folder + "/Gimmick_Door_Parallel.prefab";
    private const string SettingsPath = Folder + "/GimmickParallelSettings.asset";
    private const string SourcePrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door_Repeat.prefab";
    private const string Menu = "Tools/Gimmick Parallel Test/Create Scene";

    [MenuItem(Menu)]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(ScenePath);
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SoloPlayTestBuilder.ScenePath) == null)
        {
            Debug.LogError("[並行検証] 先に Tools/Solo Play Test/Create or Update Scene を実行してください。");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Scene solo = EditorSceneManager.OpenScene(SoloPlayTestBuilder.ScenePath);
        var spawners = solo.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<GimmickSpawner>(true)).ToArray();
        if (spawners.Length != 1)
        {
            Debug.LogError("[並行検証] ソロシーンの GimmickSpawner が1個ではありません。");
            return;
        }
        var original = new SerializedObject(spawners[0]).FindProperty("_settings").objectReferenceValue as GimmickPlacementSettings;
        if (original == null)
        {
            Debug.LogError("[並行検証] 配置設定が未設定です。");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null &&
            !AssetDatabase.CopyAsset(SourcePrefab, PrefabPath))
        {
            Debug.LogError("[並行検証] 検証用Prefabを複製できませんでした。");
            return;
        }
        var contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var gimmick = contents.GetComponent<Gimmick>();
            if (gimmick == null)
            {
                Debug.LogError("[並行検証] Gimmick が見つかりません。");
                return;
            }
            var recruit = new GimmickRoleCondition();
            recruit.ConfigureRole("押さえ役", 1);
            recruit.ConfigureSpeech("任せろ", GimmickSpeechCondition.SpeakerMode.Any, Color.white, "",
                VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
            var maintain = new GimmickDecayCondition();
            maintain.ConfigureSpeech("押さえろ", GimmickSpeechCondition.SpeakerMode.Role, Color.white, "押さえ役",
                VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
            maintain.ConfigureTargetProgress(100);
            maintain.ConfigureDecay(50, 25f, 2f, true);
            var open = new GimmickSpeechCondition();
            open.ConfigureSpeech("開け", GimmickSpeechCondition.SpeakerMode.ExceptRole, Color.white, "押さえ役",
                VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
            open.ConfigureProgress(3, false, 0f);
            var parallel = new GimmickParallelCondition();
            parallel.ConfigureHold(3f);
            parallel.SetChildren(new GimmickConditionNode[] { maintain, open });
            var sequence = new GimmickSequenceCondition();
            sequence.SetChildren(new GimmickConditionNode[] { recruit, parallel });
            gimmick.SetConditionRoot(sequence);
            EditorUtility.SetDirty(gimmick);
            PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(contents); }

        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath);
        if (settings == null)
        {
            settings = Object.Instantiate(original);
            AssetDatabase.CreateAsset(settings, SettingsPath);
        }
        var serialized = new SerializedObject(settings);
        var entries = serialized.FindProperty("_entries");
        entries.arraySize = 1;
        var entry = entries.GetArrayElementAtIndex(0);
        entry.FindPropertyRelative("_name").stringValue = "Parallel";
        entry.FindPropertyRelative("_prefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath).GetComponent<Gimmick>();
        entry.FindPropertyRelative("_weight").floatValue = 1f;
        entry.FindPropertyRelative("_maxCount").intValue = 1;
        entry.FindPropertyRelative("_words").arraySize = 0;
        entry.FindPropertyRelative("_usePlayerColor").boolValue = false;
        entry.FindPropertyRelative("_wordNodeId").intValue = -1;
        entry.FindPropertyRelative("_colorNodeId").intValue = -1;
        serialized.FindProperty("_minCount").intValue = 1;
        serialized.FindProperty("_maxCount").intValue = 1;
        serialized.FindProperty("_waitForRecognizer").boolValue = false;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        if (!settings.Validate(out string error))
        {
            Debug.LogError("[並行検証] " + error);
            return;
        }
        AssetDatabase.SaveAssets();
        if (!EditorSceneManager.SaveScene(solo, ScenePath, true)) return;
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var spawner = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<GimmickSpawner>(true)).Single();
        var target = new SerializedObject(spawner);
        target.FindProperty("_settings").objectReferenceValue = settings;
        target.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(spawner);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        SoloPlayTestWindow.Open();
        Debug.Log("[並行検証] 生成完了: " + ScenePath);
    }
}
