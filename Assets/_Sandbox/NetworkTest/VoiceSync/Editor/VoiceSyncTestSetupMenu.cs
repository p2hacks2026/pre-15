using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>作業者のメニュー操作で、列同期のシーンを元に独立した発話同期の検証シーンを作る。</summary>
internal static class VoiceSyncTestSetupMenu
{
    private const string MenuPath = "Tools/Network/Setup Voice Sync Test";
    private const string SourcePath = "Assets/_Sandbox/NetworkTest/RunnerSync/RunnerSyncTest.unity";
    private const string ScenePath = "Assets/_Sandbox/NetworkTest/VoiceSync/VoiceSyncTest.unity";
    private const string VoiceSettingsPath = "Assets/_Project/Data/VoiceSettings.asset";
    private const string ObstaclePrefabPath = "Assets/_Project/Prefabs/Stage/WordObstacle.prefab";

    [MenuItem(MenuPath, true)]
    private static bool CanSetupVoiceSyncTest()
    {
        return !EditorApplication.isPlayingOrWillChangePlaymode &&
            PrefabStageUtility.GetCurrentPrefabStage() == null;
    }

    [MenuItem(MenuPath)]
    private static void SetupVoiceSyncTest()
    {
        if (!CanSetupVoiceSyncTest()) return;

        // 既存の検証シーンは再生成・上書きしない。
        SceneAsset existing = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
        if (existing != null)
        {
            if (SceneManager.GetActiveScene().path == ScenePath) return;
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return;
        }
        if (TargetExists())
        {
            Debug.LogError("[VoiceSync] 同名のシーンが存在しますが読み込めません。インポート状態を確認してください: " + ScenePath);
            return;
        }

        var source = AssetDatabase.LoadAssetAtPath<SceneAsset>(SourcePath);
        var settings = AssetDatabase.LoadAssetAtPath<VoiceSettings>(VoiceSettingsPath);
        var obstaclePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ObstaclePrefabPath);
        if (source == null || settings == null || obstaclePrefab == null ||
            obstaclePrefab.GetComponent<WordObstacle>() == null ||
            obstaclePrefab.GetComponent<WordObstacleView>() == null ||
            !AssetDatabase.IsValidFolder(Path.GetDirectoryName(ScenePath).Replace('\\', '/')))
        {
            Debug.LogError("[VoiceSync] 元の検証シーン・VoiceSettings・障害物Prefab・保存先フォルダを確認してください。");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        // 元シーンは保存せず、設定済みの状態を別名で保存する。
        // 途中で失敗した場合は変更を破棄して元シーンを開き直す。
        Scene scene = default;
        bool isSaved = false;
        try
        {
            scene = EditorSceneManager.OpenScene(SourcePath, OpenSceneMode.Single);

            RunnerTrain train = FindSingle<RunnerTrain>(scene);
            LeaderSwitch leaderSwitch = FindSingle<LeaderSwitch>(scene);
            StageGenerator stage = FindSingle<StageGenerator>(scene);
            RunnerNetworkSync network = FindSingle<RunnerNetworkSync>(scene);
            FindSingle<RunnerSyncTestView>(scene);

            if (!train.IsNetworkControlled || train.Members.Count != 0 ||
                stage.TotalLength < 30f ||
                network.GetComponent<RelaySessionController>() == null ||
                FindAll<RunnerVoiceSync>(scene).Length != 0 ||
                FindAll<VoiceSyncTestDriver>(scene).Length != 0 ||
                FindAll<WordObstacle>(scene).Length != 0 ||
                FindAll<VoiceAbilityInput>(scene).Length != 0 ||
                FindAll<MicrophoneSource>(scene).Length != 0)
            {
                throw new InvalidOperationException("RunnerSyncTestの構成が想定と異なります。元シーンを確認してください。");
            }

            var networkProperties = new SerializedObject(network);
            var leaderProperties = new SerializedObject(leaderSwitch);
            var stageProperties = new SerializedObject(stage);
            if (RequireProperty(networkProperties, "_train").objectReferenceValue != train ||
                RequireProperty(networkProperties, "_leaderSwitch").objectReferenceValue != leaderSwitch ||
                RequireProperty(leaderProperties, "_train").objectReferenceValue != train ||
                RequireProperty(leaderProperties, "_voiceInput").objectReferenceValue != null ||
                RequireProperty(stageProperties, "_train").objectReferenceValue != train)
            {
                throw new InvalidOperationException("列・先頭交代・ステージの参照が一致していません。");
            }

            var stageRoot = RequireProperty(stageProperties, "_stageRoot").objectReferenceValue as Transform;
            if (stageRoot == null) stageRoot = stage.transform;

            // 色は元シーンの表から取得し、障害物側と完全に一致させる。
            if (!leaderSwitch.TryGetColorEntry(0, out Color red, out _) ||
                !leaderSwitch.TryGetColorEntry(1, out Color blue, out _))
            {
                throw new InvalidOperationException("先頭交代の担当色が不足しています。");
            }

            var voiceRoot = new GameObject("VoiceInput");
            SceneManager.MoveGameObjectToScene(voiceRoot, scene);
            var microphone = voiceRoot.AddComponent<MicrophoneSource>();
            microphone.enabled = false; // ルーム開始時に認識専用モードが有効にする。
            var microphoneProperties = new SerializedObject(microphone);
            RequireProperty(microphoneProperties, "_deviceName").stringValue = "";
            RequireProperty(microphoneProperties, "_requestedSampleRate").intValue = 16000;
            microphoneProperties.ApplyModifiedPropertiesWithoutUndo();

            var voiceInput = voiceRoot.AddComponent<VoiceAbilityInput>();
            var voiceProperties = new SerializedObject(voiceInput);
            RequireProperty(voiceProperties, "_settings").objectReferenceValue = settings;
            RequireProperty(voiceProperties, "_abilityTable").objectReferenceValue = null;
            RequireProperty(voiceProperties, "_abilityActivator").objectReferenceValue = null;
            RequireProperty(voiceProperties, "_microphone").objectReferenceValue = microphone;
            RequireProperty(voiceProperties, "_isRecognitionOnly").boolValue = true;
            voiceProperties.ApplyModifiedPropertiesWithoutUndo();

            WordObstacle first = CreateObstacle(obstaclePrefab, stageRoot, train, leaderSwitch,
                "WordObstacle_01", 0, 15f, "ひらけ", blue);
            WordObstacle second = CreateObstacle(obstaclePrefab, stageRoot, train, leaderSwitch,
                "WordObstacle_02", 1, 30f, "こわれろ", red);

            var sync = network.gameObject.AddComponent<RunnerVoiceSync>();
            var syncProperties = new SerializedObject(sync);
            RequireProperty(syncProperties, "_voiceInput").objectReferenceValue = voiceInput;
            RequireProperty(syncProperties, "_stage").objectReferenceValue = stage;

            SerializedProperty obstacles = RequireProperty(syncProperties, "_obstacles");
            obstacles.arraySize = 2;
            obstacles.GetArrayElementAtIndex(0).objectReferenceValue = first;
            obstacles.GetArrayElementAtIndex(1).objectReferenceValue = second;

            SerializedProperty names = RequireProperty(syncProperties, "_playerNames");
            string[] playerNames = { "リンゴ", "ハワイ", "バナナ", "レモン" };
            names.arraySize = playerNames.Length;
            for (int i = 0; i < playerNames.Length; i++)
                names.GetArrayElementAtIndex(i).stringValue = playerNames[i];

            syncProperties.ApplyModifiedPropertiesWithoutUndo();
            network.gameObject.AddComponent<VoiceSyncTestDriver>();

            // 実行中に別名で作成されたシーンも上書きしない。
            if (TargetExists()) throw new IOException("保存先に同名シーンがあります。");

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new IOException("検証シーンを保存できませんでした。");
            isSaved = true;

            Selection.activeGameObject = network.gameObject;
            Debug.Log("[VoiceSync] 検証シーンを生成しました。Playして確認してください: " + ScenePath, sync);
        }
        catch (Exception exception)
        {
            Debug.LogError("[VoiceSync] 検証シーンの生成に失敗しました: " + exception.Message);
            Debug.LogException(exception);
            if (!isSaved && scene.IsValid() && scene.isLoaded && scene.path == SourcePath)
            {
                // 生成途中のオブジェクトを元シーンに保存しない。
                EditorSceneManager.OpenScene(SourcePath, OpenSceneMode.Single);
            }
        }
    }

