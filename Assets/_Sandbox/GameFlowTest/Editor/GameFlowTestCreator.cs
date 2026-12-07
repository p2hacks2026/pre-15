using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// #33 結果画面のプレハブ(ResultScreen.prefab)と確認用シーン(GameFlowTest.unity)を一括作成するエディタ拡張。
/// NavMesh の Bake は人が行う。作成後に Unity 上でこのファイルを含む Editor フォルダを削除し、PR には含めない。
/// </summary>
public static class GameFlowTestCreator
{
    const string Folder = "Assets/_Sandbox/GameFlowTest";
    const string ScenePath = Folder + "/GameFlowTest.unity";
    const string ResultScreenPath = "Assets/_Project/Prefabs/UI/ResultScreen.prefab";
    const string MapPath = "Assets/_Sandbox/TempMapTest/Map_Temp.prefab";
    const string DeliveryPointPath = "Assets/_Project/Prefabs/Stage/DeliveryPoint.prefab";
    const string PlayerPath = "Assets/_Project/Prefabs/Player/Player.prefab";
    const string ItemPath = "Assets/_Project/Prefabs/Item/Item.prefab";
    const string EnemyPath = "Assets/_Project/Prefabs/Enemy/Enemy.prefab";

    [MenuItem("Tools/Create Game Flow Test")]
    static void CreateAll()
    {
        // 既にどれかがあれば上書きせず中止する
        string[] targets = { ResultScreenPath, ScenePath };
        foreach (string path in targets)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                Debug.LogWarning($"[GameFlowTestCreator] 既にあるため中止しました: {path}");
                return;
            }
        }

        // 使うプレハブがそろっているか先に確かめる
        string[] required = { MapPath, DeliveryPointPath, PlayerPath, ItemPath, EnemyPath };
        foreach (string path in required)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            {
                Debug.LogError($"[GameFlowTestCreator] プレハブが見つからないため中止しました: {path}");
                return;
            }
        }

        // 開いているシーンに未保存の変更があれば保存するか確認する(キャンセルなら中止)
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.Log("[GameFlowTestCreator] キャンセルしました。");
            return;
        }

        if (!CreateResultScreenPrefab())
        {
            return;
        }

        CreateScene();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[GameFlowTestCreator] 作成が終わりました。Stage の NavMeshSurface で Bake し、シーンを保存してください。");
    }

    /// <summary>結果画面のプレハブを作業用のプレビューシーンで組み立てて保存する。</summary>
    static bool CreateResultScreenPrefab()
    {
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        Scene workScene = EditorSceneManager.NewPreviewScene();
        try
        {
            // Canvas(画面全体に重ねる、1920×1080 基準で拡大縮小)
            GameObject root = new GameObject("ResultScreen", typeof(RectTransform));
            SceneManager.MoveGameObjectToScene(root, workScene);
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // 半透明の黒い全画面パネル
            GameObject panel = new GameObject("Panel", typeof(RectTransform));
            panel.transform.SetParent(root.transform, false);
            RectTransform panelRect = panel.GetComponent<RectTransform>();
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
            Image image = panel.AddComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0.6f);
            image.raycastTarget = false;

            Text resultText = CreateText(panel.transform, "ResultText", font, 96, new Vector2(0f, 120f), "成功");
            Text countText = CreateText(panel.transform, "CountText", font, 48, new Vector2(0f, 0f), "納品 0 / 3");
            CreateText(panel.transform, "HintText", font, 36, new Vector2(0f, -100f), "Rキーでもう一度");

            // ビューの参照を割り当てる(GameFlow は空のまま、実行時にシーンから探す)
            ResultScreen resultScreen = root.AddComponent<ResultScreen>();
            SerializedObject so = new SerializedObject(resultScreen);
            so.FindProperty("_panel").objectReferenceValue = panel;
            so.FindProperty("_resultText").objectReferenceValue = resultText;
            so.FindProperty("_countText").objectReferenceValue = countText;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, ResultScreenPath, out bool success);
            if (!success)
            {
                Debug.LogError($"[GameFlowTestCreator] プレハブの作成に失敗しました: {ResultScreenPath}");
                return false;
            }
            Debug.Log($"[GameFlowTestCreator] 作成しました: {ResultScreenPath}");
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
            AssetDatabase.CreateFolder("Assets/_Sandbox", "GameFlowTest");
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

        PlacePrefab(DeliveryPointPath, scene, Vector3.zero);
        GameObject player = PlacePrefab(PlayerPath, scene, new Vector3(-3f, 0f, -4f));

        // アイテム3個(ItemSpawn_01〜03 の少し上。落ちて床に乗る)
        PlacePrefab(ItemPath, scene, new Vector3(16f, 0.5f, 58f));
        PlacePrefab(ItemPath, scene, new Vector3(20f, 0.5f, 59f));
        PlacePrefab(ItemPath, scene, new Vector3(24f, 0.5f, 58f));

        // 敵1体。巡回地点はマップの EnemyPoint_01・02
        GameObject enemy = PlacePrefab(EnemyPath, scene, new Vector3(20f, 0f, 50f));
        Transform point1 = map.transform.Find("Markers/EnemyPoint_01");
        Transform point2 = map.transform.Find("Markers/EnemyPoint_02");
        EnemyAI enemyAI = enemy.GetComponent<EnemyAI>();
        if (enemyAI != null && point1 != null && point2 != null)
        {
            SerializedObject so = new SerializedObject(enemyAI);
            SerializedProperty points = so.FindProperty("_patrolPoints");
            points.arraySize = 2;
            points.GetArrayElementAtIndex(0).objectReferenceValue = point1;
            points.GetArrayElementAtIndex(1).objectReferenceValue = point2;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        else
        {
            Debug.LogWarning("[GameFlowTestCreator] 敵の巡回地点を割り当てられませんでした。手で割り当ててください。");
        }

        // 納品数とゲームの流れ
        GameObject system = new GameObject("GameSystem");
        system.AddComponent<DeliveryCounter>();
        system.AddComponent<GameFlow>();

        // 結果画面
        PlacePrefab(ResultScreenPath, scene, Vector3.zero);

        // 確認用: Kキーでダメージ(失敗をすぐ確かめるため)
        GameObject tester = new GameObject("PlayerHealthTester");
        PlayerHealthTester healthTester = tester.AddComponent<PlayerHealthTester>();
        PlayerHealth playerHealth = player.GetComponent<PlayerHealth>();
        if (playerHealth != null)
        {
            SerializedObject so = new SerializedObject(healthTester);
            so.FindProperty("_playerHealth").objectReferenceValue = playerHealth;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        if (EditorSceneManager.SaveScene(scene, ScenePath))
        {
            Debug.Log($"[GameFlowTestCreator] 作成しました: {ScenePath}");
        }
        else
        {
            Debug.LogError($"[GameFlowTestCreator] シーンの保存に失敗しました: {ScenePath}");
        }
    }

    /// <summary>中央基準の Legacy Text を子として作る。</summary>
    static Text CreateText(Transform parent, string name, Font font, int size, Vector2 pos, string content)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(1200f, size * 1.5f);
        rect.anchoredPosition = pos;

        Text text = go.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.color = Color.white;
        text.raycastTarget = false;
        text.text = content;
        return text;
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
