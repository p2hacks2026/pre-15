using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Issue #206 の一時ツール。検証シーンと本番を明示的に分け、既存のUI処理を残して配置する。</summary>
public static class UIBuilder
{
    private const string Menu = "Tools/P2Hacks/UI Builder/";
    private const string Source = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string TestFolder = "Assets/_Sandbox/TemporaryUITest";
    private const string Test = TestFolder + "/TemporaryUITest.unity";
    private const string Solo = TestFolder + "/TemporaryUISoloTest.unity";
    private const string Prefabs = "Assets/_Project/Prefabs/UI/";
    private const string Sprites = "Assets/_Project/Art/Sprites/UI/";
    private static readonly Color White = new Color(0.94f, 0.97f, 1f);
    private static readonly Color Cyan = new Color(0.35f, 0.90f, 0.98f);
    private static readonly Color Dark = new Color(0.035f, 0.065f, 0.10f, 0.94f);
    private static readonly Color Track = new Color(0.18f, 0.29f, 0.37f, 0.92f);
    private static readonly string[] RequiredSprites =
    {
        "Common/UI_Mic_On", "Common/UI_Mic_Off",
        "Title/TitlePanel", "Title/TitleMenuNormal", "Title/TitleMenuSelected",
        "Lobby/LobbyPlayerIcon", "Lobby/LobbyNamePlate", "Lobby/LobbyCopyIcon", "Lobby/LobbyExitIcon",
        "Lobby/LobbyStartButton", "Lobby/LobbyStartArrow", "Settings/SettingsBackButton",
        "Settings/SettingsSliderHandle", "Settings/SettingsVoiceTestFrame",
        "HUD/HUDProgressSegment", "HUD/HUDEnemyMarker", "HUD/HUDGoalIcon",
        "HUD/HUDLeaderMarker", "HUD/HUDTeamMarker", "HUD/HUDVoiceBackground", "HUD/HUDVoiceFill",
        "Gimmick/Gimmick_Background", "Gimmick/Gimmick_Frame", "Gimmick/Gimmick_ConditionFrame_L",
        "Gimmick/Gimmick_ConditionFrame_R", "Gimmick/Gimmick_Decoration", "Gimmick/Gimmick_Check",
        "Gimmick/Gimmick_Exclamation", "Gimmick/Gimmick_HorizontalSegment", "Gimmick/Gimmick_Person",
        "Gimmick/Volume_Frame", "Gimmick/Volume_Fill", "Gimmick/Volume_Threshold"
    };
    private static TMP_FontAsset _font;
    private static GameObject _previewModel;
    private static RuntimeAnimatorController _previewController;
    private static Material[] _previewMaterials;
    private static GameObject _previewCorridor;
    private static readonly Dictionary<string, UnityEngine.Rect> CoreBoundsCache = new();
    private static readonly Color MenuBackground = new Color(0.046f, 0.085f, 0.115f, 1f);
    private static readonly Color CardBackground = new Color(0.075f, 0.135f, 0.18f, 1f);