    private static bool TargetExists()
    {
        string absolutePath = Path.Combine(Application.dataPath,
            "_Sandbox/NetworkTest/VoiceSync/VoiceSyncTest.unity");
        return File.Exists(absolutePath) || AssetDatabase.LoadMainAssetAtPath(ScenePath) != null;
    }

    private static T[] FindAll<T>(Scene scene) where T : Component
    {
        return scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
    }

    private static T FindSingle<T>(Scene scene) where T : Component
    {
        T[] components = FindAll<T>(scene);
        if (components.Length != 1)
            throw new InvalidOperationException(typeof(T).Name + " が元シーンに1つ必要です。");
        return components[0];
    }

    private static SerializedProperty RequireProperty(SerializedObject target, string name)
    {
        SerializedProperty property = target.FindProperty(name);
        if (property == null)
            throw new InvalidOperationException(target.targetObject.GetType().Name + "." + name + " が見つかりません。");
        return property;
    }

    private static WordObstacle CreateObstacle(GameObject prefab, Transform stageRoot,
        RunnerTrain train, LeaderSwitch leaderSwitch, string name, int id, float position,
        string word, Color requiredColor)
    {
        var instance = PrefabUtility.InstantiatePrefab(prefab, stageRoot) as GameObject;
        if (instance == null) throw new InvalidOperationException("障害物Prefabを配置できませんでした。");

        instance.name = name;
        instance.transform.localPosition = new Vector3(position, 1.5f, 0f);
        instance.transform.localRotation = Quaternion.identity;
        PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
        PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);

        WordObstacle obstacle = instance.GetComponent<WordObstacle>();
        var properties = new SerializedObject(obstacle);
        RequireProperty(properties, "_word").stringValue = word;
        RequireProperty(properties, "_requiredColor").colorValue = requiredColor;
        RequireProperty(properties, "_stopDistance").floatValue = 2f;
        RequireProperty(properties, "_obstacleId").intValue = id;
        RequireProperty(properties, "_trackPosition").floatValue = position;
        RequireProperty(properties, "_train").objectReferenceValue = train;
        RequireProperty(properties, "_leaderSwitch").objectReferenceValue = leaderSwitch;
        RequireProperty(properties, "_voiceInput").objectReferenceValue = null;
        RequireProperty(properties, "_localSpeaker").objectReferenceValue = null;
        properties.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(obstacle);
        return obstacle;
    }
}
