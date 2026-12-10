using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>最新の本番環境からOR条件専用のソロ検証環境を作る一時ツール。</summary>
public static class GimmickOrConditionTestBuilder
{
    private const string Folder = "Assets/_Sandbox/GimmickOrConditionTest";
    private const string ScenePath = Folder + "/GimmickOrConditionTest.unity";
    private const string SettingsPath = Folder + "/PlacementSettings.asset";
    private const string SourcePrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab";
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string MenuPath = "Tools/Gimmick OR Test/Create or Update Scene";

    [MenuItem(MenuPath)]
    public static void CreateOrUpdateScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null &&
            !EditorUtility.DisplayDialog("OR条件の検証環境", "この検証専用のシーン・設定・Prefabを更新します。本番は変更しません。", "更新", "キャンセル")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/_Sandbox", "GimmickOrConditionTest");
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefab);
        if (source == null) { Debug.LogError("[OR検証] 元の扉Prefabが見つかりません"); return; }
        var roots = new GimmickConditionNode[]
        {
            Or(Speech("ひらけ", 3), Speech("あけろ", 2)),
            Group(new GimmickConditionGroup(), Or(Speech("こわれろ"), Speech("ひらけ")), Speech("あけろ", 2)),
            Group(new GimmickSequenceCondition(), Or(Speech("ひらけ"), Speech("あけろ")), Speech("こわれろ")),
            Or(Speech("ひらけ", 1, 2), Speech("あけろ", 3))
        };
        string[] names = { "Door_Or", "Door_AndOr", "Door_SequenceOr", "Door_PeopleOr" };
        var prefabs = new Gimmick[roots.Length];
        for (int i = 0; i < roots.Length; i++)
        {
            string path = Folder + "/" + names[i] + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null &&
                !AssetDatabase.CopyAsset(SourcePrefab, path))
            { Debug.LogError("[OR検証] Prefab複製失敗: " + path); return; }
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var gimmick = root.GetComponent<Gimmick>();
                if (gimmick == null) { Debug.LogError("[OR検証] Gimmickが見つかりません"); return; }
                gimmick.SetConditionRoot(roots[i]);
                EditorUtility.SetDirty(gimmick);
                var label = root.GetComponentInChildren<TMPro.TMP_Text>(true);
                var sourceLabel = source.GetComponentInChildren<TMPro.TMP_Text>(true);
                if (label != null && sourceLabel != null) label.fontSize = sourceLabel.fontSize * 0.8f;
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            prefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<Gimmick>();
        }

        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath);
        if (settings == null)
        {
            settings = ScriptableObject.CreateInstance<GimmickPlacementSettings>();
            AssetDatabase.CreateAsset(settings, SettingsPath);
        }
        var config = new SerializedObject(settings);
        var entries = config.FindProperty("_entries");
        entries.arraySize = prefabs.Length;
        for (int i = 0; i < prefabs.Length; i++)
        {
            var entry = entries.GetArrayElementAtIndex(i);
            entry.FindPropertyRelative("_name").stringValue = names[i];
            entry.FindPropertyRelative("_prefab").objectReferenceValue = prefabs[i];
            entry.FindPropertyRelative("_weight").floatValue = 1f;
            entry.FindPropertyRelative("_maxCount").intValue = 1;
            entry.FindPropertyRelative("_words").arraySize = 0;
            entry.FindPropertyRelative("_usePlayerColor").boolValue = false;
            entry.FindPropertyRelative("_wordNodeId").intValue = -1;
            entry.FindPropertyRelative("_colorNodeId").intValue = -1;
        }
        config.FindProperty("_minCount").intValue = prefabs.Length;
        config.FindProperty("_maxCount").intValue = prefabs.Length;
        config.FindProperty("_sectionStart").floatValue = 35f;
        config.FindProperty("_sectionEnd").floatValue = 95f;
        config.FindProperty("_minSpacing").floatValue = 8f;
        config.FindProperty("_waitForRecognizer").boolValue = false;
        config.FindProperty("_fixedSeed").intValue = 139;
        config.ApplyModifiedPropertiesWithoutUndo();
        if (!settings.Validate(out string error)) { Debug.LogError("[OR検証] " + error); return; }
        AssetDatabase.SaveAssets();

        var scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
        if (!EditorSceneManager.SaveScene(scene, ScenePath, true)) return;
        scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var network = scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<RunnerNetworkSync>(true)).SingleOrDefault();
        var spawner = scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<GimmickSpawner>(true)).SingleOrDefault();
        if (network == null || spawner == null) { Debug.LogError("[OR検証] 通信管理またはスポナーが見つかりません"); return; }
        var networkConfig = new SerializedObject(network);
        networkConfig.FindProperty("_soloMode").boolValue = true;
        networkConfig.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(network);
        var spawnerConfig = new SerializedObject(spawner);
        spawnerConfig.FindProperty("_settings").objectReferenceValue = settings;
        spawnerConfig.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(spawner);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        SoloPlayTestWindow.Open();
        Debug.Log("[OR検証] 生成完了: " + ScenePath);
    }

    [MenuItem(MenuPath, true)]
    private static bool CanCreate() => !EditorApplication.isPlayingOrWillChangePlaymode;

    private static GimmickSpeechCondition Speech(string word, int count = 1, int people = 1)
    {
        var condition = new GimmickSpeechCondition();
        condition.ConfigureSpeech(word, GimmickSpeechCondition.SpeakerMode.Any, Color.white, "",
            VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
        condition.ConfigureProgress(count, false, 0f);
        condition.ConfigurePeople(PeopleRequirement.Specified, people);
        return condition;
    }

    private static GimmickOrCondition Or(params GimmickConditionNode[] children)
    {
        var group = new GimmickOrCondition();
        group.SetChildren(children);
        return group;
    }

    private static GimmickConditionGroup Group(GimmickConditionGroup group, params GimmickConditionNode[] children)
    {
        group.SetChildren(children);
        return group;
    }
}
