using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// #17 仮マップ(Map_Temp.prefab)・マテリアル2つ・検証シーン(TempMapTest.unity)を一括作成するエディタ拡張。
/// 作成後に Unity 上でこのファイルを含む Editor フォルダを削除し、PR には含めない。
/// </summary>
public static class TempMapCreator
{
    const string Folder = "Assets/_Sandbox/TempMapTest";
    const string GroundMatPath = Folder + "/M_Temp_Ground.mat";
    const string WallMatPath = Folder + "/M_Temp_Wall.mat";
    const string MapPrefabPath = Folder + "/Map_Temp.prefab";
    const string ScenePath = Folder + "/TempMapTest.unity";
    const string DeliveryPointPath = "Assets/_Project/Prefabs/Stage/DeliveryPoint.prefab";
    const string PlayerPath = "Assets/_Project/Prefabs/Player/Player.prefab";

    [MenuItem("Tools/Create Temp Map")]
    static void CreateAll()
    {
        // 既にどれかがあれば上書きせず中止する
        string[] targets = { GroundMatPath, WallMatPath, MapPrefabPath, ScenePath };
        foreach (string path in targets)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                Debug.LogWarning($"[TempMapCreator] 既にあるため中止しました: {path}");
                return;
            }
        }

        // 開いているシーンに未保存の変更があれば保存するか確認する(キャンセルなら中止)
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.Log("[TempMapCreator] キャンセルしました。");
            return;
        }

        Material groundMat = CreateMaterial(GroundMatPath, new Color(0.6f, 0.6f, 0.6f));
        Material wallMat = CreateMaterial(WallMatPath, new Color(0.32f, 0.34f, 0.4f));

        // マップを作業用のプレビューシーンで組み立ててプレハブにする
        Scene workScene = EditorSceneManager.NewPreviewScene();
        try
        {
            GameObject map = new GameObject("Map_Temp");
            SceneManager.MoveGameObjectToScene(map, workScene);
            Transform floors = CreateEmpty(map.transform, "Floors", Vector3.zero).transform;
            Transform walls = CreateEmpty(map.transform, "Walls", Vector3.zero).transform;
            Transform markers = CreateEmpty(map.transform, "Markers", Vector3.zero).transform;

            // 床: 上面が y=0 になるよう厚さ0.2で y=-0.1 に置く
            CreateCube(floors, "Floor_Start", new Vector3(0f, -0.1f, 0f), new Vector3(12f, 0.2f, 12f), groundMat);
            CreateCube(floors, "Floor_A", new Vector3(0f, -0.1f, 16f), new Vector3(5f, 0.2f, 20f), groundMat);
            CreateCube(floors, "Floor_B", new Vector3(12.5f, -0.1f, 23.5f), new Vector3(20f, 0.2f, 5f), groundMat);
            CreateCube(floors, "Floor_C", new Vector3(20f, -0.1f, 36f), new Vector3(5f, 0.2f, 20f), groundMat);
            CreateCube(floors, "Floor_Room", new Vector3(20f, -0.1f, 54f), new Vector3(16f, 0.2f, 16f), groundMat);

            // 壁: 高さ3m・厚さ1m。角は重なってよい
            CreateCube(walls, "Wall_Start_S", new Vector3(0f, 1.5f, -6.5f), new Vector3(14f, 3f, 1f), wallMat);
            CreateCube(walls, "Wall_Start_W", new Vector3(-6.5f, 1.5f, 0f), new Vector3(1f, 3f, 14f), wallMat);
            CreateCube(walls, "Wall_Start_E", new Vector3(6.5f, 1.5f, 0f), new Vector3(1f, 3f, 14f), wallMat);
            CreateCube(walls, "Wall_Start_NL", new Vector3(-5f, 1.5f, 6.5f), new Vector3(4f, 3f, 1f), wallMat);
            CreateCube(walls, "Wall_Start_NR", new Vector3(5f, 1.5f, 6.5f), new Vector3(4f, 3f, 1f), wallMat);
            CreateCube(walls, "Wall_A_W", new Vector3(-3f, 1.5f, 16.5f), new Vector3(1f, 3f, 21f), wallMat);
            CreateCube(walls, "Wall_A_E", new Vector3(3f, 1.5f, 13.5f), new Vector3(1f, 3f, 15f), wallMat);
            CreateCube(walls, "Wall_AB_N", new Vector3(7f, 1.5f, 26.5f), new Vector3(21f, 3f, 1f), wallMat);
            CreateCube(walls, "Wall_B_S", new Vector3(13f, 1.5f, 20.5f), new Vector3(21f, 3f, 1f), wallMat);
            CreateCube(walls, "Wall_C_W", new Vector3(17f, 1.5f, 36f), new Vector3(1f, 3f, 20f), wallMat);
            CreateCube(walls, "Wall_C_E", new Vector3(23f, 1.5f, 33f), new Vector3(1f, 3f, 26f), wallMat);
            CreateCube(walls, "Wall_Room_N", new Vector3(20f, 1.5f, 62.5f), new Vector3(18f, 3f, 1f), wallMat);
            CreateCube(walls, "Wall_Room_W", new Vector3(11.5f, 1.5f, 54f), new Vector3(1f, 3f, 18f), wallMat);
            CreateCube(walls, "Wall_Room_E", new Vector3(28.5f, 1.5f, 54f), new Vector3(1f, 3f, 18f), wallMat);
            CreateCube(walls, "Wall_Room_SL", new Vector3(14f, 1.5f, 45.5f), new Vector3(6f, 3f, 1f), wallMat);
            CreateCube(walls, "Wall_Room_SR", new Vector3(26f, 1.5f, 45.5f), new Vector3(6f, 3f, 1f), wallMat);

            // 目印(見た目なしの空オブジェクト)。PlayerSpawn は奥(+Z)向き
            CreateMarker(markers, "PlayerSpawn_01", new Vector3(-3f, 0f, -4f));
            CreateMarker(markers, "PlayerSpawn_02", new Vector3(-1f, 0f, -4f));
            CreateMarker(markers, "PlayerSpawn_03", new Vector3(1f, 0f, -4f));
            CreateMarker(markers, "PlayerSpawn_04", new Vector3(3f, 0f, -4f));
            CreateMarker(markers, "ItemSpawn_01", new Vector3(16f, 0f, 58f));
            CreateMarker(markers, "ItemSpawn_02", new Vector3(20f, 0f, 59f));
            CreateMarker(markers, "ItemSpawn_03", new Vector3(24f, 0f, 58f));
            CreateMarker(markers, "EnemyPoint_01", new Vector3(15f, 0f, 50f));
            CreateMarker(markers, "EnemyPoint_02", new Vector3(25f, 0f, 50f));

            PrefabUtility.SaveAsPrefabAsset(map, MapPrefabPath, out bool success);
            if (!success)
            {
                Debug.LogError($"[TempMapCreator] プレハブの作成に失敗しました: {MapPrefabPath}");
                return;
            }
            Debug.Log($"[TempMapCreator] 作成しました: {MapPrefabPath}");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(workScene);
        }

        // 検証シーン: ライト・マップ・納品地点・プレイヤー(カメラは Player のものを使う)
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        GameObject lightObj = new GameObject("Directional Light");
        Light light = lightObj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1f;
        light.shadows = LightShadows.Soft;
        lightObj.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        PlacePrefab(MapPrefabPath, scene, Vector3.zero);
        PlacePrefab(DeliveryPointPath, scene, Vector3.zero);
        PlacePrefab(PlayerPath, scene, new Vector3(-3f, 0f, -4f));

        if (EditorSceneManager.SaveScene(scene, ScenePath))
        {
            Debug.Log($"[TempMapCreator] 作成しました: {ScenePath}");
        }
        else
        {
            Debug.LogError($"[TempMapCreator] シーンの保存に失敗しました: {ScenePath}");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[TempMapCreator] 仮マップの作成が終わりました。");
    }

    /// <summary>単色のマテリアルを作る(URP Lit、色は _BaseColor)。</summary>
    static Material CreateMaterial(string path, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null && GraphicsSettings.currentRenderPipeline != null)
        {
            shader = GraphicsSettings.currentRenderPipeline.defaultMaterial.shader;
        }
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }

        Material mat = new Material(shader);
        mat.SetColor("_BaseColor", color); // URP Lit の色
        mat.color = color;                 // 予備(Standard等の _Color)
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    /// <summary>Box Collider 付きの Cube を子として作る。</summary>
    static GameObject CreateCube(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    /// <summary>位置の目印になる空オブジェクトを子として作る。</summary>
    static GameObject CreateMarker(Transform parent, string name, Vector3 pos)
    {
        return CreateEmpty(parent, name, pos);
    }

    /// <summary>空オブジェクトを子として作る。</summary>
    static GameObject CreateEmpty(Transform parent, string name, Vector3 pos)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        return go;
    }

    /// <summary>プレハブをシーン直下に置く。見つからなければ警告して飛ばす。</summary>
    static void PlacePrefab(string path, Scene scene, Vector3 pos)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            Debug.LogWarning($"[TempMapCreator] プレハブが見つからないため置きませんでした: {path}");
            return;
        }
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = pos;
        instance.transform.rotation = Quaternion.identity;
    }
}
