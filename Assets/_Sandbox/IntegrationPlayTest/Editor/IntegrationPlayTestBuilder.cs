#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>最新の本番シーンから統合検証専用のシーンとPrefabを生成する。</summary>
public static class IntegrationPlayTestBuilder
{
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string Root = "Assets/_Sandbox/IntegrationPlayTest";
    private const string PrefabRoot = Root + "/Prefabs/Gimmicks";
    private const string ScenePath = Root + "/IntegrationPlayTest.unity";
    private const string MenuPath = "Tools/Integration Play Test/Create or Update Scene";
    private const string SourcePrefab = "Assets/_Project/Prefabs/Stage/";

    [MenuItem(MenuPath)]
    public static void CreateOrUpdateScene()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null &&
            !EditorUtility.DisplayDialog("統合検証", "検証シーンと生成済みPrefabを更新します。本番は変更しません。", "更新", "中止")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        try
        {
            EnsureFolder(PrefabRoot);
            Scene source = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
            if (!EditorSceneManager.SaveScene(source, ScenePath, true))
                throw new InvalidOperationException("シーンの複製に失敗しました。");
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!ConfigureScene(scene)) throw new InvalidOperationException("検証シーンの設定に失敗しました。");
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("検証シーンを保存できません。");
            AssetDatabase.SaveAssets();
            Debug.Log("[統合検証] 生成完了: " + ScenePath);
        }
        catch (Exception exception)
        {
            Debug.LogError("[統合検証] 生成中断: " + exception);
            EditorUtility.DisplayDialog("統合検証", "生成に失敗しました。Consoleを確認してください。", "OK");
        }
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateCreateOrUpdateScene() => !EditorApplication.isPlayingOrWillChangePlaymode;

    private static T Find<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).Single();

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        string parent = path.Substring(0, slash);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
    }

    private static bool ConfigureScene(Scene scene)
    {
        var network = Find<RunnerNetworkSync>(scene);
        var voice = Find<RunnerVoiceSync>(scene);
        var input = Find<VoiceAbilityInput>(scene);
        var microphone = Find<MicrophoneSource>(scene);
        var stage = Find<StageGenerator>(scene);
        var train = Find<RunnerTrain>(scene);
        var leader = Find<LeaderSwitch>(scene);
        var chaser = Find<ChaserMonster>(scene);
        var exit = Find<ExitPoint>(scene);
        if (!leader.TryGetColorEntry(0, out Color first, out _) ||
            !leader.TryGetColorEntry(1, out Color second, out _)) return false;

        var list = new List<Gimmick>();
        foreach (var old in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Gimmick>(true)).ToArray())
            old.gameObject.SetActive(false);
        foreach (var spawner in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<GimmickSpawner>(true)))
            spawner.enabled = false;

        // 既存の条件構造を利用し、検証用の言葉と2人で成立可能な色・役割だけを調整する。
        Add("Basic", "Gimmick_Door", new[]{"ひらけ"}, true);
        Add("Color", "Gimmick_Door", new[]{"ひらけ"});
        Add("Shout", "Gimmick_Door_Shout", Array.Empty<string>());
        Add("WordLoud", "Gimmick_Door_WordLoud", new[]{"あげろ"});
        Add("Repeat", "Gimmick_Door_Repeat", new[]{"おせ"});
        Add("RepeatLoud", "Gimmick_Door_RepeatLoud", new[]{"おせ"});
        Add("People2", "Gimmick_Door_People2", new[]{"ひらけ"});
        Add("PeopleAll", "Gimmick_Door_PeopleAll", new[]{"ひらけ"});
        Add("People2Count3", "Gimmick_Door_People2Count3", new[]{"おせ"});
        Add("PeopleGroup", "Gimmick_Door_PeopleGroup", new[]{"かいじょ","ひらけ"});
        Add("Sequence2", "MultiWordObstacle", new[]{"かいじょ","ひらけ"});
        Add("Sequence3", "MultiWordObstacle_3Words", new[]{"とめろ","かいじょ","ひらけ"});
        Add("Or", "Gimmick_Door", new[]{"ひらけ","あけろ"});
        Add("DynamicRole", "Gimmick_Door_DynamicRole", new[]{"まかせろ","おせ","ひらけ"});
        Add("ProgressDecay", "Gimmick_Door_ProgressDecay", new[]{"おせ","ひらけ"});
        Add("Timing", "Gimmick_Door_Timing", new[]{"ひらけ"});
        Add("Parallel", "Gimmick_Door_Parallel", new[]{"まかせろ","おせ","ひらけ"});
        Add("Simultaneous", "Gimmick_Door_Simultaneous", new[]{"ひらけ"});

        var voiceObject = new SerializedObject(voice);
        voiceObject.FindProperty("_spawner").objectReferenceValue = null;
        var gimmicks = voiceObject.FindProperty("_gimmicks");
        gimmicks.arraySize = list.Count;
        for (int i = 0; i < list.Count; i++)
            gimmicks.GetArrayElementAtIndex(i).objectReferenceValue = list[i];
        voiceObject.ApplyModifiedPropertiesWithoutUndo();

        var stageObject = new SerializedObject(stage);
        var sequence = stageObject.FindProperty("_sequence");
        float length = stageObject.FindProperty("_panelLength").floatValue;
        if (sequence.arraySize == 0 || length <= 0f) return false;
        var panels = Enumerable.Range(0, sequence.arraySize)
            .Select(i => sequence.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
        if (panels.Any(panel => panel == null)) return false;
        float goalTrack = list[list.Count - 1].TrackPosition + 15f;
        float leaderStart = train.transform.position.x - stage.StageRoot.position.x;
        int requiredPanels = Mathf.CeilToInt((goalTrack + 30f) / length);
        sequence.arraySize = Mathf.Max(sequence.arraySize, requiredPanels);
        for (int i = 0; i < sequence.arraySize; i++)
            sequence.GetArrayElementAtIndex(i).objectReferenceValue = panels[i % panels.Length];
        stageObject.ApplyModifiedPropertiesWithoutUndo();

        var exitObject = new SerializedObject(exit);
        exitObject.FindProperty("_distance").floatValue = Mathf.Max(0f, goalTrack - leaderStart);
        exitObject.ApplyModifiedPropertiesWithoutUndo();
        if (exit.transform.IsChildOf(stage.StageRoot))
        {
            Vector3 position = exit.transform.position;
            position.x = stage.StageRoot.position.x + goalTrack;
            exit.transform.position = position;
        }

        var control = new GameObject("IntegrationPlayTestControl");
        SceneManager.MoveGameObjectToScene(control, scene);
        var sync = control.AddComponent<IntegrationPlayTestSync>();
        sync.Configure(network, voice, microphone);
        control.AddComponent<IntegrationPlayTestPanel>().Configure(sync, network, chaser);
        return true;

        void Add(string name, string sourceName, string[] words, bool basic = false)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefab + sourceName + ".prefab");
            if (source == null) throw new InvalidOperationException("Prefabがありません: " + sourceName);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source, scene);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.name = "Gimmick_Test_" + name;
            var gimmick = instance.GetComponent<Gimmick>();
            if (gimmick == null) throw new InvalidOperationException("Gimmickがありません: " + sourceName);
            if (basic || name == "Or")
            {
                GimmickSpeechCondition Speech(string word)
                {
                    var condition = new GimmickSpeechCondition();
                    condition.ConfigureSpeech(word, GimmickSpeechCondition.SpeakerMode.Any, first, "",
                        VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
                    return condition;
                }
                if (basic) gimmick.SetConditionRoot(Speech(words[0]));
                else
                {
                    var or = new GimmickOrCondition();
                    or.SetChildren(words.Select(word => Speech(word)));
                    gimmick.SetConditionRoot(or);
                }
            }
            else
            {
                int wordIndex = 0;
                int colorIndex = 0;
                foreach (var node in gimmick.GetConditionNodes())
                {
                    if (!(node is GimmickSpeechCondition speech)) continue;
                    if (!string.IsNullOrWhiteSpace(speech.Word))
                    {
                        if (wordIndex >= words.Length) throw new InvalidOperationException("発話条件数が変わっています: " + sourceName);
                        speech.SetWord(words[wordIndex++]);
                    }
                    if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color)
                        speech.SetRequiredColor(colorIndex++ % 2 == 0 ? first : second);
                    if (speech is GimmickRoleCondition role && role.MaxMembers > 1)
                        role.ConfigureRole(role.Role, 1);
                }
                if (wordIndex != words.Length) throw new InvalidOperationException("発話条件数が一致しません: " + sourceName);
            }
            if (!gimmick.ValidateConditions(new[]{first, second}, out string error))
                throw new InvalidOperationException(name + ": " + error);
            EditorUtility.SetDirty(gimmick);
            var saved = PrefabUtility.SaveAsPrefabAssetAndConnect(instance, PrefabRoot + "/" + instance.name + ".prefab",
                InteractionMode.AutomatedAction);
            if (saved == null) throw new InvalidOperationException("検証Prefabの保存に失敗: " + name);
            float track = Mathf.Max(15f, train.transform.position.x - stage.StageRoot.position.x + 10f) + list.Count * 12f;
            instance.transform.SetParent(stage.StageRoot, false);
            Vector3 localPosition = instance.transform.localPosition;
            localPosition.x = track;
            instance.transform.localPosition = localPosition;
            gimmick.Setup(train, leader, input, list.Count, track);
            PrefabUtility.RecordPrefabInstancePropertyModifications(gimmick);
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            list.Add(gimmick);
        }
    }
}
#endif
