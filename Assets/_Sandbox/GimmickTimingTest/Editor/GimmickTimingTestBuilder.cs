using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>ソロ検証シーンのコピーにタイミング条件だけを配置する。一時ツール。</summary>
public static class GimmickTimingTestBuilder
{
    private const string Folder = "Assets/_Sandbox/GimmickTimingTest";
    private const string ScenePath = Folder + "/GimmickTimingTest.unity";
    private const string PrefabPath = Folder + "/Gimmick_Door_Timing.prefab";
    private const string SettingsPath = Folder + "/GimmickTimingSettings.asset";
    private const string SourcePrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door_Repeat.prefab";
    private const string Menu = "Tools/Gimmick Timing Test/Create Scene";

    [MenuItem(Menu)]
    public static void CreateScene()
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
            Debug.LogError("[タイミング検証] 先に Tools/Solo Play Test/Create or Update Scene を実行してください。");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Scene solo = EditorSceneManager.OpenScene(SoloPlayTestBuilder.ScenePath);
        var spawners = solo.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<GimmickSpawner>(true)).ToArray();
        if (spawners.Length != 1)
        {
            Debug.LogError("[タイミング検証] ソロシーンの GimmickSpawner が1個ではありません。");
            return;
        }
        var original = new SerializedObject(spawners[0]).FindProperty("_settings").objectReferenceValue as GimmickPlacementSettings;
        if (original == null)
        {
            Debug.LogError("[タイミング検証] 配置設定が未設定です。");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null &&
            !AssetDatabase.CopyAsset(SourcePrefab, PrefabPath))
        {
            Debug.LogError("[タイミング検証] 検証用Prefabを複製できませんでした。");
            return;
        }
        var contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var gimmick = contents.GetComponent<Gimmick>();
            if (gimmick == null)
            {
                Debug.LogError("[タイミング検証] Gimmick が見つかりません。");
                return;
            }
            var condition = new GimmickTimingCondition();
            condition.ConfigureSpeech("開け", GimmickSpeechCondition.SpeakerMode.Any, Color.white, "",
                VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
            condition.ConfigureProgress(3, false, 0f);
            condition.ConfigureTiming(4f, 1.5f, 2f);
            gimmick.SetConditionRoot(condition);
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
        entry.FindPropertyRelative("_name").stringValue = "Timing";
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
            Debug.LogError("[タイミング検証] " + error);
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
        Debug.Log("[タイミング検証] 生成完了: " + ScenePath);
    }

    private const string ProductionPrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door_Timing.prefab";
    private const string ProductionSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";

    [MenuItem("Tools/Gimmick Timing Test/Apply to Production")]
    public static void ApplyToProduction()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(ProductionSettings);
        var tested = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (settings == null || tested == null)
        {
            Debug.LogError("[タイミング] 本番配置設定または検証済みPrefabが見つかりません。");
            return;
        }
        var testedGimmick = tested.GetComponent<Gimmick>();
        if (testedGimmick == null || !(testedGimmick.ConditionRoot is GimmickTimingCondition) ||
            !GimmickConditionEvaluator.TryFlatten(testedGimmick.ConditionRoot, out _, out _))
        {
            Debug.LogError("[タイミング] 検証用Prefabの条件を確認してください。");
            return;
        }
        if (AssetDatabase.GetDependencies(PrefabPath, true).Any(path =>
            path != PrefabPath && path.StartsWith("Assets/_Sandbox/", System.StringComparison.Ordinal)))
        {
            Debug.LogError("[タイミング] 検証用PrefabにSandboxへの依存があります。");
            return;
        }
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(ProductionPrefab);
        if (settings.Entries.Any(entry => entry != null &&
            (entry.Name == "Door_Timing" || (existing != null && entry.Prefab != null &&
                entry.Prefab.gameObject == existing))))
        {
            Debug.Log("[タイミング] 登録済みです。既存設定は変更しません。");
            return;
        }
        if (existing != null)
        {
            Debug.LogWarning("[タイミング] 同名の本番Prefabが存在します。上書きせず中断します。");
            return;
        }
        if (!settings.Validate(out string originalError))
        {
            Debug.LogError("[タイミング] 既存の配置設定が不正です: " + originalError);
            return;
        }
        if (!EditorUtility.DisplayDialog("タイミング条件の本番反映",
            "検証済みPrefabを本番へ複製し、配置候補 Door_Timing を追加します。既存候補は変更しません。",
            "反映する", "キャンセル")) return;
        if (!AssetDatabase.CopyAsset(PrefabPath, ProductionPrefab))
        {
            Debug.LogError("[タイミング] 本番Prefabの作成に失敗しました。");
            return;
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProductionPrefab);
        var gimmick = prefab != null ? prefab.GetComponent<Gimmick>() : null;
        if (gimmick == null)
        {
            Debug.LogError("[タイミング] 本番Prefabを確認してください。配置設定は未変更です。");
            return;
        }
        Undo.RecordObject(settings, "タイミング条件を本番配置に追加");
        var serialized = new SerializedObject(settings);
        var entries = serialized.FindProperty("_entries");
        int index = entries.arraySize;
        entries.arraySize = index + 1;
        var entryProperty = entries.GetArrayElementAtIndex(index);
        entryProperty.FindPropertyRelative("_name").stringValue = "Door_Timing";
        entryProperty.FindPropertyRelative("_prefab").objectReferenceValue = gimmick;
        entryProperty.FindPropertyRelative("_weight").floatValue = 1f;
        entryProperty.FindPropertyRelative("_maxCount").intValue = 1;
        entryProperty.FindPropertyRelative("_words").arraySize = 0;
        entryProperty.FindPropertyRelative("_usePlayerColor").boolValue = false;
        entryProperty.FindPropertyRelative("_wordNodeId").intValue = -1;
        entryProperty.FindPropertyRelative("_colorNodeId").intValue = -1;
        serialized.ApplyModifiedProperties();
        if (!settings.Validate(out string error))
        {
            serialized.Update();
            entries = serialized.FindProperty("_entries");
            entries.arraySize = index;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Debug.LogError("[タイミング] 配置候補を元に戻しました: " + error +
                "。作成済みPrefabはUnityで確認してください。");
            return;
        }
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        Selection.activeObject = settings;
        Debug.Log("[タイミング] 本番反映完了: " + ProductionPrefab);
    }

}
