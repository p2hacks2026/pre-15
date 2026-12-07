using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// #30 HUD のプレハブ(HUD.prefab)と確認用シーン(HUDTest.unity)を一括作成するエディタ拡張。
/// TMP の取り込みと日本語フォントアセットの作成は人が先に行う。作成後に Unity 上でこのファイルを含む
/// Editor フォルダを削除し、PR には含めない。
/// </summary>
public static class HUDTestCreator
{
    const string Folder = "Assets/_Sandbox/HUDTest";
    const string ScenePath = Folder + "/HUDTest.unity";
    const string HudPath = "Assets/_Project/Prefabs/UI/HUD.prefab";
    const string FontAssetPath = "Assets/_ThirdParty/Fonts/NotoSansJP/NotoSansJP-Regular SDF.asset";
    const string DeliveryPointPath = "Assets/_Project/Prefabs/Stage/DeliveryPoint.prefab";
    const string PlayerPath = "Assets/_Project/Prefabs/Player/Player.prefab";
    const string ItemPath = "Assets/_Project/Prefabs/Item/Item.prefab";

    [MenuItem("Tools/Create HUD Test")]
    static void CreateAll()
    {
        // 既にどれかがあれば上書きせず中止する
        string[] targets = { HudPath, ScenePath };
        foreach (string path in targets)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                Debug.LogWarning($"[HUDTestCreator] 既にあるため中止しました: {path}");
                return;
            }
        }

        // 日本語フォントアセットが無ければ中止する(TMP の取り込みとフォントアセット作成は人が先に行う)
        TMP_FontAsset fontAsset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
        if (fontAsset == null)
        {
            Debug.LogError($"[HUDTestCreator] フォントアセットが見つからないため中止しました: {FontAssetPath}");
            return;
        }

        // 使うプレハブがそろっているか先に確かめる
        string[] required = { DeliveryPointPath, PlayerPath, ItemPath };
        foreach (string path in required)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            {
                Debug.LogError($"[HUDTestCreator] プレハブが見つからないため中止しました: {path}");
                return;
            }
        }

        // 開いているシーンに未保存の変更があれば保存するか確認する(キャンセルなら中止)
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.Log("[HUDTestCreator] キャンセルしました。");
            return;
        }

        if (!CreateHudPrefab(fontAsset))
        {
            return;
        }

        CreateScene();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[HUDTestCreator] 作成が終わりました。シーンで動作を確認してください。");
    }

    /// <summary>HUD のプレハブを作業用のプレビューシーンで組み立てて保存する。</summary>
    static bool CreateHudPrefab(TMP_FontAsset fontAsset)
    {
        // バーの中身は Filled 表示に画像が要るので、Unity 標準の UI 画像を使う
        Sprite barSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");

        Scene workScene = EditorSceneManager.NewPreviewScene();
        try
        {
            // Canvas(画面全体に重ねる、1920×1080 基準で拡大縮小。クリックするUIはないので Graphic Raycaster は付けない)
            GameObject root = new GameObject("HUD", typeof(RectTransform));
            SceneManager.MoveGameObjectToScene(root, workScene);
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // 体力(左下)
            GameObject healthPanel = CreatePanel(root.transform, "HealthPanel", new Vector2(0f, 0f),
                new Vector2(40f, 40f), new Vector2(520f, 44f));
            Image healthFill = CreateFill(healthPanel.transform, "Fill", barSprite, new Color(0.9f, 0.2f, 0.2f, 1f));
            TextMeshProUGUI healthText = CreateText(healthPanel.transform, "ValueText", fontAsset, 32,
                TextAlignmentOptions.Center, "100 / 100");
            Stretch(healthText.rectTransform);

            // パッションゲージ(体力の上)
            GameObject passionPanel = CreatePanel(root.transform, "PassionPanel", new Vector2(0f, 0f),
                new Vector2(40f, 100f), new Vector2(520f, 36f));
            Image passionFill = CreateFill(passionPanel.transform, "Fill", barSprite, new Color(1f, 0.85f, 0.1f, 1f));
            passionFill.fillAmount = 0f;
            TextMeshProUGUI passionText = CreateText(passionPanel.transform, "ValueText", fontAsset, 28,
                TextAlignmentOptions.Center, "パッション 0%");
            Stretch(passionText.rectTransform);

            // 認識した言葉(中央の少し下)
            TextMeshProUGUI keywordText = CreateText(root.transform, "KeywordText", fontAsset, 96,
                TextAlignmentOptions.Center, "来るなー！");
            RectTransform keywordRect = keywordText.rectTransform;
            keywordRect.anchorMin = new Vector2(0.5f, 0.5f);
            keywordRect.anchorMax = new Vector2(0.5f, 0.5f);
            keywordRect.sizeDelta = new Vector2(1400f, 160f);
            keywordRect.anchoredPosition = new Vector2(0f, -200f);

            // 納品数(右上)
            TextMeshProUGUI deliveryText = CreateText(root.transform, "DeliveryText", fontAsset, 48,
                TextAlignmentOptions.Right, "納品 0");
            RectTransform deliveryRect = deliveryText.rectTransform;
            deliveryRect.anchorMin = new Vector2(1f, 1f);
            deliveryRect.anchorMax = new Vector2(1f, 1f);
            deliveryRect.pivot = new Vector2(1f, 1f);
            deliveryRect.sizeDelta = new Vector2(500f, 70f);
            deliveryRect.anchoredPosition = new Vector2(-40f, -40f);

            // 照準(画面中央の小さな白い点)
            GameObject crosshair = new GameObject("Crosshair", typeof(RectTransform));
            crosshair.transform.SetParent(root.transform, false);
            RectTransform crosshairRect = crosshair.GetComponent<RectTransform>();
            crosshairRect.anchorMin = new Vector2(0.5f, 0.5f);
            crosshairRect.anchorMax = new Vector2(0.5f, 0.5f);
            crosshairRect.sizeDelta = new Vector2(8f, 8f);
            crosshairRect.anchoredPosition = Vector2.zero;
            Image crosshairImage = crosshair.AddComponent<Image>();
            crosshairImage.color = Color.white;
            crosshairImage.raycastTarget = false;

            // ビューの参照を割り当てる(ロジック側の参照は空のまま、実行時にシーンから探す)
            AssignHealthView(root, healthFill, healthText);
            AssignDeliveryCountView(root, deliveryText);
            AssignAbilityView(root, keywordText, passionFill, passionText);

            PrefabUtility.SaveAsPrefabAsset(root, HudPath, out bool success);
            if (!success)
            {
                Debug.LogError($"[HUDTestCreator] プレハブの作成に失敗しました: {HudPath}");
                return false;
            }
            Debug.Log($"[HUDTestCreator] 作成しました: {HudPath}");
            return true;
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(workScene);
        }
    }

    static void AssignHealthView(GameObject root, Image fill, TMP_Text valueText)
    {
        HealthView view = root.AddComponent<HealthView>();
        SerializedObject so = new SerializedObject(view);
        so.FindProperty("_fillImage").objectReferenceValue = fill;
        so.FindProperty("_valueText").objectReferenceValue = valueText;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void AssignDeliveryCountView(GameObject root, TMP_Text countText)
    {
        DeliveryCountView view = root.AddComponent<DeliveryCountView>();
        SerializedObject so = new SerializedObject(view);
        so.FindProperty("_countText").objectReferenceValue = countText;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void AssignAbilityView(GameObject root, TMP_Text keywordText, Image passionFill, TMP_Text passionText)
    {
        AbilityView view = root.AddComponent<AbilityView>();
        SerializedObject so = new SerializedObject(view);
        so.FindProperty("_keywordText").objectReferenceValue = keywordText;
        so.FindProperty("_passionFillImage").objectReferenceValue = passionFill;
        so.FindProperty("_passionText").objectReferenceValue = passionText;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>確認用シーンを作って保存する。</summary>
    static void CreateScene()
    {
        if (!AssetDatabase.IsValidFolder(Folder))
        {
            AssetDatabase.CreateFolder("Assets/_Sandbox", "HUDTest");
        }

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // ライト(カメラは Player のものを使う)
        GameObject lightObj = new GameObject("Directional Light");
        Light light = lightObj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1f;
        light.shadows = LightShadows.Soft;
        lightObj.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // 床(30m四方の Plane)
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.localScale = new Vector3(3f, 1f, 3f);
        SceneManager.MoveGameObjectToScene(floor, scene);

        GameObject player = PlacePrefab(PlayerPath, scene, new Vector3(0f, 0f, -4f));
        PlacePrefab(DeliveryPointPath, scene, new Vector3(0f, 0f, 6f));

        // アイテム3個(落ちて床に乗る)
        PlacePrefab(ItemPath, scene, new Vector3(-2f, 0.5f, 0f));
        PlacePrefab(ItemPath, scene, new Vector3(0f, 0.5f, 0f));
        PlacePrefab(ItemPath, scene, new Vector3(2f, 0.5f, 0f));

        // 納品数
        GameObject system = new GameObject("GameSystem");
        system.AddComponent<DeliveryCounter>();

        // HUD
        PlacePrefab(HudPath, scene, Vector3.zero);

        // 確認用: K でダメージ、H で回復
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
            Debug.Log($"[HUDTestCreator] 作成しました: {ScenePath}");
        }
        else
        {
            Debug.LogError($"[HUDTestCreator] シーンの保存に失敗しました: {ScenePath}");
        }
    }

    /// <summary>角に寄せる背景つきパネルを作る。</summary>
    static GameObject CreatePanel(Transform parent, string name, Vector2 corner, Vector2 position, Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = corner;
        rect.anchorMax = corner;
        rect.pivot = corner;
        rect.sizeDelta = size;
        rect.anchoredPosition = position;

        Image background = go.AddComponent<Image>();
        background.color = new Color(0f, 0f, 0f, 0.5f);
        background.raycastTarget = false;
        return go;
    }

    /// <summary>パネルいっぱいに広がる Filled の Image を作る(左から右へ伸びる)。</summary>
    static Image CreateFill(Transform parent, string name, Sprite sprite, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Stretch(go.GetComponent<RectTransform>());

        Image image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.type = Image.Type.Filled;
        image.fillMethod = Image.FillMethod.Horizontal;
        image.fillOrigin = (int)Image.OriginHorizontal.Left;
        image.fillAmount = 1f;
        image.raycastTarget = false;
        return image;
    }

    /// <summary>日本語フォントを指定した TMP の文字を作る。</summary>
    static TextMeshProUGUI CreateText(Transform parent, string name, TMP_FontAsset fontAsset, float size,
        TextAlignmentOptions alignment, string content)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        text.font = fontAsset;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = Color.white;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.text = content;
        return text;
    }

    /// <summary>親いっぱいに広げる。</summary>
    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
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
