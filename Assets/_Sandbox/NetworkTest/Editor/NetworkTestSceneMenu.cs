using System.IO;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

internal static class NetworkTestSceneMenu
{
    private const string ScenePath = "Assets/_Sandbox/NetworkTest/NetworkTest.unity";

    [MenuItem("Tools/Network/Open Local Network Test")]
    private static void OpenLocalNetworkTest()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || SceneManager.GetActiveScene().path == ScenePath)
        {
            return;
        }

        var existingScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
        var absolutePath = Path.Combine(Application.dataPath, "_Sandbox/NetworkTest/NetworkTest.unity");
        if (existingScene == null && File.Exists(absolutePath))
        {
            Debug.LogError($"シーンを読み込めませんでした。Unityのインポート状態を確認してください。 {ScenePath}");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        if (existingScene != null)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return;
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var networkRoot = new GameObject("NetworkTest");
        var transport = networkRoot.AddComponent<UnityTransport>();
        var manager = networkRoot.AddComponent<NetworkManager>();
        // 各シーンのDefault Player Prefabを使い、共有のPrefab一覧を参照しない。
        manager.NetworkConfig = new NetworkConfig
        {
            NetworkTransport = transport,
            EnableSceneManagement = false
        };
        manager.RunInBackground = true;
        networkRoot.AddComponent<LocalConnectionTest>();

        if (!EditorSceneManager.SaveScene(scene, ScenePath))
        {
            Debug.LogError($"検証シーンを保存できませんでした。 {ScenePath}");
        }
    }
}
