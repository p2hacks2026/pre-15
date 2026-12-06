using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// #14 仮プレハブ(Player・Enemy・Item・DeliveryPoint)とマテリアルを一括作成するエディタ拡張。
/// プレハブ作成後に Unity 上でこのファイルを削除し、PR には含めない。
/// </summary>
public static class TempPrefabCreator
{
    const string MaterialFolder = "Assets/_Project/Art/Materials";
    const string PrefabRoot = "Assets/_Project/Prefabs";

    [MenuItem("Tools/Create Temp Prefabs")]
    static void CreateAll()
    {
        // フォルダ(Item/・Stage/ は新規。既にあれば何もしない)
        EnsureFolder(PrefabRoot, "Player");
        EnsureFolder(PrefabRoot, "Enemy");
        EnsureFolder(PrefabRoot, "Item");
        EnsureFolder(PrefabRoot, "Stage");

        // マテリアル(既にあれば上書きせずそのまま使う)
        Material playerMat = CreateMaterial("M_Temp_Player", new Color(0.2f, 0.4f, 1f));
        Material enemyMat = CreateMaterial("M_Temp_Enemy", new Color(0.9f, 0.15f, 0.15f));
        Material itemMat = CreateMaterial("M_Temp_Item", new Color(1f, 0.85f, 0.1f));
        Material deliveryMat = CreateMaterial("M_Temp_DeliveryPoint", new Color(0.2f, 0.8f, 0.3f));

        // 作業用のプレビューシーンで組み立て、開いているシーンを汚さない
        Scene workScene = EditorSceneManager.NewPreviewScene();
        try
        {
            // プレイヤー: 高さ2mのCapsule。正面(+Z)の胸の高さに目印の箱
            {
                GameObject root = CreateRoot("Player", workScene);
                CapsuleCollider col = root.AddComponent<CapsuleCollider>();
                col.center = new Vector3(0f, 1f, 0f);
                col.height = 2f;
                col.radius = 0.5f;

                GameObject model = CreatePrimitiveChild(root.transform, PrimitiveType.Capsule,
                    new Vector3(0f, 1f, 0f), Vector3.one, playerMat);
                model.name = "Model";

                // 一人称カメラ(目の高さ)をふさがないよう、足元から1.2mに置く。マテリアルは既定(白)のまま
                GameObject marker = CreatePrimitiveChild(model.transform, PrimitiveType.Cube,
                    new Vector3(0f, 0.2f, 0.45f), new Vector3(0.3f, 0.15f, 0.2f), null);
                marker.name = "FrontMarker";

                SavePrefab(root, PrefabRoot + "/Player/Player.prefab");
            }

            // 敵: 1.5m角のCube(赤)
            {
                GameObject root = CreateRoot("Enemy", workScene);
                BoxCollider col = root.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, 0.75f, 0f);
                col.size = new Vector3(1.5f, 1.5f, 1.5f);

                GameObject model = CreatePrimitiveChild(root.transform, PrimitiveType.Cube,
                    new Vector3(0f, 0.75f, 0f), new Vector3(1.5f, 1.5f, 1.5f), enemyMat);
                model.name = "Model";

                SavePrefab(root, PrefabRoot + "/Enemy/Enemy.prefab");
            }

            // アイテム: 0.5m角のCube(黄)
            {
                GameObject root = CreateRoot("Item", workScene);
                BoxCollider col = root.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, 0.25f, 0f);
                col.size = new Vector3(0.5f, 0.5f, 0.5f);

                GameObject model = CreatePrimitiveChild(root.transform, PrimitiveType.Cube,
                    new Vector3(0f, 0.25f, 0f), new Vector3(0.5f, 0.5f, 0.5f), itemMat);
                model.name = "Model";

                SavePrefab(root, PrefabRoot + "/Item/Item.prefab");
            }

            // 納品地点: 直径3m・高さ0.1mのCylinder(緑)。範囲判定は高さ2mのTrigger
            {
                GameObject root = CreateRoot("DeliveryPoint", workScene);
                BoxCollider col = root.AddComponent<BoxCollider>();
                col.isTrigger = true;
                col.center = new Vector3(0f, 1f, 0f);
                col.size = new Vector3(3f, 2f, 3f);

                // Cylinderは scale.y=1 で高さ2m・直径1mなので、0.05倍で高さ0.1mになる
                GameObject model = CreatePrimitiveChild(root.transform, PrimitiveType.Cylinder,
                    new Vector3(0f, 0.05f, 0f), new Vector3(3f, 0.05f, 3f), deliveryMat);
                model.name = "Model";

                SavePrefab(root, PrefabRoot + "/Stage/DeliveryPoint.prefab");
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(workScene);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[TempPrefabCreator] 仮プレハブの作成が終わりました。");
    }

    /// <summary>単色のマテリアルを作る。既にあれば上書きせず、既存のものを返す。</summary>
    static Material CreateMaterial(string name, Color color)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
        {
            Debug.Log($"[TempPrefabCreator] スキップ(既にあります): {path}");
            return existing;
        }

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

    /// <summary>
    /// Unity標準の図形を子として作る。Colliderはルートにそろえるため外す。
    /// mat が null のときは既定のマテリアルのまま。
    /// </summary>
    static GameObject CreatePrimitiveChild(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        if (mat != null)
        {
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }
        return go;
    }

    /// <summary>プレハブとして保存する。既にあれば上書きしない。保存後に作業用オブジェクトは消す。</summary>
    static void SavePrefab(GameObject root, string path)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
        {
            Debug.Log($"[TempPrefabCreator] スキップ(既にあります): {path}");
        }
        else
        {
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
            Debug.Log(success
                ? $"[TempPrefabCreator] 作成しました: {path}"
                : $"[TempPrefabCreator] 作成に失敗しました: {path}");
        }
        Object.DestroyImmediate(root);
    }

    /// <summary>空のルートオブジェクトを作業用シーンに作る。</summary>
    static GameObject CreateRoot(string name, Scene workScene)
    {
        GameObject root = new GameObject(name);
        SceneManager.MoveGameObjectToScene(root, workScene);
        return root;
    }

    /// <summary>フォルダが無ければ作る。</summary>
    static void EnsureFolder(string parent, string name)
    {
        if (!AssetDatabase.IsValidFolder(parent + "/" + name))
        {
            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
