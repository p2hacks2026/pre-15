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