    [MenuItem(Menu + "Build All UI")]
    public static void BuildAllUI()
    {
        Run(() =>
        {
            PrepareAssets();
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if ((AssetDatabase.LoadAssetAtPath<SceneAsset>(Test) != null ||
                AssetDatabase.LoadAssetAtPath<SceneAsset>(Solo) != null) &&
                !EditorUtility.DisplayDialog("検証UIの再構築", "既存の #206 検証シーン2つを作り直します。本番Prefab・シーンは変更しません。", "再構築", "キャンセル")) return;
            if (!AssetDatabase.IsValidFolder(TestFolder))
                AssetDatabase.CreateFolder("Assets/_Sandbox", "TemporaryUITest");
            var source = EditorSceneManager.OpenScene(Source, OpenSceneMode.Single);
            Require(EditorSceneManager.SaveScene(source, Test, true), "検証シーンのコピーに失敗");
            var scene = EditorSceneManager.OpenScene(Test, OpenSceneMode.Single);
            BuildScene(scene);
            Require(ValidateScene(scene), "通信検証シーンに未設定の参照があります");
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene), "検証シーンを保存できません");
            Require(EditorSceneManager.SaveScene(scene, Solo, true), "ソロシーンをコピーできません");
            var solo = EditorSceneManager.OpenScene(Solo, OpenSceneMode.Single);
            var network = FindOne<RunnerNetworkSync>(solo);
            var serialized = new SerializedObject(network);
            var mode = serialized.FindProperty("_soloMode");
            Require(mode != null, "ソロモード設定が見つかりません");
            mode.boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Record(network);
            Require(ValidateScene(solo), "ソロ検証シーンに未設定の参照があります");
            EditorSceneManager.MarkSceneDirty(solo);
            Require(EditorSceneManager.SaveScene(solo), "ソロ検証シーンを保存できません");
            EditorSceneManager.OpenScene(Test, OpenSceneMode.Single);
            Debug.Log("[UI206] 一括生成完了。通信: " + Test + " / ソロ: " + Solo);
        });
    }

    [MenuItem(Menu + "Validate All UI")]
    public static void ValidateAllUI()
    {
        Run(() =>
        {
            PrepareAssets();
            var scene = SceneManager.GetActiveScene();
            Require(scene.path == Test || scene.path == Solo || scene.path == Source,
                "#206 の検証シーン、または EscapeStage を開いてください");
            Require(ValidateScene(scene), "UI検査に失敗しました");
            Debug.Log("[UI206] UI参照・素材・コンポーネント検査 OK: " + scene.path);
        });
    }

    [MenuItem(Menu + "Apply To Production")]
    public static void ApplyToProduction()
    {
        Run(() =>
        {
            PrepareAssets();
            Require(AssetDatabase.LoadAssetAtPath<SceneAsset>(Test) != null &&
                AssetDatabase.LoadAssetAtPath<SceneAsset>(Solo) != null, "先に Build All UI を実行してください");
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (!EditorUtility.DisplayDialog("本番UIへの反映",
                "通信・ソロ検証を完了しましたか？ 同じ構築処理を本番PrefabとEscapeStageへ適用します。検証シーンの手調整は自動転送しません。",
                "本番に適用", "キャンセル")) return;
            Require(ValidateScene(EditorSceneManager.OpenScene(Test, OpenSceneMode.Single)), "通信検証UIの参照が不足");
            Require(ValidateScene(EditorSceneManager.OpenScene(Solo, OpenSceneMode.Single)), "ソロ検証UIの参照が不足");
            // シーン上の参照・Overrideを壊さないよう、既存オブジェクトを削除・移動せずに編集する。
            EditPrefab("TitleScreen", root => BuildTitle(root.GetComponent<TitleScreen>()));
            EditPrefab("RoomWaitingScreen", root => BuildLobby(root.GetComponent<RoomWaitingScreen>()));
            EditPrefab("SettingsScreen", root => BuildSettings(root.GetComponent<SettingsScreen>()));
            EditPrefab("HUD", BuildHUD);
            EditPrefab("ResultScreen", root => BuildResult(root.GetComponent<ResultScreen>()));
            var source = EditorSceneManager.OpenScene(Source, OpenSceneMode.Single);
            BuildScene(source);
            Require(ValidateScene(source), "本番UIの参照が不足");
            EditorSceneManager.MarkSceneDirty(source);
            Require(EditorSceneManager.SaveScene(source), "本番シーンを保存できません");
            AssetDatabase.SaveAssets();
            Debug.Log("[UI206] 本番反映完了。EscapeStage で再生・動作確認してください。");
        });
    }

    private static void Run(Action action)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        { Debug.LogWarning("[UI206] Playを停止してから実行してください"); return; }
        try { action(); }
        catch (Exception exception) { Debug.LogError("[UI206] " + exception.Message + "\n" + exception.StackTrace); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void PrepareAssets()
    {
        CoreBoundsCache.Clear();
        foreach (string key in RequiredSprites) SpriteFor(key);
        var stagePanel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Stage/Panel_Mvp_0.prefab");
        Require(stagePanel != null && stagePanel.transform.Find("CorridorVisual") != null, "廊下の表示用モデルがありません");
        _previewCorridor = stagePanel.transform.Find("CorridorVisual").gameObject;
        _font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
            "Assets/_ThirdParty/Fonts/NotoSansJP/NotoSansJP-Regular SDF.asset");
        Require(_font != null, "日本語TMPフォントが見つかりません");
        var runner = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Player/Runner_Mvp.prefab");
        Require(runner != null && runner.transform.Find("Model") != null, "主人公モデルが見つかりません");
        _previewModel = runner.transform.Find("Model").gameObject;
        _previewController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/_Project/Art/Animations/RunnerAnimator.controller");
        Require(_previewController != null && _previewModel.GetComponentInChildren<Animator>(true) != null,
            "主人公Animatorが見つかりません");
        var identity = runner.GetComponent<RunnerIdentity>();
        Require(identity != null, "主人公の色設定が見つかりません");
        var colors = new SerializedObject(identity).FindProperty("_colorMaterials");
        Require(colors != null && colors.arraySize > 0, "主人公の着色対象が見つかりません");
        _previewMaterials = Enumerable.Range(0, colors.arraySize)
            .Select(i => colors.GetArrayElementAtIndex(i).objectReferenceValue as Material).ToArray();
        Require(_previewMaterials.All(x => x != null), "主人公の着色マテリアル参照が不足");
    }

    private static Sprite SpriteFor(string key)
    {
        var path = Sprites + key + ".png";
        var sprite = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();
        Require(sprite != null, "Spriteが見つかりません: " + path);
        return sprite;
    }

    // PNGのアルファを直接読み、有効描画領域を求める。インポート設定・元素材は変更しない。
    // 発光の薄い端は寸法の基準から外すが、画像自体は切り捨てない。
    private static UnityEngine.Rect CoreBounds(string key)
    {
        if (CoreBoundsCache.TryGetValue(key, out var bounds)) return bounds;
        // 選択素材と通常素材は同じボタン座標系。通常時の縦棒だけを拡大しない。
        if (key == "Title/TitleMenuSelected" || key == "Title/TitleMenuNormal")
        {
            bounds = UnityEngine.Rect.MinMaxRect(0.075f, 0.30f, 0.87f, 0.70f);
            CoreBoundsCache[key] = bounds;
            return bounds;
        }
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            Require(tex.LoadImage(File.ReadAllBytes(Sprites + key + ".png"), false), "PNGを読み込めません: " + key);
            var pixels = tex.GetPixels32();
            int maxAlpha = 0;
            foreach (var pixel in pixels) maxAlpha = Mathf.Max(maxAlpha, pixel.a);
            int threshold = Mathf.Max(1, Mathf.RoundToInt(maxAlpha * 0.74f));
            int minX = tex.width, minY = tex.height, maxX = -1, maxY = -1;
            for (int y = 0; y < tex.height; y++)
            for (int x = 0; x < tex.width; x++)
            {
                if (pixels[y * tex.width + x].a < threshold) continue;
                minX = Mathf.Min(minX, x); minY = Mathf.Min(minY, y);
                maxX = Mathf.Max(maxX, x); maxY = Mathf.Max(maxY, y);
            }
            Require(maxX >= minX && maxY >= minY, "透明な画像です: " + key);
            bounds = UnityEngine.Rect.MinMaxRect((float)minX / tex.width, (float)minY / tex.height,
                (maxX + 1f) / tex.width, (maxY + 1f) / tex.height);
            CoreBoundsCache[key] = bounds;
            return bounds;
        }
        finally { UnityEngine.Object.DestroyImmediate(tex); }
    }

    // Slotが実際の絵の配置枠。余白を外側に逃がすため、光彩を残したまま本体を揃えられる。
    private static Image ArtAt(Transform parent, string name, float x, float y, float w, float h,
        string key, Color? color = null, bool fit = true, string boundsKey = null)
    {
        var slot = Child(parent, name);
        Place(slot, x, y, w, h);
        var fitRect = Child(slot, "Fit");
        Place(fitRect, 0, 0, 1, 1);
        var sprite = SpriteFor(boundsKey ?? key);
        var bounds = CoreBounds(boundsKey ?? key);
        var fitter = Add<AspectRatioFitter>(fitRect.gameObject);
        fitter.enabled = fit;
        if (fit)
        {
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = sprite.rect.width * bounds.width / (sprite.rect.height * bounds.height);
        }
        Record(fitter);
        var artwork = Child(fitRect, "Artwork");
        artwork.anchorMin = new Vector2(-bounds.xMin / bounds.width, -bounds.yMin / bounds.height);
        artwork.anchorMax = new Vector2((1f - bounds.xMin) / bounds.width, (1f - bounds.yMin) / bounds.height);
        artwork.offsetMin = artwork.offsetMax = Vector2.zero;
        artwork.localScale = Vector3.one;
        Record(artwork);
        var image = Add<Image>(artwork.gameObject);
        Paint(image, key, color ?? Color.white, false, false);
        return image;
    }

    private static RectTransform ArtSlot(Image image) => (RectTransform)image.transform.parent.parent;

    // 設計値は1920x1080の画面におけるピクセル座標。比率への変換はここでだけ行う。
    private static void At(Component item, float x, float y, float w, float h) =>
        Place(item, x / 1920f, y / 1080f, w / 1920f, h / 1080f);

    private static Image ArtPx(Transform parent, string name, float x, float y, float w, float h,
        string key, Color? color = null, bool fit = true) =>
        ArtAt(parent, name, x / 1920f, y / 1080f, w / 1920f, h / 1080f, key, color, fit);

    private static TMP_Text TextPx(Transform parent, string name, string text, float size,
        float x, float y, float w, float h, Color? color = null, TextAlignmentOptions alignment = TextAlignmentOptions.Center)
        => TextAt(parent, name, text, size, x / 1920f, y / 1080f, w / 1920f, h / 1080f, color, alignment);

    private static void TextPx(TMP_Text label, float x, float y, float w, float h, float size,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center, FontStyles style = FontStyles.Normal)
    {
        if (label == null) return;
        At(label, x, y, w, h);
        Format(label, size, White, alignment);
        label.fontStyle = style;
        Record(label);
    }

    private static void FitDesignArea(RectTransform rect)
    {
        var fitter = Add<AspectRatioFitter>(rect.gameObject);
        fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        fitter.aspectRatio = 1920f / 1080f;
        fitter.enabled = true;
        Record(fitter);
    }

    private static void Round(Image image, Color color, bool raycast = false)
    {
        if (image == null) return;
        var sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        image.sprite = sprite;
        image.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple;
        image.color = color;
        image.preserveAspect = false;
        image.raycastTarget = raycast;
        Record(image);
    }

    private static Image CardAt(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var image = ImageAt(parent, name, x, y, w, h, null, color, false);
        Round(image, color);
        return image;
    }

    private static Button NewButton(Transform parent, string name, string label)
    {
        var rect = Child(parent, name);
        var button = Add<Button>(rect.gameObject);
        button.targetGraphic = Add<Image>(rect.gameObject);
        TextAt(rect, "Label", label, 38, 0.06f, 0.08f, 0.88f, 0.84f);
        return button;
    }

    private static T FindOne<T>(Scene scene) where T : Component
    {
        var values = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<T>(true)).ToArray();
        Require(values.Length == 1, scene.path + ": " + typeof(T).Name + " が " + values.Length + " 個あります");
        return values[0];
    }

    private static void BuildScene(Scene scene)
    {
        BuildTitle(FindOne<TitleScreen>(scene));
        var lobby = FindOne<RoomWaitingScreen>(scene);
        BuildLobby(lobby);
        BuildSettings(FindOne<SettingsScreen>(scene));
        BuildHUD(FindOne<ChaserDistanceView>(scene).GetComponentInParent<Canvas>(true).gameObject);
        BuildResult(FindOne<ResultScreen>(scene));
        // ロビーの声量調整・名前登録は現在シーン側の追加オブジェクト。
        var calibration = FindOne<VoiceCalibrationPanel>(scene);
        var personal = Ref<GameObject>(lobby, "_personalPanel");
        var card = personal.transform.Find("Card") as RectTransform;
        Require(card != null, "名前・マイク設定のカードがありません");
        BuildCalibration(calibration, card);
        Bind(lobby, "_calibrationPanel", calibration.gameObject);
        // キャリブレーションのStart/OnEnableを従来通りロビーで実行する。
        // 親モーダルのCanvasGroupで見た目と入力だけを隠す。
        calibration.gameObject.SetActive(true);
        Record(calibration.gameObject);
    }

    private static void EditPrefab(string name, Action<GameObject> build)
    {
        string path = Prefabs + name + ".prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            build(root);
            Require(PrefabUtility.SaveAsPrefabAsset(root, path) != null, "Prefab保存失敗: " + path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static void Record(UnityEngine.Object obj)
    {
        if (obj == null) return;
        EditorUtility.SetDirty(obj);
        if (PrefabUtility.IsPartOfPrefabInstance(obj))
            PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
    }

    private static T Ref<T>(Component owner, string field, bool required = true) where T : UnityEngine.Object
    {
        Require(owner != null, "UIスクリプトが見つかりません: " + field);
        var prop = new SerializedObject(owner).FindProperty(field);
        var value = prop == null ? null : prop.objectReferenceValue as T;
        if (required) Require(value != null, owner.name + " の " + field + " が未設定");
        return value;
    }

    private static void Bind(Component owner, string field, UnityEngine.Object value)
    {
        var so = new SerializedObject(owner);
        var prop = so.FindProperty(field);
        Require(prop != null, owner.name + ": " + field + " が見つかりません");
        prop.objectReferenceValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
        Record(owner);
    }

    private static void BindArray<T>(Component owner, string field, T[] values) where T : UnityEngine.Object
    {
        var so = new SerializedObject(owner);
        var prop = so.FindProperty(field);
        Require(prop != null && prop.isArray, owner.name + ": " + field + " が見つかりません");
        prop.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        so.ApplyModifiedPropertiesWithoutUndo();
        Record(owner);
    }

    private static RectTransform Rect(Component item) => (RectTransform)item.transform;
    private static RectTransform Rect(GameObject item) => (RectTransform)item.transform;

    // 左上基準の比率。解像度や親パネルの大きさが変わっても相対配置を維持する。
    private static void Place(RectTransform rect, float x, float y, float w, float h)
    {
        if (rect == null) return;
        rect.anchorMin = new Vector2(x, 1f - y - h);
        rect.anchorMax = new Vector2(x + w, 1f - y);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        Record(rect);
    }

    private static void Place(Component item, float x, float y, float w, float h)
    { if (item != null) Place(Rect(item), x, y, w, h); }

    private static RectTransform Child(Transform parent, string name)
    {
        var existing = parent.Find(name);
        if (existing != null)
        {
            Require(existing is RectTransform, name + " はRectTransformではありません");
            return (RectTransform)existing;
        }
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    private static T Add<T>(GameObject go) where T : Component
    {
        var value = go.GetComponent<T>();
        return value != null ? value : go.AddComponent<T>();
    }

    private static Image ImageAt(Transform parent, string name, float x, float y, float w, float h,
        string sprite = null, Color? color = null, bool preserve = true)
    {
        var rect = Child(parent, name);
        Place(rect, x, y, w, h);
        var image = Add<Image>(rect.gameObject);
        Paint(image, sprite, color ?? Color.white, preserve, false);
        return image;
    }

    private static void Paint(Image image, string sprite, Color color, bool preserve, bool raycast)
    {
        if (image == null) return;
        image.sprite = sprite == null ? null : SpriteFor(sprite);
        image.color = color;
        image.type = Image.Type.Simple;
        image.preserveAspect = preserve;
        image.raycastTarget = raycast;
        Record(image);
    }

    private static TMP_Text TextAt(Transform parent, string name, string text, float size,
        float x, float y, float w, float h, Color? color = null, TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        var rect = Child(parent, name);
        Place(rect, x, y, w, h);
        var label = Add<TextMeshProUGUI>(rect.gameObject);
        label.text = text;
        Format(label, size, color ?? White, alignment);
        label.raycastTarget = false;
        Record(label);
        return label;
    }

    private static void Format(TMP_Text label, float size, Color color, TextAlignmentOptions align)
    {
        if (label == null) return;
        label.font = _font;
        label.fontSize = size;
        label.enableAutoSizing = true;
        label.fontSizeMin = Mathf.Max(12f, size * 0.4f);
        label.fontSizeMax = size;
        label.alignment = align;
        label.color = color;
        label.overflowMode = TextOverflowModes.Ellipsis;
        Record(label);
    }

    private static void TextLayout(TMP_Text text, float x, float y, float w, float h, float size,
        TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        if (text == null) return;
        Place(text, x, y, w, h);
        Format(text, size, White, align);
    }

    private static void CanvasSetup(Component owner)
    {
        var scaler = owner.GetComponent<CanvasScaler>();
        Require(scaler != null, owner.name + ": CanvasScalerなし");
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        Record(scaler);
    }

    private static RectTransform Panel(Component owner, Color color)
    {
        CanvasSetup(owner);
        var panel = Ref<GameObject>(owner, "_panel");
        var rect = Rect(panel);
        Place(rect, 0, 0, 1, 1);
        FitDesignArea(rect);
        Paint(panel.GetComponent<Image>(), null, color, false, true);
        // 16:9以外でも背後の本番画面が余白から見えないようにする。
        var matte = ImageAt(rect, "UI206OuterMatte", -2, -2, 5, 5, null, color, false);
        matte.transform.SetAsFirstSibling();
        return rect;
    }

    private static void ButtonStyle(Button button, string sprite, string label = null, bool preserve = false)
    {
        if (button == null) return;
        var hit = Add<Image>(button.gameObject);
        Paint(hit, null, Color.clear, false, true);
        bool menu = sprite == "Title/TitleMenuNormal";
        var art = ArtAt(button.transform, "UI206ButtonArt", 0, 0, 1, 1, sprite, Color.white, preserve,
            menu ? "Title/TitleMenuSelected" : null);
        ArtSlot(art).SetAsFirstSibling();
        button.targetGraphic = art;
        button.transition = Selectable.Transition.ColorTint;
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(0.86f, 1f, 1f);
        colors.pressedColor = new Color(0.52f, 0.84f, 0.9f);
        colors.selectedColor = Color.white;
        colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.66f);
        button.colors = colors;
        if (menu)
        {
            button.transition = Selectable.Transition.SpriteSwap;
            var selected = SpriteFor("Title/TitleMenuSelected");
            button.spriteState = new SpriteState { highlightedSprite = selected, pressedSprite = selected,
                selectedSprite = selected, disabledSprite = SpriteFor(sprite) };
        }
        var text = button.GetComponentInChildren<TMP_Text>(true);
        if (text != null)
        {
            if (label != null) text.text = label;
            Place(text, menu ? 0.105f : 0.10f, 0.04f, menu ? 0.86f : 0.80f, 0.92f);
            Format(text, menu ? 64f : 48f, White, menu ? TextAlignmentOptions.Left : TextAlignmentOptions.Center);
            text.fontStyle = FontStyles.Bold;
            Record(text);
        }
        Record(button);
    }

    private static void RegularButtonStyle(Button button, string label = null, bool primary = false, float size = 40f)
    {
        if (button == null) return;
        var img = Add<Image>(button.gameObject);
        Round(img, primary ? new Color(0.14f, 0.43f, 0.49f) : CardBackground, true);
        button.targetGraphic = img;
        button.transition = Selectable.Transition.ColorTint;
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(0.63f, 1f, 1f);
        colors.pressedColor = new Color(0.52f, 0.75f, 0.82f);
        colors.selectedColor = new Color(0.75f, 1f, 1f);
        colors.disabledColor = new Color(0.42f, 0.42f, 0.42f, 0.74f);
        button.colors = colors;
        ArtAt(button.transform, "UI206Outline", 0.01f, 0.02f, 0.98f, 0.96f,
            "Settings/SettingsVoiceTestFrame", primary ? Cyan : new Color(0.42f, 0.66f, 0.73f), false);
        var text = button.GetComponentInChildren<TMP_Text>(true);
        if (text != null)
        {
            if (label != null) text.text = label;
            Place(text, 0.07f, 0.08f, 0.86f, 0.84f);
            Format(text, size, White, TextAlignmentOptions.Center);
            text.fontStyle = FontStyles.Bold;
            Record(text);
        }
        Record(button);
    }

    private static void InputStyle(TMP_InputField input)
    {
        if (input == null) return;
        Round(input.targetGraphic as Image, CardBackground, true);
        ArtAt(input.transform, "UI206InputOutline", 0, 0, 1, 1, "Settings/SettingsVoiceTestFrame",
            new Color(0.46f, 0.68f, 0.74f, 0.75f), false);
        Format(input.textComponent, 40, White, TextAlignmentOptions.Left);
        Format(input.placeholder as TMP_Text, 32, new Color(0.70f, 0.78f, 0.84f), TextAlignmentOptions.Left);
        Record(input);
    }

    private static void SliderStyle(Slider slider)
    {
        if (slider == null) return;
        var background = slider.transform.Find("Background") ?? slider.transform.Find("Track");
        if (background != null)
        {
            Place((RectTransform)background, 0, 0.40f, 1, 0.20f);
            Round(background.GetComponent<Image>(), Track, true);
        }
        if (slider.fillRect != null)
        {
            var fill = slider.fillRect;
            Place((RectTransform)fill.parent, 0, 0.40f, 1, 0.20f);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(slider.normalizedValue, 1);
            fill.offsetMin = fill.offsetMax = Vector2.zero;
            Round(fill.GetComponent<Image>(), Cyan);
            Record(fill);
        }
        if (slider.handleRect != null)
        {
            var handle = slider.handleRect;
            Place((RectTransform)handle.parent, 0, 0, 1, 1);
            handle.anchorMin = new Vector2(slider.normalizedValue, 0);
            handle.anchorMax = new Vector2(slider.normalizedValue, 1);
            handle.sizeDelta = new Vector2(74f, 0f);
            handle.anchoredPosition = Vector2.zero;
            Paint(handle.GetComponent<Image>(), null, Color.clear, false, true);
            var art = ArtAt(handle, "UI206HandleArt", 0, 0.03f, 1, 0.94f, "Settings/SettingsSliderHandle");
            slider.targetGraphic = art;
            Record(handle);
        }
        Record(slider);
    }

    private static void HorizontalGauge(RectTransform fill, float x, float y, float w, float h)
    {
        var track = (RectTransform)fill.parent;
        Place(track, x, y, w, h);
        Round(track.GetComponent<Image>(), Track);
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(0, 1);
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        Round(fill.GetComponent<Image>(), Cyan);
        Record(fill);
        ArtAt(track, "UI206GaugeOutline", -0.005f, -0.08f, 1.01f, 1.16f,
            "Settings/SettingsVoiceTestFrame", new Color(0.61f, 0.86f, 0.91f), false);
    }

    private static void Backdrop(RectTransform panel, bool lobby)
    {
        var rect = Child(panel, "UI206Backdrop");
        Place(rect, 0, 0, 1, 1);
        var image = Add<RawImage>(rect.gameObject);
        image.color = MenuBackground;
        image.raycastTarget = false;
        var view = Add<MenuBackdropView>(rect.gameObject);
        Bind(view, "_corridor", _previewCorridor);
        Bind(view, "_image", image);
        var so = new SerializedObject(view);
        so.FindProperty("_isLobby").boolValue = lobby;
        so.ApplyModifiedPropertiesWithoutUndo();
        Record(view);
        rect.SetSiblingIndex(1);
    }

    private static void TitleLine(Transform parent, float x, float y, float w, float h)
    {
        ImageAt(parent, "UI206TitleLine", x / 1920f, y / 1080f, w / 1920f, h / 1080f, null, Cyan, false);
    }

    private static CharacterPreviewView Preview(Transform panel, bool title)
    {
        var root = Child(panel, "UI206CharacterPreview");
        // 4人の足元を同じ高さに揃え、タイトルでは右側の領域に収める。
        At(root, title ? 1090f : 205f, title ? 525f : 288f, title ? 810f : 1510f, title ? 360f : 380f);
        var view = Add<CharacterPreviewView>(root.gameObject);
        var slots = new RawImage[4];
        for (int i = 0; i < slots.Length; i++)
        {
            var frame = Child(root, "Slot" + i);
            Place(frame, i * 0.25f + (title ? -0.014f : 0.012f), 0, title ? 0.278f : 0.226f, 1);
            var rect = Child(frame, "Viewport");
            Place(rect, 0, 0, 1, 1);
            slots[i] = Add<RawImage>(rect.gameObject);
            slots[i].raycastTarget = false;
            slots[i].color = Color.white;
            Record(slots[i]);
            var aspect = Add<AspectRatioFitter>(rect.gameObject);
            aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            aspect.aspectRatio = 0.75f;
            aspect.enabled = true;
            Record(aspect);
        }
        Bind(view, "_model", _previewModel);
        Bind(view, "_controller", _previewController);
        BindArray(view, "_colorMaterials", _previewMaterials);
        BindArray(view, "_slots", slots);
        var so = new SerializedObject(view);
        so.FindProperty("_titlePreview").boolValue = title;
        so.FindProperty("_running").boolValue = true;
        so.FindProperty("_padding").floatValue = 1.05f;
        so.ApplyModifiedPropertiesWithoutUndo();
        Record(view);
        return view;
    }

    private static void BuildTitle(TitleScreen screen)
    {
        var panel = Panel(screen, MenuBackground);
        Backdrop(panel, false);
        var online = Ref<GameObject>(screen, "_onlineControls");
        Place(Rect(online), 0, 0, 1, 1);
        var plate = ArtPx(panel, "UI206TitlePlate", 0, -5, 1170, 1090, "Title/TitlePanel",
            new Color(0.50f, 0.67f, 0.76f), false);
        ArtSlot(plate).SetSiblingIndex(2);
        // 元素材の斜め境界と同じ向きにシアンの細い線を重ねる。
        var edge = ImageAt(panel, "UI206TitleEdge", 0.54f, 0.5f, 0, 0, null, Cyan, false);
        var edgeRect = Rect(edge);
        edgeRect.anchorMin = edgeRect.anchorMax = new Vector2(0.557f, 0.5f);
        edgeRect.sizeDelta = new Vector2(4, 1100);
        edgeRect.anchoredPosition = Vector2.zero;
        edgeRect.localRotation = Quaternion.Euler(0, 0, -10f);
        edgeRect.SetSiblingIndex(3);
        Record(edgeRect);

        var title = panel.Find("GameTitle")?.GetComponent<TMP_Text>();
        TextPx(title, 105, 135, 1050, 155, 135, TextAlignmentOptions.Left, FontStyles.Bold | FontStyles.Italic);
        TitleLine(panel, 225, 299, 640, 7);
        for (int i = 0; i < 3; i++)
            ArtPx(panel, "UI206TitleSlash" + i, 890 + i * 33, 293, 24, 15, "HUD/HUDProgressSegment", Cyan, false);
        var create = Ref<Button>(screen, "_createButton");
        At(create, 235, 402, 710, 95);
        ButtonStyle(create, "Title/TitleMenuNormal", "ルーム作成");
        var openJoin = NewButton(online.transform, "UI206OpenJoin", "ルーム参加");
        At(openJoin, 235, 520, 710, 95);
        ButtonStyle(openJoin, "Title/TitleMenuNormal", "ルーム参加");
        var settings = Ref<Button>(screen, "_settingsButton");
        At(settings, 235, 638, 710, 95);
        ButtonStyle(settings, "Title/TitleMenuNormal", "設定");
        // 参加フォームは選択時だけ表示。既存の参加処理と入力欄はそのまま使う。
        var dialog = CardAt(online.transform, "UI206JoinDialog", 0.088f, 0.35f, 0.43f, 0.40f, CardBackground);
        dialog.transform.SetAsFirstSibling();
        ArtAt(dialog.transform, "Outline", 0, 0, 1, 1, "Settings/SettingsVoiceTestFrame", Cyan, false);
        TextAt(dialog.transform, "Heading", "ルーム参加", 60, 0.09f, 0.06f, 0.82f, 0.19f, White, TextAlignmentOptions.Left);
        TextAt(dialog.transform, "Help", "参加コードを入力してください", 31, 0.09f, 0.25f, 0.82f, 0.12f, White, TextAlignmentOptions.Left);
        var input = Ref<TMP_InputField>(screen, "_joinCodeInput");
        At(input, 240, 545, 680, 82);
        InputStyle(input);
        var join = Ref<Button>(screen, "_joinButton");
        At(join, 565, 680, 355, 82);
        RegularButtonStyle(join, "参加", true, 46);
        var closeJoin = NewButton(dialog.transform, "Close", "戻る");
        Place(closeJoin, 0.08f, 0.70f, 0.37f, 0.19f);
        RegularButtonStyle(closeJoin, "戻る", false, 40);
        Bind(screen, "_joinPanel", dialog.gameObject);
        Bind(screen, "_openJoinButton", openJoin);
        Bind(screen, "_closeJoinButton", closeJoin);
        dialog.gameObject.SetActive(false);
        input.gameObject.SetActive(false);
        join.gameObject.SetActive(false);
        Record(dialog.gameObject); Record(input.gameObject); Record(join.gameObject);
        TextPx(Ref<TMP_Text>(screen, "_statusText"), 185, 860, 760, 100, 30, TextAlignmentOptions.Left);
        Preview(panel, true);
        BuildMenuMic(panel, 0.035f, 0.87f);
    }

    private static void BuildLobby(RoomWaitingScreen screen)
    {
        var panel = Panel(screen, MenuBackground);
        Backdrop(panel, true);
        var heading = panel.Find("Heading")?.GetComponent<TMP_Text>();
        TextPx(heading, 75, 27, 500, 95, 88, TextAlignmentOptions.Left, FontStyles.Bold | FontStyles.Italic);
        if (heading != null) { heading.text = "LOBBY"; Record(heading); }
        TitleLine(panel, 73, 127, 450, 8);
        TextPx(panel, "UI206RoomCodeHeading", "ROOM CODE", 34, 1460, 28, 400, 42,
            White, TextAlignmentOptions.Left).fontStyle = FontStyles.Bold;
        var code = CardAt(panel, "UI206RoomCodeCard", 1450f / 1920, 80f / 1080, 400f / 1920, 82f / 1080,
            new Color(0.038f, 0.062f, 0.098f, 0.96f));
        ArtAt(code.transform, "Outline", 0, 0, 1, 1, "Settings/SettingsVoiceTestFrame", Cyan, false);
        code.transform.SetSiblingIndex(2);
        TextPx(Ref<TMP_Text>(screen, "_roomCodeText"), 1470, 87, 300, 67, 58,
            TextAlignmentOptions.Center, FontStyles.Bold);
        var copy = Ref<Button>(screen, "_copyButton");
        At(copy, 1778, 99, 52, 50);
        ButtonStyle(copy, "Lobby/LobbyCopyIcon", "", true);
        ArtPx(panel, "UI206CountFrame", 755, 150, 410, 96, "Lobby/LobbyNamePlate", Cyan, false);
        ArtPx(panel, "UI206PlayerIcon", 805, 168, 66, 60, "Lobby/LobbyPlayerIcon");
        TextPx(Ref<TMP_Text>(screen, "_countText"), 880, 160, 210, 74, 58,
            TextAlignmentOptions.Center, FontStyles.Bold);

        var preview = Preview(panel, false);
        Bind(screen, "_characterPreview", preview);
        ImageAt(panel, "UI206FootLine", 0.10f, 0.619f, 0.80f, 0.006f, null, Cyan, false);
        var names = new TMP_Text[4];
        var plates = new Image[4];
        var roles = new TMP_Text[4];
        for (int i = 0; i < 4; i++)
        {
            var oldName = panel.Find("Member" + (i + 1));
            var oldColor = panel.Find("Color" + (i + 1));
            if (oldName != null) { oldName.gameObject.SetActive(false); Record(oldName.gameObject); }
            if (oldColor != null) { oldColor.gameObject.SetActive(false); Record(oldColor.gameObject); }
            float x = 218f + 377.5f * i;
            plates[i] = ArtPx(panel, "UI206Member" + i, x, 693, 352, 86,
                "Lobby/LobbyNamePlate", Color.gray, false);
            names[i] = TextAt(ArtSlot(plates[i]), "Name", "参加待ち", 50, 0.12f, 0.10f, 0.76f, 0.80f);
            names[i].fontStyle = FontStyles.Bold;
            roles[i] = TextPx(panel, "UI206MemberRole" + i, "", 27, x, 785, 352, 43,
                new Color(0.76f, 0.88f, 0.93f));
        }
        BindArray(screen, "_memberTexts", names);
        BindArray(screen, "_memberColors", plates);
        BindArray(screen, "_memberRoleTexts", roles);

        BuildMenuMic(panel, 0.044f, 0.865f);
        var leave = Ref<Button>(screen, "_leaveButton");
        At(leave, 198, 918, 68, 68);
        ButtonStyle(leave, "Lobby/LobbyExitIcon", "", true);
        TextPx(panel, "UI206LeaveLabel", "退出", 37, 269, 918, 102, 68, White, TextAlignmentOptions.Left);
        // 退出ボタンのヒット領域に文字も含める。
        At(leave, 198, 918, 168, 68);
        var leaveArt = leave.transform.Find("UI206ButtonArt") as RectTransform;
        Place(leaveArt, 0, 0, 0.40f, 1);
        var leaveLabel = panel.Find("UI206LeaveLabel");
        if (leaveLabel != null) leaveLabel.SetAsLastSibling();

        var personal = NewButton(panel, "UI206OpenPersonal", "名前・マイク");
        At(personal, 395, 910, 255, 82);
        RegularButtonStyle(personal, "名前・マイク", false, 35);
        var rules = Ref<Button>(screen, "_openRulesButton");
        At(rules, 680, 910, 250, 82);
        RegularButtonStyle(rules, "ルール設定", false, 35);
        var start = Ref<Button>(screen, "_startButton");
        At(start, 1340, 877, 530, 132);
        ButtonStyle(start, "Lobby/LobbyStartButton", "ゲーム開始");
        var startLabel = start.GetComponentInChildren<TMP_Text>(true);
        Place(startLabel, 0.24f, 0.10f, 0.61f, 0.80f);
        Format(startLabel, 48, White, TextAlignmentOptions.Center);
        ArtAt(start.transform, "UI206StartArrow", 0.85f, 0.30f, 0.10f, 0.40f, "Lobby/LobbyStartArrow");
        ImageAt(panel, "UI206LobbyFooter", 0.10f, 0.946f, 0.58f, 0.004f, null, Cyan, false);
        TextPx(Ref<TMP_Text>(screen, "_statusText"), 430, 833, 1060, 66, 25);

        // ロビーと同じCanvas内で完結させる。子CanvasのsortingOrderは使用しない。
        foreach (var button in new[] { copy, leave, personal, rules, start })
        {
            var lockGroup = Add<CanvasGroup>(button.gameObject);
            lockGroup.interactable = true;
            lockGroup.blocksRaycasts = true;
            Record(lockGroup);
        }

        var personalRoot = Child(panel, "UI206PersonalPanel");
        Place(personalRoot, 0, 0, 1, 1);
        var personalGroup = Add<CanvasGroup>(personalRoot.gameObject);
        personalGroup.alpha = 0f;
        personalGroup.interactable = false;
        personalGroup.blocksRaycasts = false;
        personalGroup.ignoreParentGroups = false;
        Record(personalGroup);
        ModalScrim(personalRoot);
        var card = ModalCard(personalRoot, "Card", 0.20f, 0.075f, 0.60f, 0.85f);
        var personalHeading = TextAt(card, "PersonalHeading", "名前・マイク設定", 52,
            0.065f, 0.042f, 0.87f, 0.10f, White, TextAlignmentOptions.Left);
        personalHeading.fontStyle = FontStyles.Bold;
        ImageAt(card, "HeadingLine", 0.065f, 0.152f, 0.87f, 0.003f, null, Track, false);
        ImageAt(card, "SectionLine", 0.065f, 0.435f, 0.87f, 0.003f, null, Track, false);
        var close = NewButton(card, "Close", "閉じる");
        Place(close, 0.34f, 0.87f, 0.32f, 0.084f);
        ModalButtonStyle(close, "閉じる", false, 40f);
        Bind(screen, "_personalPanel", personalRoot.gameObject);
        Bind(screen, "_openPersonalButton", personal);
        Bind(screen, "_closePersonalButton", close);
        // 非表示中も親をActiveのままにし、声量調整の初期化を従来通り行う。
        personalRoot.gameObject.SetActive(true);
        Record(personalRoot.gameObject);

        // 名前欄はシーン上で追加されている既存オブジェクト。参照・入力イベントを維持する。
        var nameInput = Ref<TMP_InputField>(screen, "_playerNameInput", false);
        if (nameInput != null)
        {
            var registration = nameInput.transform.parent as RectTransform;
            Require(registration != null && registration.name == "PlayerNameRegistration",
                "既存の名前登録パネルが見つかりません");
            AttachModalContent(registration, card);
            Place(registration, 0.065f, 0.18f, 0.87f, 0.245f);
            Round(registration.GetComponent<Image>(), CardBackground);
            Place(nameInput, 0.04f, 0.30f, 0.65f, 0.35f);
            Round(nameInput.targetGraphic as Image, MenuBackground, true);
            ThinBorder(nameInput.targetGraphic as Image, new Color(0.44f, 0.65f, 0.72f), 2f);
            Format(nameInput.textComponent, 40, White, TextAlignmentOptions.Left);
            Format(nameInput.placeholder as TMP_Text, 32, new Color(0.70f, 0.78f, 0.84f), TextAlignmentOptions.Left);
            Record(nameInput);
            var register = Ref<Button>(screen, "_registerNameButton");
            Place(register, 0.72f, 0.30f, 0.24f, 0.35f);
            ModalButtonStyle(register, "登録", true, 38f);
            TextLayout(Ref<TMP_Text>(screen, "_playerNameStatus"), 0.04f, 0.69f, 0.92f, 0.27f, 30,
                TextAlignmentOptions.Left);
            TextLayout(registration.Find("Label")?.GetComponent<TMP_Text>(), 0.04f, 0.04f, 0.92f, 0.22f, 32,
                TextAlignmentOptions.Left);
            Bind(screen, "_registrationPanel", registration.gameObject);
            registration.gameObject.SetActive(true);
            Record(registration.gameObject);
        }

        // 既存のルールパネルはPrefabの子なので、親を変更せず全画面モーダルにする。
        // 実行時に最後のSiblingへ移すことで、Prefabインスタンスの並び順制約も回避する。
        var rulePanel = Ref<GameObject>(screen, "_rulePanel");
        var ruleRoot = Rect(rulePanel);
        Place(ruleRoot, 0, 0, 1, 1);
        Paint(rulePanel.GetComponent<Image>(), null, Color.clear, false, false);
        ModalScrim(ruleRoot);
        var ruleCard = ModalCard(ruleRoot, "Card", 0.20f, 0.10f, 0.60f, 0.80f);
        ruleCard.SetSiblingIndex(1);
        ImageAt(ruleCard, "HeadingLine", 0.065f, 0.16f, 0.87f, 0.003f, null, Track, false);
        var ruleHeading = ruleRoot.Find("Heading")?.GetComponent<TMP_Text>();
        TextLayout(ruleHeading, 0.24f, 0.135f, 0.52f, 0.09f, 52, TextAlignmentOptions.Left);
        if (ruleHeading != null) { ruleHeading.fontStyle = FontStyles.Bold; Record(ruleHeading); }
        var mode = Ref<Button>(screen, "_modeButton");
        var difficulty = Ref<Button>(screen, "_difficultyButton");
        var call = Ref<Button>(screen, "_callModeButton");
        var closeRules = Ref<Button>(screen, "_closeRulesButton");
        Place(mode, 0.24f, 0.255f, 0.52f, 0.085f); ModalButtonStyle(mode);
        Place(difficulty, 0.24f, 0.365f, 0.52f, 0.085f); ModalButtonStyle(difficulty);
        Place(call, 0.24f, 0.475f, 0.52f, 0.085f); ModalButtonStyle(call);
        TextLayout(Ref<TMP_Text>(screen, "_sectionText"), 0.24f, 0.59f, 0.155f, 0.08f, 36,
            TextAlignmentOptions.Left);
        var slider = Ref<Slider>(screen, "_sectionSlider");
        Place(slider, 0.41f, 0.59f, 0.35f, 0.08f); SliderStyle(slider);
        TextLayout(Ref<TMP_Text>(screen, "_ruleStatus"), 0.24f, 0.685f, 0.52f, 0.07f, 30);
        Place(closeRules, 0.40f, 0.78f, 0.20f, 0.085f);
        ModalButtonStyle(closeRules, "閉じる", false, 40f);
        rulePanel.SetActive(false);
        Record(rulePanel);
    }

    private static void BuildCalibration(VoiceCalibrationPanel panel, RectTransform card)
    {
        AttachModalContent(Rect(panel), card);
        Place(panel, 0.065f, 0.455f, 0.87f, 0.38f);
        Round(panel.GetComponent<Image>(), CardBackground);
        TextAt(panel.transform, "UI206CalibrationHeading", "声量調整・マイクテスト", 36,
            0.04f, 0.015f, 0.92f, 0.15f, White, TextAlignmentOptions.Left).fontStyle = FontStyles.Bold;
        var min = Ref<Slider>(panel, "_minSlider");
        var max = Ref<Slider>(panel, "_maxSlider");
        Place(min, 0.25f, 0.19f, 0.67f, 0.20f); SliderStyle(min);
        Place(max, 0.25f, 0.41f, 0.67f, 0.20f); SliderStyle(max);
        var fill = Ref<RectTransform>(panel, "_gaugeFill");
        var track = (RectTransform)fill.parent;
        Place(track, 0.05f, 0.66f, 0.90f, 0.13f);
        Round(track.GetComponent<Image>(), Track);
        ThinBorder(track.GetComponent<Image>(), new Color(0.44f, 0.65f, 0.72f), 2f);
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(0f, 1f);
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        Round(fill.GetComponent<Image>(), Cyan);
        Record(fill);
        TextLayout(Ref<TMP_Text>(panel, "_valueText"), 0.05f, 0.80f, 0.90f, 0.19f, 27);
        var labels = panel.transform.Cast<Transform>().Where(t => t.name == "Label")
            .Select(t => t.GetComponent<TMP_Text>()).Where(t => t != null).ToArray();
        foreach (var label in labels)
        {
            if (label == Ref<TMP_Text>(panel, "_valueText")) continue;
            string text = label.text ?? "";
            if (text.Contains("最大") || text.Contains("100%")) TextLayout(label, 0.04f, 0.41f, 0.20f, 0.20f, 29);
            else if (text.Contains("最小") || text.Contains("0%")) TextLayout(label, 0.04f, 0.19f, 0.20f, 0.20f, 29);
            else { label.gameObject.SetActive(false); Record(label.gameObject); }
        }
        panel.gameObject.SetActive(true);
        Record(panel.gameObject);
    }

    private static void AttachModalContent(RectTransform content, RectTransform card)
    {
        Require(content != null && card != null, "設定パネルの移動先がありません");
        if (content.parent != card) content.SetParent(card, false);
        Require(content.parent == card, "設定パネルの親を変更できません: " + content.name);
        Record(content);
    }

    private static void ModalScrim(RectTransform root)
    {
        // 16:9以外で生じる余白も覆い、背面のクリックを確実に止める。
        var scrim = ImageAt(root, "UI206ModalScrim", -2, -2, 5, 5, null,
            new Color(0.014f, 0.024f, 0.045f, 0.82f), false);
        scrim.raycastTarget = true;
        scrim.transform.SetAsFirstSibling();
        Record(scrim);
    }

    private static RectTransform ModalCard(RectTransform root, string name, float x, float y, float w, float h)
    {
        var card = CardAt(root, name, x, y, w, h, MenuBackground);
        ThinBorder(card, Cyan, 3f);
        card.transform.SetSiblingIndex(1);
        return Rect(card);
    }

    // 小さな線幅を直接指定する。ゲージ用のPNGをパネル全体に拡大しない。
    private static void ThinBorder(Image image, Color color, float width)
    {
        Require(image != null, "設定パネルの画像がありません");
        var outline = Add<UnityEngine.UI.Outline>(image.gameObject);
        outline.effectColor = color;
        outline.effectDistance = new Vector2(width, -width);
        outline.useGraphicAlpha = true;
        Record(outline);
    }

    private static void ModalButtonStyle(Button button, string label = null, bool primary = false, float size = 42f)
    {
        var image = Add<Image>(button.gameObject);
        Round(image, primary ? new Color(0.14f, 0.43f, 0.49f) : CardBackground, true);
        ThinBorder(image, primary ? Cyan : new Color(0.36f, 0.57f, 0.66f), 2f);
        button.targetGraphic = image;
        button.transition = Selectable.Transition.ColorTint;
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(0.63f, 1f, 1f);
        colors.pressedColor = new Color(0.52f, 0.75f, 0.82f);
        colors.selectedColor = new Color(0.75f, 1f, 1f);
        colors.disabledColor = new Color(0.42f, 0.42f, 0.42f, 0.74f);
        button.colors = colors;
        var text = button.GetComponentInChildren<TMP_Text>(true);
        if (text != null)
        {
            if (label != null) text.text = label;
            Place(text, 0.07f, 0.08f, 0.86f, 0.84f);
            Format(text, size, White, TextAlignmentOptions.Center);
            text.fontStyle = FontStyles.Bold;
            Record(text);
        }
        Record(button);
    }

    private static void BuildSettings(SettingsScreen screen)
    {
        var panel = Panel(screen, MenuBackground);
        var heading = panel.Find("Heading")?.GetComponent<TMP_Text>();
        TextPx(heading, 108, 24, 760, 86, 66, TextAlignmentOptions.Left, FontStyles.Bold | FontStyles.Italic);
        if (heading != null) { heading.text = "SETTINGS"; Record(heading); }
        TitleLine(panel, 108, 109, 520, 7);
        ImageAt(panel, "UI206MicHeadingLine", 0.055f, 0.174f, 0.003f, 0.045f, null, Cyan, false);
        ImageAt(panel, "UI206SoundHeadingLine", 0.535f, 0.174f, 0.003f, 0.045f, null, Cyan, false);
        TextPx(panel, "UI206MicHeading", "マイク設定", 48, 143, 170, 650, 75, White, TextAlignmentOptions.Left).fontStyle = FontStyles.Bold;
        TextPx(panel, "UI206SoundHeading", "サウンド設定", 48, 1075, 170, 690, 75, White, TextAlignmentOptions.Left).fontStyle = FontStyles.Bold;
        var thresholdLabel = panel.Find("ThresholdLabel")?.GetComponent<TMP_Text>();
        TextPx(thresholdLabel, 130, 303, 690, 55, 40, TextAlignmentOptions.Left);
        if (thresholdLabel != null) { thresholdLabel.text = "マイク感度"; Record(thresholdLabel); }
        var threshold = Ref<Slider>(screen, "_thresholdSlider");
        At(threshold, 140, 365, 650, 78); SliderStyle(threshold);
        Bind(screen, "_thresholdValue", TextPx(panel, "UI206ThresholdValue", "-35 dB", 34, 805, 365, 105, 78));
        TextPx(panel, "UI206ThresholdHelp", "右に動かすほど小さな声を拾いにくくなります", 25, 135, 452, 790, 44,
            new Color(0.70f, 0.79f, 0.84f), TextAlignmentOptions.Left);
        var micLabel = panel.Find("MicLabel")?.GetComponent<TMP_Text>();
        TextPx(micLabel, 130, 565, 700, 55, 40, TextAlignmentOptions.Left);
        if (micLabel != null) { micLabel.text = "マイク入力テスト"; Record(micLabel); }
        var fill = Ref<RectTransform>(screen, "_micBarFill");
        HorizontalGauge(fill, 140f / 1920f, 642f / 1080f, 650f / 1920f, 56f / 1080f);
        Bind(screen, "_micValue", TextPx(panel, "UI206MicValue", "-60 dB", 31, 800, 630, 125, 80));
        TextPx(panel, "UI206MicHelp", "話すとバーが反応します", 26, 135, 721, 760, 50,
            new Color(0.70f, 0.79f, 0.84f), TextAlignmentOptions.Left);
        var volumeLabel = panel.Find("VolumeLabel")?.GetComponent<TMP_Text>();
        TextPx(volumeLabel, 1055, 303, 690, 55, 40, TextAlignmentOptions.Left);
        if (volumeLabel != null) { volumeLabel.text = "マスター音量"; Record(volumeLabel); }
        var volume = Ref<Slider>(screen, "_volumeSlider");
        At(volume, 1060, 365, 650, 78); SliderStyle(volume);
        Bind(screen, "_volumeValue", TextPx(panel, "UI206VolumeValue", "100", 36, 1720, 365, 115, 78));
        ImageAt(panel, "UI206SettingsFooter", 0.042f, 0.845f, 0.925f, 0.003f, null, new Color(0.45f, 0.64f, 0.73f), false);
        var back = Ref<Button>(screen, "_backButton");
        At(back, 1605, 918, 300, 150);
        ButtonStyle(back, "Settings/SettingsBackButton", "戻る");
        var backLabel = back.GetComponentInChildren<TMP_Text>(true);
        Place(backLabel, 0.52f, 0.53f, 0.40f, 0.38f);
        Format(backLabel, 42, White, TextAlignmentOptions.Center);
        BuildMenuMic(panel, 0.052f, 0.88f);
    }

    private static void BuildMenuMic(Transform panel, float x, float y)
    {
        var icon = ArtAt(panel, "UI206MicStatus", x, y, 0.055f, 0.095f, "Common/UI_Mic_Off");
        var view = Add<MicrophoneStatusView>(ArtSlot(icon).gameObject);
        Bind(view, "_icon", icon);
        Bind(view, "_onSprite", SpriteFor("Common/UI_Mic_On"));
        Bind(view, "_offSprite", SpriteFor("Common/UI_Mic_Off"));
    }

    private static void BuildResult(ResultScreen screen)
    {
        var panel = Panel(screen, MenuBackground);
        var canvas = screen.GetComponent<Canvas>();
        canvas.sortingOrder = 15;
        Record(canvas);
        var old = Ref<Text>(screen, "_resultText", false);
        if (old != null) { old.enabled = false; Record(old); }
        var card = CardAt(panel, "UI206ResultCard", 0.15f, 0.12f, 0.70f, 0.76f,
            new Color(0.055f, 0.096f, 0.137f));
        card.transform.SetSiblingIndex(1);
        ArtAt(card.transform, "Frame", 0, 0, 1, 1, "Gimmick/Gimmick_Frame",
            new Color(0.41f, 0.57f, 0.68f), false);
        var heading = TextPx(panel, "UI206ResultHeading", "RESULT", 76, 560, 181, 800, 95, White);
        heading.fontStyle = FontStyles.Bold | FontStyles.Italic;
        var accent = ImageAt(panel, "UI206ResultAccent", 0.32f, 0.268f, 0.36f, 0.007f, null, Cyan, false);
        var icon = ImageAt(panel, "UI206ResultIcon", 0.44f, 0.31f, 0.12f, 0.14f, "Gimmick/Gimmick_Check", Cyan, true);
        var result = TextPx(panel, "UI206ResultText", "脱出結果", 112, 460, 480, 1000, 145);
        result.fontStyle = FontStyles.Bold;
        Bind(screen, "_styledResultText", result);
        Bind(screen, "_resultAccent", accent);
        Bind(screen, "_resultIcon", icon);
        Bind(screen, "_successSprite", SpriteFor("Gimmick/Gimmick_Check"));
        Bind(screen, "_failureSprite", SpriteFor("Gimmick/Gimmick_Exclamation"));
        var restart = Ref<Button>(screen, "_restartButton");
        var title = Ref<Button>(screen, "_titleButton");
        var leave = Ref<Button>(screen, "_leaveButton");
        Place(Rect(Ref<GameObject>(screen, "_onlineControls")), 0, 0, 1, 1);
        At(restart, 400, 695, 410, 104); RegularButtonStyle(restart, "リトライ", true, 51);
        At(title, 840, 695, 385, 104); RegularButtonStyle(title, "ロビーに戻る", false, 43);
        At(leave, 1255, 695, 265, 104); RegularButtonStyle(leave, "退出", false, 43);
        TextPx(Ref<TMP_Text>(screen, "_statusText"), 405, 820, 1110, 95, 29);
    }

    private static void BuildHUD(GameObject root)
    {
        var old = root.GetComponentInChildren<ChaserDistanceView>(true);
        Require(old != null, "HUDの既存距離表示が見つかりません");
        CanvasSetup(root.GetComponent<Canvas>());
        Require(root.GetComponentInChildren<ChaserCrisisView>(true) != null, "危機演出が不足しています");
        old.enabled = false; Record(old);
        var oldTrack = Ref<RectTransform>(old, "_track");
        oldTrack.gameObject.SetActive(false); Record(oldTrack.gameObject);
        var crosshair = root.transform.Find("Crosshair");
        if (crosshair != null) { crosshair.gameObject.SetActive(false); Record(crosshair.gameObject); }
        var canvas = root.GetComponent<Canvas>();
        canvas.sortingOrder = 5; Record(canvas);
        var content = Child(root.transform, "UI206Gameplay");
        Place(content, 0, 0, 1, 1);
        FitDesignArea(content);
        CardAt(content, "TopReadability", 0.177f, 0.010f, 0.70f, 0.172f,
            new Color(0.022f, 0.04f, 0.075f, 0.86f));
        var track = Child(content, "ProgressTrack");
        At(track, 430, 105, 1030, 25);
        var segments = new Image[24];
        for (int i = 0; i < segments.Length; i++)
            segments[i] = ArtAt(track, "Segment" + i, i / 24f + 0.003f, 0, 0.0355f, 1,
                "HUD/HUDProgressSegment", Color.white, false);
        var team = Child(track, "TeamMarker");
        Marker(team, 0, 1f, 220, 87, 4);
        var teamPeople = Child(team, "People");
        Marker(teamPeople, 0.5f, 1f, 176, 40, -41);
        var teamIcons = new Image[4];
        for (int i = 0; i < 4; i++)
            teamIcons[i] = ImageAt(teamPeople, "Member" + i, i * 0.25f, 0, 0.24f, 1,
                "Gimmick/Gimmick_Person");
        ArtAt(team, "Pointer", 0.40f, 0.52f, 0.20f, 0.33f, "HUD/HUDLeaderMarker");
        var enemy = Child(track, "EnemyMarker");
        Marker(enemy, 0, 0, 170, 62, -64);
        var enemyArt = ArtAt(enemy, "Icon", 0, 0, 1, 1, "HUD/HUDEnemyMarker");
        var enemyIcon = ArtSlot(enemyArt);
        Marker(enemyIcon, 0.5f, 1f, 62, 64, 10);
        var enemyText = TextAt(enemy, "Distance", "", 35, 0, 0.05f, 1, 0.60f,
            new Color(1f, 0.32f, 0.41f));
        enemyText.fontStyle = FontStyles.Bold;
        var goal = Child(track, "GoalMarker");
        Marker(goal, 1f, 0, 174, 122, -42);
        goal.anchoredPosition += new Vector2(132f, 0);
        Record(goal);
        ArtAt(goal, "Icon", 0.24f, 0.04f, 0.52f, 0.58f, "HUD/HUDGoalIcon");
        var goalText = TextAt(goal, "Distance", "", 35, 0, 0.67f, 1, 0.33f);
        goalText.fontStyle = FontStyles.Bold;

        var progress = Add<StageProgressView>(root);
        Bind(progress, "_content", content.gameObject);
        Bind(progress, "_track", track);
        BindArray(progress, "_segments", segments);
        Bind(progress, "_teamMarker", team);
        Bind(progress, "_teamIcons", teamPeople);
        BindArray(progress, "_teamMembers", teamIcons);
        Bind(progress, "_enemyMarker", enemy);
        Bind(progress, "_enemyIcon", enemyIcon);
        Bind(progress, "_enemyText", enemyText);
        Bind(progress, "_goalText", goalText);
        Bind(progress, "_warning", null);

        var mic = Child(content, "Microphone");
        Place(mic, 0, 0, 1, 1);
        var icon = ArtPx(mic, "MicIcon", 64, 935, 87, 113, "Common/UI_Mic_Off");
        var passionBackground = ArtPx(mic, "PassionBackground", 1748, 897, 120, 146, "HUD/HUDVoiceBackground");
        var passionFill = ArtAt(mic, "PassionFill", 1748f / 1920, 897f / 1080, 120f / 1920, 146f / 1080,
            "HUD/HUDVoiceFill", Color.white, true, "HUD/HUDVoiceBackground");
        passionFill.type = Image.Type.Filled;
        passionFill.fillMethod = Image.FillMethod.Vertical;
        passionFill.fillOrigin = (int)Image.OriginVertical.Bottom;
        passionFill.fillAmount = 0;
        Record(passionFill);
        var value = TextPx(mic, "Value", "0%", 29, 1720, 1041, 178, 34);
        value.fontStyle = FontStyles.Bold;
        var micView = Add<MicrophoneStatusView>(mic.gameObject);
        Bind(micView, "_icon", icon);
        Bind(micView, "_onSprite", SpriteFor("Common/UI_Mic_On"));
        Bind(micView, "_offSprite", SpriteFor("Common/UI_Mic_Off"));
        Bind(micView, "_fill", null);
        Bind(micView, "_passionFill", passionFill);
        Bind(micView, "_value", value);
        var core = CoreBounds("HUD/HUDVoiceBackground");
        var so = new SerializedObject(micView);
        so.FindProperty("_fillMin").floatValue = core.yMin;
        so.FindProperty("_fillMax").floatValue = core.yMax;
        so.ApplyModifiedPropertiesWithoutUndo();
        Record(micView);
        content.gameObject.SetActive(false); Record(content.gameObject);
        BuildGimmick(root);
    }

    private static void Marker(RectTransform rect, float x, float y, float width, float height, float offset)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(x, y);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(0f, offset);
        Record(rect);
    }

    private static void BuildGimmick(GameObject root)
    {
        var safe = Child(root.transform, "UI206GimmickSafeArea");
        Place(safe, 0, 0, 1, 1);
        FitDesignArea(safe);
        var panel = Child(safe, "UI206GimmickPanel");
        Place(panel, 0.32f, 0.16f, 0.36f, 0.26f);
        ArtAt(panel, "Background", 0, 0, 1, 1, "Gimmick/Gimmick_Background", Color.white, false, "Gimmick/Gimmick_Frame");
        ArtAt(panel, "Frame", 0, 0, 1, 1, "Gimmick/Gimmick_Frame", Color.white, false);
        ArtAt(panel, "LeftConditionFrame", 0.08f, 0.13f, 0.24f, 0.07f, "Gimmick/Gimmick_ConditionFrame_L", Color.white, false);
        ArtAt(panel, "RightConditionFrame", 0.68f, 0.13f, 0.24f, 0.07f, "Gimmick/Gimmick_ConditionFrame_R", Color.white, false);
        ArtAt(panel, "Decoration", 0.77f, 0.80f, 0.15f, 0.09f, "Gimmick/Gimmick_Decoration");
        var condition = TextAt(panel, "Condition", "", 88, 0.12f, 0.24f, 0.76f, 0.37f);
        condition.richText = true;
        condition.fontStyle = FontStyles.Bold;
        condition.fontSizeMin = 26f;
        var detail = TextAt(panel, "Details", "", 38, 0.12f, 0.60f, 0.76f, 0.15f, White);
        var progressText = TextAt(panel, "Progress", "", 46, 0.12f, 0.73f, 0.76f, 0.15f, White);
        progressText.fontStyle = FontStyles.Bold;
        var people = new Image[4];
        for (int i = 0; i < people.Length; i++)
            people[i] = ArtAt(panel, "Person" + i, 0.105f + i * 0.048f, 0.063f, 0.046f, 0.12f, "Gimmick/Gimmick_Person");
        var exclamation = ImageAt(panel, "ExclamationGroup", 0.74f, 0.055f, 0.15f, 0.13f, null, Color.clear, false);
        for (int i = 0; i < 3; i++)
            ArtAt(exclamation.transform, "Mark" + i, i / 3f, 0, 0.28f, 1, "Gimmick/Gimmick_Exclamation");
        var check = ArtAt(panel, "Check", 0.31f, 0.24f, 0.38f, 0.46f, "Gimmick/Gimmick_Check",
            new Color(0.42f, 1f, 0.75f));
        var volume = Child(panel, "Volume");
        Place(volume, 0.095f, 0.25f, 0.115f, 0.60f);
        var volumeFrame = ImageAt(volume, "Frame", 0, 0, 1, 0.85f, "Gimmick/Volume_Frame", Color.white, false);
        var volumeTrack = Child(volumeFrame.transform, "Track");
        Place(volumeTrack, 0.12f, 0.055f, 0.76f, 0.89f);
        var volumeFill = ImageAt(volumeTrack, "Fill", 0, 0, 1, 1, "Gimmick/Volume_Fill", Color.white, false);
        volumeFill.type = Image.Type.Filled;
        volumeFill.fillMethod = Image.FillMethod.Vertical;
        volumeFill.fillOrigin = (int)Image.OriginVertical.Bottom;
        volumeFill.fillAmount = 0;
        Record(volumeFill);
        for (int i = 1; i < 6; i++)
            ImageAt(volumeTrack, "Divider" + i, 0, i / 6f - 0.012f, 1, 0.024f, null,
                new Color(0.045f, 0.052f, 0.067f), false);
        var threshold = ArtAt(volumeTrack, "Threshold", 0, 0, 1, 1, "Gimmick/Volume_Threshold");
        var thresholdRect = ArtSlot(threshold);
        thresholdRect.anchorMin = thresholdRect.anchorMax = new Vector2(0.0f, 0.75f);
        thresholdRect.pivot = new Vector2(0.31f, 0.5f);
        thresholdRect.sizeDelta = new Vector2(105f, 23f);
        thresholdRect.anchoredPosition = Vector2.zero;
        Record(thresholdRect);
        var volumeText = TextAt(volume, "Value", "0%", 26, 0, 0.86f, 1, 0.14f);
        var segmentRow = Child(panel, "Segments");
        Place(segmentRow, 0.24f, 0.88f, 0.52f, 0.045f);
        var counts = new Image[10];
        for (int i = 0; i < counts.Length; i++)
            counts[i] = ImageAt(segmentRow, "Count" + i, i * 0.10f, 0, 0.088f, 1,
                "Gimmick/Gimmick_HorizontalSegment", Color.white, false);
        var view = Add<GimmickPanelView>(root);
        Bind(view, "_panel", panel);
        Bind(view, "_conditionText", condition);
        Bind(view, "_stateText", detail);
        Bind(view, "_progressText", progressText);
        Bind(view, "_volumeRoot", volume.gameObject);
        Bind(view, "_volumeFill", volumeFill);
        Bind(view, "_volumeTrack", volumeTrack);
        Bind(view, "_threshold", thresholdRect);
        Bind(view, "_volumeText", volumeText);
        BindArray(view, "_people", people);
        BindArray(view, "_segments", counts);
        Bind(view, "_exclamation", exclamation);
        Bind(view, "_check", check);
        Bind(view, "_checkSlot", ArtSlot(check));
        panel.gameObject.SetActive(false); Record(panel.gameObject);
    }

    private static bool ValidateScene(Scene scene)
    {
        var title = FindOne<TitleScreen>(scene);
        var lobby = FindOne<RoomWaitingScreen>(scene);
        var settings = FindOne<SettingsScreen>(scene);
        var result = FindOne<ResultScreen>(scene);
        var progress = FindOne<StageProgressView>(scene);
        var microphones = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MicrophoneStatusView>(true)).ToArray();
        Require(microphones.Length == 4, "マイク表示が重複または不足");
        var mic = microphones.Single(x => x.name == "Microphone");
        var gimmick = FindOne<GimmickPanelView>(scene);
        var calibration = FindOne<VoiceCalibrationPanel>(scene);
        Ref<Button>(title, "_createButton"); Ref<Button>(title, "_joinButton"); Ref<Button>(title, "_settingsButton");
        Ref<TMP_InputField>(title, "_joinCodeInput"); Ref<GameObject>(title, "_joinPanel"); Ref<Button>(title, "_openJoinButton"); Ref<Button>(title, "_closeJoinButton");
        Ref<Button>(lobby, "_startButton"); Ref<Button>(lobby, "_copyButton"); Ref<Button>(lobby, "_leaveButton");
        Ref<TMP_InputField>(lobby, "_playerNameInput"); Ref<Button>(lobby, "_registerNameButton");
        Ref<Button>(lobby, "_openRulesButton"); Ref<Slider>(lobby, "_sectionSlider");
        Ref<CharacterPreviewView>(lobby, "_characterPreview");
        CheckArray(lobby, "_memberTexts", 4); CheckArray(lobby, "_memberColors", 4); CheckArray(lobby, "_memberRoleTexts", 4);
        ValidateLobbyModals(lobby);
        Ref<Button>(lobby, "_openPersonalButton"); Ref<Button>(lobby, "_closePersonalButton");
        Ref<Slider>(settings, "_thresholdSlider"); Ref<Slider>(settings, "_volumeSlider");
        Ref<RectTransform>(settings, "_micBarFill"); Ref<Button>(settings, "_backButton");
        Ref<TMP_Text>(settings, "_thresholdValue"); Ref<TMP_Text>(settings, "_volumeValue"); Ref<TMP_Text>(settings, "_micValue");
        Ref<Slider>(calibration, "_minSlider"); Ref<Slider>(calibration, "_maxSlider"); Ref<RectTransform>(calibration, "_gaugeFill");
        Ref<TMP_Text>(result, "_styledResultText"); Ref<Button>(result, "_restartButton");
        Ref<Image>(result, "_resultAccent"); Ref<Image>(result, "_resultIcon");
        Ref<Sprite>(result, "_successSprite"); Ref<Sprite>(result, "_failureSprite");
        Ref<Button>(result, "_titleButton"); Ref<Button>(result, "_leaveButton");
        Ref<RectTransform>(progress, "_track"); Ref<RectTransform>(progress, "_teamMarker");
        Ref<RectTransform>(progress, "_enemyMarker"); Ref<RectTransform>(progress, "_enemyIcon"); Ref<RectTransform>(progress, "_teamIcons"); CheckArray(progress, "_segments", 24);
        CheckArray(progress, "_teamMembers", 4);
        foreach (var status in microphones) { Ref<Sprite>(status, "_onSprite"); Ref<Sprite>(status, "_offSprite"); Ref<Image>(status, "_icon"); }
        var passion = Ref<Image>(mic, "_passionFill");
        Require(passion.type == Image.Type.Filled && passion.fillMethod == Image.FillMethod.Vertical &&
            passion.fillOrigin == (int)Image.OriginVertical.Bottom, "パッションゲージが縦型ではありません");
        Ref<RectTransform>(gimmick, "_panel"); Ref<TMP_Text>(gimmick, "_conditionText");
        Ref<TMP_Text>(gimmick, "_progressText"); Ref<RectTransform>(gimmick, "_checkSlot");
        Ref<Image>(gimmick, "_volumeFill"); Ref<RectTransform>(gimmick, "_threshold");
        CheckArray(gimmick, "_people", 4); CheckArray(gimmick, "_segments", 10);
        var previews = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<CharacterPreviewView>(true)).ToArray();
        Require(previews.Length == 2, "主人公プレビューが重複または不足");
        var backdrops = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MenuBackdropView>(true)).ToArray();
        Require(backdrops.Length == 2, "メニュー専用背景が重複または不足");
        foreach (var backdrop in backdrops) { Ref<GameObject>(backdrop, "_corridor"); Ref<RawImage>(backdrop, "_image"); }
        foreach (var preview in previews) { Ref<GameObject>(preview, "_model"); Ref<RuntimeAnimatorController>(preview, "_controller"); CheckArray(preview, "_slots", 4); }
        foreach (var owner in new Component[] { title, lobby, settings, result })
        {
            var screenPanel = Ref<GameObject>(owner, "_panel");
            var aspect = screenPanel.GetComponent<AspectRatioFitter>();
            Require(aspect != null && aspect.enabled && Mathf.Abs(aspect.aspectRatio - 1920f / 1080f) < 0.001f,
                owner.name + ": 16:9基準レイアウトが未設定");
        }
        foreach (var owner in new Component[] { title, lobby, settings, result, progress })
        {
            foreach (var item in owner.GetComponentsInChildren<Transform>(true))
            {
                Require(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject) == 0,
                    "Missing Script: " + item.name);
                var generated = item.Cast<Transform>().Where(x => x.name.StartsWith("UI206", StringComparison.Ordinal));
                Require(generated.GroupBy(x => x.name).All(x => x.Count() == 1), "重複生成: " + item.name);
            }
        }
        FindOne<RunnerNetworkSync>(scene); FindOne<RunnerTrain>(scene); FindOne<ExitPoint>(scene);
        FindOne<VoiceAbilityInput>(scene); FindOne<ChaserMonster>(scene);
        Require(FindOne<ChaserCrisisView>(scene).enabled, "危機演出が無効になっています");
        return true;
    }

    private static void ValidateLobbyModals(RoomWaitingScreen lobby)
    {
        var lobbyRoot = Ref<GameObject>(lobby, "_panel");
        var personal = Ref<GameObject>(lobby, "_personalPanel");
        var rules = Ref<GameObject>(lobby, "_rulePanel");
        var registration = Ref<GameObject>(lobby, "_registrationPanel");
        var calibration = Ref<GameObject>(lobby, "_calibrationPanel");
        var personalCard = personal.transform.Find("Card");
        Require(personal.transform.parent == lobbyRoot.transform && rules.transform.parent == lobbyRoot.transform,
            "ロビーのモーダルが共通Panel直下にありません");
        Require(personalCard != null && registration.transform.parent == personalCard &&
            calibration.transform.parent == personalCard, "名前登録・声量調整が同じ設定カードの子ではありません");
        Require(Ref<TMP_InputField>(lobby, "_playerNameInput").transform.IsChildOf(registration.transform) &&
            Ref<Button>(lobby, "_registerNameButton").transform.IsChildOf(registration.transform),
            "名前登録の入力欄またはボタンが設定カードの外にあります");
        var voice = calibration.GetComponent<VoiceCalibrationPanel>();
        Require(voice != null && Ref<Slider>(voice, "_minSlider").transform.IsChildOf(calibration.transform) &&
            Ref<Slider>(voice, "_maxSlider").transform.IsChildOf(calibration.transform) &&
            Ref<RectTransform>(voice, "_gaugeFill").IsChildOf(calibration.transform),
            "声量設定のスライダーまたはゲージが設定カードの外にあります");
        Require(Ref<Button>(lobby, "_closePersonalButton").transform.IsChildOf(personalCard),
            "名前・マイク設定の閉じるボタンがカードの外にあります");
        foreach (string field in new[] { "_modeButton", "_difficultyButton", "_callModeButton", "_closeRulesButton" })
            Require(Ref<Button>(lobby, field).transform.IsChildOf(rules.transform), "ルール設定の参照が不正: " + field);
        Require(Ref<Slider>(lobby, "_sectionSlider").transform.IsChildOf(rules.transform),
            "区間数の設定がルールパネルの外にあります");
        foreach (var modal in new[] { personal, rules })
        {
            Require(modal.GetComponentsInChildren<Canvas>(true).Length == 0,
                "モーダル内の子Canvasが描画順を上書きしています: " + modal.name);
            var scrim = modal.transform.Find("UI206ModalScrim");
            Require(scrim != null && scrim.GetComponent<Image>() != null && scrim.GetComponent<Image>().raycastTarget,
                "モーダルの入力遮断用背景が不足: " + modal.name);
            var card = modal.transform.Find("Card");
            Require(card != null && card.GetComponent<UnityEngine.UI.Outline>() != null,
                "設定カードの細枠が不足: " + modal.name);
        }
        var group = personal.GetComponent<CanvasGroup>();
        Require(personal.activeSelf && registration.activeSelf && calibration.activeSelf &&
            group != null && group.alpha == 0f && !group.interactable && !group.blocksRaycasts && !group.ignoreParentGroups &&
            !rules.activeSelf, "非表示時の声量初期化・入力制御の設定が不正です");
        foreach (string field in new[] { "_copyButton", "_leaveButton", "_startButton", "_openRulesButton", "_openPersonalButton" })
        {
            var button = Ref<Button>(lobby, field);
            Require(button.GetComponent<CanvasGroup>() != null, "背面のボタンを無効化できません: " + field);
        }
    }

    private static void CheckArray(Component owner, string field, int length)
    {
        var prop = new SerializedObject(owner).FindProperty(field);
        Require(prop != null && prop.isArray && prop.arraySize == length, owner.name + ": " + field + " の要素数が不正");
        for (int i = 0; i < length; i++)
            Require(prop.GetArrayElementAtIndex(i).objectReferenceValue != null, owner.name + ": " + field + "[" + i + "] が未設定");
    }
}
