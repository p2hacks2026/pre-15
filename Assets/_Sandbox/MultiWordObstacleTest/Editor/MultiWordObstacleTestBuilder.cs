using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>本番をコピーして2語・3語の固定ギミックを置く一時検証ツール。</summary>
public static class MultiWordObstacleTestBuilder
{
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string TestScene = "Assets/_Sandbox/MultiWordObstacleTest/MultiWordObstacleTest.unity";
    private const string SourcePrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab";
    private const string TestPrefab = "Assets/_Project/Prefabs/Stage/MultiWordObstacle.prefab";
    private const string MenuPath = "Tools/Multi Word Obstacle/Create Test Environment";

    [MenuItem(MenuPath)]
    public static void CreateTestEnvironment()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) != null ||
            AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefab) != null)
        {
            Debug.LogWarning("[複数語検証] 既存の検証シーン・Prefabを上書きしません。既存アセットを使用してください。");
            return;
        }
        GameObject template = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefab);
        if (template == null || template.GetComponent<Gimmick>() == null ||
            template.GetComponent<DoorGimmickEffect>() == null || template.GetComponentInChildren<TMP_Text>(true) == null ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScene) == null)
        {
            Debug.LogError("[複数語検証] コピー元のシーンまたは扉Prefabを確認してください");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Scene source = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
        var sourceNetwork = FindSingle<RunnerNetworkSync>(source);
        if (sourceNetwork == null || sourceNetwork.GetComponent<RunnerVoiceSync>() == null ||
            sourceNetwork.GetComponent<RunnerGameSync>() == null)
        {
            Debug.LogError("[複数語検証] コピー元の同期管理を確認してください");
            return;
        }
        if (!EditorSceneManager.SaveScene(source, TestScene, true))
        {
            Debug.LogError("[複数語検証] シーンの複製に失敗しました");
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
        var network = FindSingle<RunnerNetworkSync>(scene);
        var voice = network != null ? network.GetComponent<RunnerVoiceSync>() : null;
        if (network == null || voice == null) return;
        var net = new SerializedObject(network);
        var sync = new SerializedObject(voice);
        var train = net.FindProperty("_train").objectReferenceValue as RunnerTrain;
        var leader = net.FindProperty("_leaderSwitch").objectReferenceValue as LeaderSwitch;
        var stage = sync.FindProperty("_stage").objectReferenceValue as StageGenerator;
        var input = sync.FindProperty("_voiceInput").objectReferenceValue as VoiceAbilityInput;
        if (train == null || leader == null || stage == null || input == null || stage.TotalLength < 32f ||
            !leader.TryGetColorEntry(0, out Color red, out _) || !leader.TryGetColorEntry(1, out Color blue, out _))
        {
            Debug.LogError("[複数語検証] 列・色・ステージ・音声の参照を確認してください");
            return;
        }

        // コピー元のPrefabには触れず、新しいPrefabを保存する。
        GameObject draft = Object.Instantiate(template);
        draft.name = "MultiWordObstacle";
        var gimmick = draft.GetComponent<Gimmick>();
        gimmick.SetConditionRoot(CreateSequence(red, blue, false));
        var door = new SerializedObject(draft.GetComponent<DoorGimmickEffect>());
        var label = door.FindProperty("_label").objectReferenceValue as TMP_Text;
        if (label == null) label = draft.GetComponentInChildren<TMP_Text>(true);
        door.FindProperty("_label").objectReferenceValue = null;
        door.ApplyModifiedPropertiesWithoutUndo();
        var view = new SerializedObject(draft.AddComponent<GimmickSequenceView>());
        view.FindProperty("_label").objectReferenceValue = label;
        view.ApplyModifiedPropertiesWithoutUndo();
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(draft, TestPrefab);
        Object.DestroyImmediate(draft);
        if (prefab == null)
        {
            Debug.LogError("[複数語検証] Prefabの生成に失敗しました");
            return;
        }

        // コピー先だけで旧固定ギミックと抽選を止め、今回の2個に置き換える。
        SerializedProperty list = sync.FindProperty("_gimmicks");
        for (int i = 0; i < list.arraySize; i++)
        {
            var old = list.GetArrayElementAtIndex(i).objectReferenceValue as Gimmick;
            if (old != null) old.gameObject.SetActive(false);
        }
        sync.FindProperty("_spawner").objectReferenceValue = null;
        list.arraySize = 2;
        for (int i = 0; i < 2; i++)
        {
            var obj = (GameObject)PrefabUtility.InstantiatePrefab(prefab, stage.StageRoot);
            obj.name = i == 0 ? "MultiWordObstacle_2Words" : "MultiWordObstacle_3Words";
            var instance = obj.GetComponent<Gimmick>();
            if (i == 1) instance.SetConditionRoot(CreateSequence(red, blue, true));
            float position = i == 0 ? 12f : 26f;
            instance.Setup(train, leader, input, i, position);
            Vector3 local = obj.transform.localPosition;
            local.x = position;
            obj.transform.localPosition = local;
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
            EditorUtility.SetDirty(instance);
            list.GetArrayElementAtIndex(i).objectReferenceValue = instance;
        }
        sync.ApplyModifiedPropertiesWithoutUndo();
        net.FindProperty("_soloMode").boolValue = true;
        net.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(voice);
        PrefabUtility.RecordPrefabInstancePropertyModifications(network);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
        {
            Debug.LogError("[複数語検証] 検証シーンを保存できませんでした");
            return;
        }
        Debug.Log("[複数語検証] 生成完了: " + TestScene);
        SoloPlayTestWindow.Open();
    }

    private const string ThreeWordPrefab = "Assets/_Project/Prefabs/Stage/MultiWordObstacle_3Words.prefab";
    private const string PlacementPath = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string ProductionMenu = "Tools/Multi Word Obstacle/Apply to Production";

    [MenuItem(ProductionMenu)]
    public static void ApplyToProduction()
    {
        if (!CanCreate()) return;
        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(PlacementPath);
        var two = AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefab)?.GetComponent<Gimmick>();
        if (settings == null || two == null ||
            !(two.ConditionRoot is GimmickSequenceCondition sequence) ||
            sequence.Children.Count != 2 ||
            !(sequence.Children[0] is GimmickSpeechCondition first) ||
            !(sequence.Children[1] is GimmickSpeechCondition second) ||
            !GimmickConditionEvaluator.TryFlatten(sequence, out _, out _) ||
            !settings.Validate(out _))
        {
            Debug.LogError("[複数語] 2語Prefabまたは本番配置設定が未生成・不正です。先に検証環境を生成してください");
            return;
        }

        var three = AssetDatabase.LoadAssetAtPath<GameObject>(ThreeWordPrefab)?.GetComponent<Gimmick>();
        if (three != null && (!(three.ConditionRoot is GimmickSequenceCondition existing) ||
            existing.Children.Count != 3 || !GimmickConditionEvaluator.TryFlatten(existing, out _, out _)))
        {
            Debug.LogError("[複数語] 既存の3語Prefabが不正です。上書きしません");
            return;
        }
        if (three == null && AssetDatabase.LoadMainAssetAtPath(ThreeWordPrefab) != null)
        {
            Debug.LogError("[複数語] 3語Prefabの保存先が使用されています");
            return;
        }

        // 同名の別候補を上書きしない。Prefabが同じ候補も重複追加しない。
        foreach (var entry in settings.Entries)
        {
            if ((entry.Name == "Door_MultiWord" && entry.Prefab != two) ||
                (entry.Name == "Door_MultiWord3" && (three == null || entry.Prefab != three)))
            {
                Debug.LogError("[複数語] 本番配置設定に同名の別候補があります");
                return;
            }
            if ((entry.Prefab == two || (three != null && entry.Prefab == three)) &&
                (entry.UsePlayerColor || entry.Words.Count != 0))
            {
                Debug.LogError("[複数語] 登録済み候補の言葉・色の抽選設定を確認してください。上書きしません");
                return;
            }
        }

        if (!EditorUtility.DisplayDialog("複数語ギミックの本番反映",
            "3語Prefabを必要に応じて生成し、本番の配置候補に2語・3語を追加します。既存の候補やシーンは上書きしません。",
            "反映する", "キャンセル")) return;

        if (three == null)
        {
            // 検証済みの2語Prefabを複製して、色を維持した3語条件に差し替える。
            if (!AssetDatabase.CopyAsset(TestPrefab, ThreeWordPrefab))
            {
                Debug.LogError("[複数語] 3語Prefabの複製に失敗しました");
                return;
            }
            var root = PrefabUtility.LoadPrefabContents(ThreeWordPrefab);
            try
            {
                var component = root.GetComponent<Gimmick>();
                component.SetConditionRoot(CreateSequence(second.RequiredColor, first.RequiredColor, true));
                EditorUtility.SetDirty(component);
                PrefabUtility.SaveAsPrefabAsset(root, ThreeWordPrefab, out bool saved);
                if (!saved)
                {
                    Debug.LogError("[複数語] 3語Prefabの保存に失敗しました");
                    return;
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            three = AssetDatabase.LoadAssetAtPath<GameObject>(ThreeWordPrefab)?.GetComponent<Gimmick>();
            if (three == null || !(three.ConditionRoot is GimmickSequenceCondition created) ||
                created.Children.Count != 3 || !GimmickConditionEvaluator.TryFlatten(created, out _, out _))
            {
                Debug.LogError("[複数語] 生成した3語Prefabの設定を確認してください");
                return;
            }
        }

        var serialized = new SerializedObject(settings);
        var entries = serialized.FindProperty("_entries");
        int added = 0;
        if (AppendProductionEntry(entries, two, "Door_MultiWord")) added++;
        if (AppendProductionEntry(entries, three, "Door_MultiWord3")) added++;
        if (added > 0)
        {
            Undo.RecordObject(settings, "複数語ギミックを本番配置に追加");
            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }
        if (!settings.Validate(out string error))
        {
            Debug.LogError("[複数語] 本番配置設定が不正です: " + error);
            return;
        }
        Selection.activeObject = settings;
        Debug.Log("[複数語] 本番反映完了: 追加 " + added + " 件。2語・3語の候補を確認してください", settings);
    }

    [MenuItem(ProductionMenu, true)]
    private static bool CanApplyToProduction() => CanCreate();

    private static bool AppendProductionEntry(SerializedProperty entries, Gimmick prefab, string name)
    {
        for (int i = 0; i < entries.arraySize; i++)
            if (entries.GetArrayElementAtIndex(i).FindPropertyRelative("_prefab").objectReferenceValue == prefab)
                return false;

        int index = entries.arraySize;
        entries.InsertArrayElementAtIndex(index);
        var entry = entries.GetArrayElementAtIndex(index);
        entry.FindPropertyRelative("_name").stringValue = name;
        entry.FindPropertyRelative("_prefab").objectReferenceValue = prefab;
        entry.FindPropertyRelative("_weight").floatValue = 1f;
        entry.FindPropertyRelative("_maxCount").intValue = 1;
        entry.FindPropertyRelative("_words").arraySize = 0;
        entry.FindPropertyRelative("_usePlayerColor").boolValue = false;
        entry.FindPropertyRelative("_wordNodeId").intValue = -1;
        entry.FindPropertyRelative("_colorNodeId").intValue = -1;
        return true;
    }

    [MenuItem(MenuPath, true)]
    private static bool CanCreate() => !EditorApplication.isPlayingOrWillChangePlaymode;

    private static T FindSingle<T>(Scene scene) where T : Component
    {
        var components = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
        return components.Length == 1 ? components[0] : null;
    }

    private static GimmickSequenceCondition CreateSequence(Color red, Color blue, bool threeWords)
    {
        var sequence = new GimmickSequenceCondition();
        sequence.SetChildren(threeWords
            ? new GimmickConditionNode[] { Speech("おれに", blue), Speech("すべて", red), Speech("まかせろ", blue) }
            : new GimmickConditionNode[] { Speech("おれに", blue), Speech("まかせろ", red) });
        return sequence;
    }

    private static GimmickSpeechCondition Speech(string word, Color color)
    {
        var speech = new GimmickSpeechCondition();
        speech.ConfigureSpeech(word, GimmickSpeechCondition.SpeakerMode.Color, color, "",
            VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Leader);
        return speech;
    }
}
