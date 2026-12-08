using System;
using System.Linq;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>作業者が一度だけ実行する#73検証シーン構築用。生成後はEditorフォルダごと削除する。</summary>
internal static class RunnerSyncSetupMenu
{
    private const string SourceScene = "Assets/_Sandbox/LeaderSwitchTest/LeaderSwitchTest.unity";
    private const string TargetScene = "Assets/_Sandbox/NetworkTest/RunnerSync/RunnerSyncTest.unity";
    private const string RunnerPrefab = "Assets/_Project/Prefabs/Player/RunnerPlayer.prefab";
    private const string SetupMenu = "Tools/Network/Setup Runner Sync Test";
    private const string ValidateMenu = "Tools/Network/Validate Runner Sync Test";

    [MenuItem(SetupMenu, true)]
    private static bool CanSetupRunnerSyncTest() => !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling;

    [MenuItem(SetupMenu)]
    private static void SetupRunnerSyncTest()
    {
        if (!CanSetupRunnerSyncTest()) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(TargetScene) != null)
        {
            // 再実行しても作業済みのシーンを上書きしない。
            EditorSceneManager.OpenScene(TargetScene, OpenSceneMode.Single);
            ValidateSetup();
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScene) == null ||
            AssetDatabase.LoadAssetAtPath<GameObject>(RunnerPrefab) == null)
        {
            Debug.LogError("[RunnerSync Setup] 元の検証シーン・RunnerPlayer.prefabが見つかりません。");
            return;
        }
        if (!EditorUtility.DisplayDialog("Runner Sync Test", "LeaderSwitchTestを複製して、#73専用の検証シーンを作成します。元のシーンやプレハブは変更しません。", "作成", "キャンセル")) return;
        if (!AssetDatabase.CopyAsset(SourceScene, TargetScene))
        {
            Debug.LogError("[RunnerSync Setup] シーンの複製に失敗しました: " + TargetScene);
            return;
        }
        try
        {
            Scene scene = EditorSceneManager.OpenScene(TargetScene, OpenSceneMode.Single);
            ConfigureRunner();
            ConfigureNetwork();
            if (!ValidateSetup()) throw new InvalidOperationException("設定検証に失敗しました。");
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, TargetScene)) throw new InvalidOperationException("シーンを保存できませんでした。");
            Debug.Log("[RunnerSync Setup] 作成・設定検査・保存完了: " + TargetScene);
        }
        catch (Exception exception)
        {
            // 失敗時も既存アセットを自動削除しない。対象シーンを作業者が確認する。
            Debug.LogError("[RunnerSync Setup] 構築を中断しました。新規シーンを確認し、再生成する場合は対象シーンだけをUnityで削除してください。\n" + exception);
        }
    }

    private static void ConfigureRunner()
    {
        Scene scene = RequireTargetScene();
        RunnerTrain train = FindUnique<RunnerTrain>(scene);
        LeaderSwitch leader = FindUnique<LeaderSwitch>(scene);
        FindUnique<StageGenerator>(scene);
        FindUnique<SideViewCamera>(scene);
        if (FindAll<NetworkManager>(scene).Length != 0) throw new InvalidOperationException("元のシーンにNetworkManagerがあります。");

        foreach (RunnerMember member in FindAll<RunnerMember>(scene))
        {
            if (member.transform.parent != train.transform) throw new InvalidOperationException("想定外のRunnerMemberの配置です。");
            Object.DestroyImmediate(member.gameObject);
        }
        foreach (LeaderSwitchTestDriver driver in FindAll<LeaderSwitchTestDriver>(scene)) Object.DestroyImmediate(driver.gameObject);
        foreach (RunnerTestDriver driver in FindAll<RunnerTestDriver>(scene)) Object.DestroyImmediate(driver.gameObject);
        foreach (VoiceAbilityInput voice in FindAll<VoiceAbilityInput>(scene))
        {
            if (voice.transform.parent != null || voice.gameObject.name != "Voice") throw new InvalidOperationException("想定外の音声入力の配置です。");
            Object.DestroyImmediate(voice.gameObject);
        }
        var trainData = new SerializedObject(train);
        trainData.FindProperty("_members").ClearArray();
        trainData.FindProperty("_isNetworkControlled").boolValue = true;
        trainData.ApplyModifiedPropertiesWithoutUndo();
        SetReference(leader, "_voiceInput", null);
    }

    private static void ConfigureNetwork()
    {
        Scene scene = RequireTargetScene();
        RunnerTrain train = FindUnique<RunnerTrain>(scene);
        LeaderSwitch leader = FindUnique<LeaderSwitch>(scene);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RunnerPrefab);
        if (!prefab.TryGetComponent<RunnerMember>(out var member) || !prefab.TryGetComponent<RunnerIdentity>(out _) ||
            prefab.GetComponentInChildren<NetworkObject>(true) != null) throw new InvalidOperationException("RunnerPlayer.prefabの構成が不正です。");

        var root = new GameObject("RunnerNetwork");
        var transport = root.AddComponent<UnityTransport>();
        var manager = root.AddComponent<NetworkManager>();
        manager.NetworkConfig = new NetworkConfig
        {
            NetworkTransport = transport,
            ConnectionApproval = true,
            PlayerPrefab = null,
            EnableSceneManagement = false,
            AutoSpawnPlayerPrefabClientSide = false,
            TickRate = 30
        };
        manager.RunInBackground = true;
        var session = root.AddComponent<RelaySessionController>();
        var sessionData = new SerializedObject(session);
        sessionData.FindProperty("_maxPlayers").intValue = 4;
        sessionData.ApplyModifiedPropertiesWithoutUndo();
        var sync = root.AddComponent<RunnerNetworkSync>();
        SetReference(sync, "_train", train);
        SetReference(sync, "_leaderSwitch", leader);
        SetReference(sync, "_runnerPrefab", member);
        root.AddComponent<RunnerSyncTestView>();

        if (FindAll<EventSystem>(scene).Length == 0)
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
    }

    [MenuItem(ValidateMenu, true)]
    private static bool CanValidateRunnerSyncTest() => CanSetupRunnerSyncTest() && SceneManager.GetActiveScene().path == TargetScene;

    [MenuItem(ValidateMenu)]
    private static void ValidateRunnerSyncTest() => ValidateSetup();

    private static bool ValidateSetup()
    {
        try
        {
            Scene scene = RequireTargetScene();
            RunnerTrain train = FindUnique<RunnerTrain>(scene);
            LeaderSwitch leader = FindUnique<LeaderSwitch>(scene);
            StageGenerator stage = FindUnique<StageGenerator>(scene);
            SideViewCamera camera = FindUnique<SideViewCamera>(scene);
            NetworkManager manager = FindUnique<NetworkManager>(scene);
            UnityTransport transport = FindUnique<UnityTransport>(scene);
            RelaySessionController session = FindUnique<RelaySessionController>(scene);
            RunnerNetworkSync sync = FindUnique<RunnerNetworkSync>(scene);
            RunnerSyncTestView view = FindUnique<RunnerSyncTestView>(scene);
            FindUnique<EventSystem>(scene);
            FindUnique<InputSystemUIInputModule>(scene);
            var trainData = new SerializedObject(train);
            var syncData = new SerializedObject(sync);
            var stageData = new SerializedObject(stage);
            var prefab = syncData.FindProperty("_runnerPrefab").objectReferenceValue as RunnerMember;
            var config = manager.NetworkConfig;
            bool valid = trainData.FindProperty("_isNetworkControlled").boolValue && trainData.FindProperty("_members").arraySize == 0 &&
                FindAll<RunnerMember>(scene).Length == 0 && FindAll<VoiceAbilityInput>(scene).Length == 0 &&
                FindAll<LeaderSwitchTestDriver>(scene).Length == 0 && FindAll<RunnerTestDriver>(scene).Length == 0 &&
                FindAll<NetworkObject>(scene).Length == 0 &&
                new SerializedObject(leader).FindProperty("_voiceInput").objectReferenceValue == null &&
                new SerializedObject(leader).FindProperty("_train").objectReferenceValue == train &&
                stageData.FindProperty("_train").objectReferenceValue == train && stageData.FindProperty("_sequence").arraySize > 0 &&
                new SerializedObject(camera).FindProperty("_train").objectReferenceValue == train &&
                syncData.FindProperty("_train").objectReferenceValue == train && syncData.FindProperty("_leaderSwitch").objectReferenceValue == leader &&
                prefab != null && AssetDatabase.GetAssetPath(prefab.gameObject) == RunnerPrefab && prefab.GetComponent<RunnerIdentity>() != null &&
                prefab.GetComponentInChildren<NetworkObject>(true) == null &&
                manager.gameObject == transport.gameObject && manager.gameObject == session.gameObject && manager.gameObject == sync.gameObject &&
                manager.gameObject == view.gameObject && config != null && config.NetworkTransport == transport &&
                config.ConnectionApproval && config.PlayerPrefab == null && !config.EnableSceneManagement && !config.AutoSpawnPlayerPrefabClientSide &&
                manager.RunInBackground && session.MaxPlayers == 4;
            if (!valid) throw new InvalidOperationException("参照・コンポーネント・ネットワーク設定に不一致があります。");
            for (int i = 0; i < session.MaxPlayers; i++)
                if (!leader.TryGetColorEntry(i, out _, out _)) throw new InvalidOperationException("担当色が不足しています。");
            Debug.Log("[RunnerSync Setup] シーン設定の検査に合格しました。Play Modeでの通信確認は別途必要です。");
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError("[RunnerSync Setup] 検証失敗: " + exception.Message);
            return false;
        }
    }

    private static Scene RequireTargetScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != TargetScene) throw new InvalidOperationException("対象外のシーンは編集しません。");
        return scene;
    }

    private static T[] FindAll<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

    private static T FindUnique<T>(Scene scene) where T : Component
    {
        T[] items = FindAll<T>(scene);
        if (items.Length != 1) throw new InvalidOperationException(typeof(T).Name + " が1つではありません。");
        return items[0];
    }

    private static void SetReference(Component component, string name, Object value)
    {
        var data = new SerializedObject(component);
        SerializedProperty property = data.FindProperty(name);
        if (property == null) throw new InvalidOperationException(component.GetType().Name + "." + name + " がありません。");
        property.objectReferenceValue = value;
        data.ApplyModifiedPropertiesWithoutUndo();
    }
}
