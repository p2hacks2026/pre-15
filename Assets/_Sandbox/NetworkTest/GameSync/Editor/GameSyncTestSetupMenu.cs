using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>作業者のメニュー操作で独立した検証シーンを生成する。元シーンやPrefabは上書きしない。</summary>
internal static class GameSyncTestSetupMenu
{
    private const string MenuPath = "Tools/Network/Setup Game Sync Test";
    private const string SourcePath = "Assets/_Sandbox/NetworkTest/VoiceSync/VoiceSyncTest.unity";
    private const string ScenePath = "Assets/_Sandbox/NetworkTest/GameSync/GameSync.unity";
    private const string ChaserPath = "Assets/_Project/Prefabs/Enemy/Chaser.prefab";

    [MenuItem(MenuPath, true)]
    private static bool CanSetup() =>
        !EditorApplication.isPlayingOrWillChangePlaymode && PrefabStageUtility.GetCurrentPrefabStage() == null;

    [MenuItem(MenuPath)]
    private static void Setup()
    {
        if (!CanSetup()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
        {
            if (SceneManager.GetActiveScene().path != ScenePath &&
                EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return;
        }
        if (File.Exists(ScenePath))
        {
            Debug.LogError("[GameSync] 保存先が既にあります。インポート状態を確認してください。");
            return;
        }
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ChaserPath);
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourcePath) == null ||
            prefab == null || prefab.GetComponent<ChaserMonster>() == null)
        {
            Debug.LogError("[GameSync] VoiceSyncTestまたはChaserのPrefabがありません。");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        bool saved = false;
        try
        {
            Scene scene = EditorSceneManager.OpenScene(SourcePath, OpenSceneMode.Single);
            RunnerTrain train = FindSingle<RunnerTrain>(scene);
            StageGenerator stage = FindSingle<StageGenerator>(scene);
            RunnerNetworkSync network = FindSingle<RunnerNetworkSync>(scene);
            FindSingle<RunnerVoiceSync>(scene);
            FindSingle<VoiceSyncTestDriver>(scene);
            if (!train.IsNetworkControlled || train.Members.Count != 0 ||
                FindAll<GameFlow>(scene).Length != 0 || FindAll<ChaserMonster>(scene).Length != 0 ||
                FindAll<ExitPoint>(scene).Length != 0 || FindAll<RunnerGameSync>(scene).Length != 0)
                throw new InvalidOperationException("元シーンの構成が想定と異なります。");

            var stageProperties = new SerializedObject(stage);
            Transform stageRoot = RequireProperty(stageProperties, "_stageRoot").objectReferenceValue as Transform;
            if (stageRoot == null) stageRoot = stage.transform;
            float leaderStart = train.transform.position.x - stageRoot.position.x;
            float spacing = RequireProperty(new SerializedObject(train), "_spacing").floatValue;
            const float exitDistance = 40f;
            if (stage.TotalLength - leaderStart < exitDistance + 3f * spacing)
                throw new InvalidOperationException("4人の最後尾が出口へ到達できる長さがありません。");

            GameObject flowRoot = new GameObject("GameFlow");
            SceneManager.MoveGameObjectToScene(flowRoot, scene);
            GameFlow flow = flowRoot.AddComponent<GameFlow>();

            GameObject exitRoot = new GameObject("ExitPoint");
            SceneManager.MoveGameObjectToScene(exitRoot, scene);
            exitRoot.transform.SetParent(stageRoot, false);
            exitRoot.transform.localPosition = new Vector3(leaderStart + exitDistance, 0f, 0f);
            ExitPoint exitPoint = exitRoot.AddComponent<ExitPoint>();
            var exitProperties = new SerializedObject(exitPoint);
            RequireProperty(exitProperties, "_train").objectReferenceValue = train;
            RequireProperty(exitProperties, "_distance").floatValue = exitDistance;
            exitProperties.ApplyModifiedPropertiesWithoutUndo();

            var monsterRoot = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject;
            if (monsterRoot == null) throw new InvalidOperationException("Chaserを配置できませんでした。");
            monsterRoot.transform.position = train.transform.position - Vector3.right * 10f;
            ChaserMonster chaser = monsterRoot.GetComponent<ChaserMonster>();
            var chaserProperties = new SerializedObject(chaser);
            RequireProperty(chaserProperties, "_train").objectReferenceValue = train;
            chaserProperties.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(chaser);
            PrefabUtility.RecordPrefabInstancePropertyModifications(monsterRoot.transform);

            RunnerGameSync game = network.gameObject.AddComponent<RunnerGameSync>();
            var gameProperties = new SerializedObject(game);
            RequireProperty(gameProperties, "_gameFlow").objectReferenceValue = flow;
            RequireProperty(gameProperties, "_chaser").objectReferenceValue = chaser;
            RequireProperty(gameProperties, "_exitPoint").objectReferenceValue = exitPoint;
            gameProperties.ApplyModifiedPropertiesWithoutUndo();
            network.gameObject.AddComponent<GameSyncTestDriver>();

            if (File.Exists(ScenePath) || AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
                throw new IOException("同名シーンが存在します。");
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new IOException("検証シーンを保存できませんでした。");
            saved = true;
            Selection.activeGameObject = network.gameObject;
            Debug.Log("[GameSync] 検証シーンを生成しました: " + ScenePath, game);
        }
        catch (Exception exception)
        {
            Debug.LogError("[GameSync] 検証シーンの生成に失敗: " + exception.Message);
        }
        finally
        {
            if (!saved) EditorSceneManager.OpenScene(SourcePath, OpenSceneMode.Single);
        }
    }

    private static T[] FindAll<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

    private static T FindSingle<T>(Scene scene) where T : Component
    {
        T[] components = FindAll<T>(scene);
        if (components.Length != 1) throw new InvalidOperationException(typeof(T).Name + " が1個ではありません。");
        return components[0];
    }

    private static SerializedProperty RequireProperty(SerializedObject target, string name)
    {
        SerializedProperty property = target.FindProperty(name);
        if (property == null) throw new InvalidOperationException("参照が見つかりません: " + name);
        return property;
    }
}
