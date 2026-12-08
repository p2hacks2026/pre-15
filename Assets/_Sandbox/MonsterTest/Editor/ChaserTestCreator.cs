using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// #52 化け物のプレハブ(Chaser.prefab)と確認用シーン(MonsterTest.unity)を一括作成するエディタ拡張。
/// NavMesh の Bake と保存は人が行う。作成後に Unity 上でこのファイルを含む Editor フォルダを削除し、PR には含めない。
/// </summary>
public static class ChaserTestCreator
{
    const string Folder = "Assets/_Sandbox/MonsterTest";
    const string ScenePath = Folder + "/MonsterTest.unity";
    const string ChaserPath = "Assets/_Project/Prefabs/Enemy/Chaser.prefab";
    const string MapPath = "Assets/_Sandbox/EscapeMapTest/EscapeMap_Temp.prefab";
    const string PlayerPath = "Assets/_Project/Prefabs/Player/Player.prefab";
    const string ResultScreenPath = "Assets/_Project/Prefabs/UI/ResultScreen.prefab";

    // 化け物の開始位置(スタート部屋の奥の隅。プレイヤーから約8m)
    static readonly Vector3 ChaserStart = new Vector3(5f, 0f, -5f);

    [MenuItem("Tools/Create Chaser Test")]
    static void CreateAll()
    {
        // 既にどれかがあれば上書きせず中止する
        string[] targets = { ChaserPath, ScenePath };
        foreach (string path in targets)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                Debug.LogWarning($"[ChaserTestCreator] 既にあるため中止しました: {path}");
                return;
            }
        }

        // 使うプレハブがそろっているか先に確かめる
        string[] required = { MapPath, PlayerPath, ResultScreenPath };
        foreach (string path in required)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            {
                Debug.LogError($"[ChaserTestCreator] プレハブが見つからないため中止しました(#51 のブランチから分岐していますか): {path}");
                return;
            }
        }

        // 開いているシーンに未保存の変更があれば保存するか確認する(キャンセルなら中止)
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.Log("[ChaserTestCreator] キャンセルしました。");
            return;
        }

        if (!CreateChaserPrefab())
        {
            return;
        }

        CreateScene();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[ChaserTestCreator] 作成が終わりました。Stage の NavMeshSurface で Bake し、シーンを保存してください。");
    }

    /// <summary>化け物のプレハブを作業用のプレビューシーンで組み立てて保存する。</summary>
    static bool CreateChaserPrefab()
    {
        Scene workScene = EditorSceneManager.NewPreviewScene();
        try
        {
            GameObject root = new GameObject("Chaser");
            SceneManager.MoveGameObjectToScene(root, workScene);

            NavMeshAgent agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.5f;
            agent.height = 2f;
            root.AddComponent<ChaserMonster>();

            // 仮の見た目(カプセル)。当たり判定は不要なので Collider は外す
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 1f, 0f);
            Object.DestroyImmediate(body.GetComponent<Collider>());

            PrefabUtility.SaveAsPrefabAsset(root, ChaserPath, out bool success);
            if (!success)
            {
                Debug.LogError($"[ChaserTestCreator] プレハブの作成に失敗しました: {ChaserPath}");
                return false;
            }
            Debug.Log($"[ChaserTestCreator] 作成しました: {ChaserPath}");
            return true;
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(workScene);
        }
    }

    /// <summary>確認用シーンを作って保存する(NavMesh は Bake しない)。</summary>
    static void CreateScene()
    {
        if (!AssetDatabase.IsValidFolder(Folder))
        {
            AssetDatabase.CreateFolder("Assets/_Sandbox", "MonsterTest");
        }

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // ライト(カメラは Player のものを使う)
        GameObject lightObj = new GameObject("Directional Light");
        Light light = lightObj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1f;
        light.shadows = LightShadows.Soft;
        lightObj.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // Stage の下にマップを置き、NavMeshSurface は子だけを焼く設定にする
        GameObject stage = new GameObject("Stage");
        NavMeshSurface surface = stage.AddComponent<NavMeshSurface>();
        surface.collectObjects = CollectObjects.Children;
        GameObject map = PlacePrefab(MapPath, scene, Vector3.zero);
        map.transform.SetParent(stage.transform, true);

        // Player は PlayerSpawn_01 の位置に置く(なければ既定の位置)
        Transform spawn = map.transform.Find("Markers/PlayerSpawn_01");
        Vector3 spawnPos = spawn != null ? spawn.position : new Vector3(-3f, 0f, -4f);
        PlacePrefab(PlayerPath, scene, spawnPos);

        // 化け物
        PlacePrefab(ChaserPath, scene, ChaserStart);

        // ゲームの流れ(納品数は使わないが GameFlow が探すため置く)と結果画面
        GameObject system = new GameObject("GameSystem");
        system.AddComponent<DeliveryCounter>();
        system.AddComponent<GameFlow>();
        PlacePrefab(ResultScreenPath, scene, Vector3.zero);

        if (EditorSceneManager.SaveScene(scene, ScenePath))
        {
            Debug.Log($"[ChaserTestCreator] 作成しました: {ScenePath}");
        }
        else
        {
            Debug.LogError($"[ChaserTestCreator] シーンの保存に失敗しました: {ScenePath}");
        }
    }

    /// <summary>プレハブをシーン直下に置く。</summary>
    static GameObject PlacePrefab(string path, Scene scene, Vector3 pos)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = pos;
        instance.transform.rotation = Quaternion.identity;
        return instance;
    }
}
