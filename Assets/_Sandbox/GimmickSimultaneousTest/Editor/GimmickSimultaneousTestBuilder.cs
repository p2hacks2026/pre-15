using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>同時発話の検証用シーン・設定を生成し、確認後に本番の配置候補へ追加する。</summary>
public static class GimmickSimultaneousTestBuilder
{
    private const string Folder = "Assets/_Sandbox/GimmickSimultaneousTest";
    private const string SourcePrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door_Parallel.prefab";
    private const string TestPrefab = Folder + "/Gimmick_Door_Simultaneous.prefab";
    private const string TestSettings = Folder + "/GimmickSimultaneousSettings.asset";
    private const string TestScene = Folder + "/GimmickSimultaneousTest.unity";
    private const string ProductionPrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door_Simultaneous.prefab";
    private const string ProductionSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";

    [MenuItem("Tools/Gimmick Simultaneous Test/Create Test")]
    public static void CreateTest()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefab) != null ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) != null ||
            AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(TestSettings) != null)
        {
            Debug.LogWarning("[同時発話検証] 既存の検証アセットは上書きしません。");
            return;
        }
        if (!AssetDatabase.IsValidFolder(Folder) ||
            AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefab) == null ||
            AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(ProductionSettings) == null)
        {
            Debug.LogError("[同時発話検証] コピー元または検証フォルダが見つかりません。");
            return;
        }
        if (!AssetDatabase.CopyAsset(SourcePrefab, TestPrefab))
        {
            Debug.LogError("[同時発話検証] プレハブのコピーに失敗しました。");
            return;
        }
        var root = PrefabUtility.LoadPrefabContents(TestPrefab);
        try
        {
            root.name = "Gimmick_Door_Simultaneous";
            var condition = new GimmickSimultaneousCondition();
            condition.ConfigureSpeech("開け", GimmickSpeechCondition.SpeakerMode.Any, Color.white, "",
                VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
            condition.ConfigurePeople(PeopleRequirement.Specified, 2);
            condition.ConfigureProgress(1, false, 0f);
            condition.ConfigureSimultaneous(1f);
            var gimmick = root.GetComponent<Gimmick>();
            var serialized = new SerializedObject(gimmick);
            serialized.FindProperty("_conditionRoot").managedReferenceValue = condition;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, TestPrefab);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }

        if (!AssetDatabase.CopyAsset(ProductionSettings, TestSettings))
        {
            Debug.LogError("[同時発話検証] 配置設定のコピーに失敗しました。");
            return;
        }
        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(TestSettings);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefab).GetComponent<Gimmick>();
        var so = new SerializedObject(settings);
        var entries = so.FindProperty("_entries");
        entries.arraySize = 0;
        AddEntry(entries, prefab);
        so.FindProperty("_minCount").intValue = 1;
        so.FindProperty("_maxCount").intValue = 1;
        so.FindProperty("_waitForRecognizer").boolValue = false;
        so.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();

        Scene source = EditorSceneManager.OpenScene(SoloPlayTestBuilder.SourceScenePath, OpenSceneMode.Single);
        if (!EditorSceneManager.SaveScene(source, TestScene, true))
        {
            Debug.LogError("[同時発話検証] シーンの複製に失敗しました。");
            return;
        }
        Scene scene = EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
        var network = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<RunnerNetworkSync>(true)).SingleOrDefault();
        var spawner = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<GimmickSpawner>(true)).SingleOrDefault();
        if (network == null || spawner == null)
        {
            Debug.LogError("[同時発話検証] 通信管理またはスポナーが見つかりません。");
            return;
        }
        var networkObject = new SerializedObject(network);
        networkObject.FindProperty("_soloMode").boolValue = true;
        networkObject.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(network);
        var spawnerObject = new SerializedObject(spawner);
        spawnerObject.FindProperty("_settings").objectReferenceValue = settings;
        spawnerObject.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(spawner);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
        {
            Debug.LogError("[同時発話検証] 検証シーンの保存に失敗しました。");
            return;
        }
        SoloPlayTestWindow.Open();
        Debug.Log("[同時発話検証] 生成完了: " + TestScene);
    }

    [MenuItem("Tools/Gimmick Simultaneous Test/Apply To Production")]
    public static void ApplyToProduction()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var test = AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefab);
        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(ProductionSettings);
        if (test == null || settings == null ||
            !(test.GetComponent<Gimmick>().ConditionRoot is GimmickSimultaneousCondition condition) ||
            !condition.Validate(out _))
        {
            Debug.LogError("[同時発話検証] 検証Prefabまたは配置設定が不正です。");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<GameObject>(ProductionPrefab) != null ||
            settings.Entries.Any(x => x.Name == "Door_Simultaneous"))
        {
            Debug.LogWarning("[同時発話検証] 本番候補は登録済みです。上書きしません。");
            return;
        }
        if (!EditorUtility.DisplayDialog("同時発話条件の本番反映",
            "検証済みPrefabを本番へコピーし、ランダム配置の候補に追加します。", "反映", "キャンセル")) return;
        if (!AssetDatabase.CopyAsset(TestPrefab, ProductionPrefab))
        {
            Debug.LogError("[同時発話検証] 本番Prefabのコピーに失敗しました。");
            return;
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProductionPrefab).GetComponent<Gimmick>();
        var so = new SerializedObject(settings);
        AddEntry(so.FindProperty("_entries"), prefab);
        so.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
        Debug.Log("[同時発話検証] 本番反映完了");
    }

    private static void AddEntry(SerializedProperty entries, Gimmick prefab)
    {
        int index = entries.arraySize;
        entries.InsertArrayElementAtIndex(index);
        var entry = entries.GetArrayElementAtIndex(index);
        entry.FindPropertyRelative("_name").stringValue = "Door_Simultaneous";
        entry.FindPropertyRelative("_prefab").objectReferenceValue = prefab;
        entry.FindPropertyRelative("_weight").floatValue = 1f;
        entry.FindPropertyRelative("_maxCount").intValue = 1;
        entry.FindPropertyRelative("_words").arraySize = 0;
        entry.FindPropertyRelative("_usePlayerColor").boolValue = false;
        entry.FindPropertyRelative("_wordNodeId").intValue = -1;
        entry.FindPropertyRelative("_colorNodeId").intValue = -1;
    }
}
