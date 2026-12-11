using System;
using System.Collections.Generic;
using System.Linq;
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
        foreach (string key in RequiredSprites) SpriteFor(key);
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

    private static T FindOne<T>(Scene scene) where T : Component
    {
        var values = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<T>(true)).ToArray();
        Require(values.Length == 1, scene.path + ": " + typeof(T).Name + " が " + values.Length + " 個あります");
        return values[0];
    }

    private static void BuildScene(Scene scene)
    {
        BuildTitle(FindOne<TitleScreen>(scene));
        BuildLobby(FindOne<RoomWaitingScreen>(scene));
        BuildSettings(FindOne<SettingsScreen>(scene));
        BuildHUD(FindOne<ChaserDistanceView>(scene).GetComponentInParent<Canvas>(true).gameObject);
        BuildResult(FindOne<ResultScreen>(scene));
        // ロビーの声量調整・名前登録は現在シーン側の追加オブジェクト。
        BuildCalibration(FindOne<VoiceCalibrationPanel>(scene));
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
        Paint(panel.GetComponent<Image>(), null, color, false, true);
        return rect;
    }

    private static void ButtonStyle(Button button, string sprite, string label = null, bool preserve = false)
    {
        if (button == null) return;
        var img = button.targetGraphic as Image ?? button.GetComponent<Image>();
        Require(img != null, button.name + ": ボタン画像がありません");
        Paint(img, sprite, Color.white, preserve, true);
        button.targetGraphic = img;
        button.transition = Selectable.Transition.ColorTint;
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = Cyan;
        colors.pressedColor = new Color(0.46f, 0.73f, 0.82f);
        colors.selectedColor = Cyan;
        colors.disabledColor = new Color(0.48f, 0.48f, 0.48f, 0.65f);
        button.colors = colors;
        if (sprite == "Title/TitleMenuNormal")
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
            Format(text, 40, White, TextAlignmentOptions.Center);
        }
        var legacy = button.GetComponentInChildren<Text>(true);
        if (legacy != null && label != null) { legacy.text = label; legacy.color = White; Record(legacy); }
        Record(button);
    }

    private static void InputStyle(TMP_InputField input)
    {
        if (input == null) return;
        Paint(input.targetGraphic as Image, null, Track, false, true);
        Format(input.textComponent, 30, White, TextAlignmentOptions.Left);
        Format(input.placeholder as TMP_Text, 26, new Color(0.70f, 0.78f, 0.84f), TextAlignmentOptions.Left);
        Record(input);
    }

    private static void SliderStyle(Slider slider)
    {
        if (slider == null) return;
        if (slider.handleRect != null)
        {
            var img = slider.handleRect.GetComponent<Image>();
            Paint(img, "Settings/SettingsSliderHandle", Color.white, true, true);
            // スライダー自身が移動アンカーを制御するため、アンカーは変更しない。
            var handle = slider.handleRect;
            var size = handle.sizeDelta;
            size.x = 28f;
            handle.sizeDelta = size;
            Record(handle);
        }
        if (slider.fillRect != null) Paint(slider.fillRect.GetComponent<Image>(), null, Cyan, false, false);
        var background = slider.transform.Find("Background") ?? slider.transform.Find("Track");
        if (background != null) Paint(background.GetComponent<Image>(), null, Track, false, true);
        Record(slider);
    }

    private static CharacterPreviewView Preview(Transform panel, bool title)
    {
        var root = Child(panel, "UI206CharacterPreview");
        Place(root, title ? 0.43f : 0.05f, title ? 0.25f : 0.16f, title ? 0.55f : 0.90f, title ? 0.65f : 0.40f);
        var view = Add<CharacterPreviewView>(root.gameObject);
        var slots = new RawImage[4];
        for (int i = 0; i < slots.Length; i++)
        {
            var frame = Child(root, "Slot" + i);
            Place(frame, i * 0.25f + 0.008f, 0, 0.234f, 1);
            var rect = Child(frame, "Viewport");
            Place(rect, 0, 0, 1, 1);
            slots[i] = Add<RawImage>(rect.gameObject);
            slots[i].raycastTarget = false;
            slots[i].color = Color.white;
            // RenderTextureは実行中だけ作る。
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
        so.FindProperty("_running").boolValue = title;
        so.ApplyModifiedPropertiesWithoutUndo();
        Record(view);
        return view;
    }

    private static void BuildTitle(TitleScreen screen)
    {
        var panel = Panel(screen, new Color(0.025f, 0.045f, 0.075f, 0.28f));
        var online = Ref<GameObject>(screen, "_onlineControls");
        Place(Rect(online), 0, 0, 1, 1);
        var plate = ImageAt(panel, "UI206TitlePlate", -0.045f, -0.18f, 0.73f, 1.36f, "Title/TitlePanel", Color.white, false);
        plate.transform.SetAsFirstSibling();
        var title = panel.Find("GameTitle")?.GetComponent<TMP_Text>();
        if (title != null)
        {
            TextLayout(title, 0.035f, 0.09f, 0.40f, 0.20f, 96, TextAlignmentOptions.Left);
            title.fontStyle = FontStyles.Bold | FontStyles.Italic;
            Record(title);
        }
        var create = Ref<Button>(screen, "_createButton");
        Place(create, 0.065f, 0.36f, 0.29f, 0.085f);
        ButtonStyle(create, "Title/TitleMenuNormal", "ルーム作成");
        var input = Ref<TMP_InputField>(screen, "_joinCodeInput");
        Place(input, 0.065f, 0.465f, 0.26f, 0.062f);
        InputStyle(input);
        var join = Ref<Button>(screen, "_joinButton");
        Place(join, 0.065f, 0.55f, 0.29f, 0.085f);
        ButtonStyle(join, "Title/TitleMenuNormal", "ルーム参加");
        var settings = Ref<Button>(screen, "_settingsButton");
        Place(settings, 0.065f, 0.66f, 0.29f, 0.085f);
        ButtonStyle(settings, "Title/TitleMenuNormal", "設定");
        TextLayout(Ref<TMP_Text>(screen, "_statusText"), 0.11f, 0.80f, 0.27f, 0.14f, 26, TextAlignmentOptions.Left);
        Preview(panel, true);
        BuildMenuMic(panel, 0.025f, 0.88f);
    }

    private static void BuildLobby(RoomWaitingScreen screen)
    {
        var panel = Panel(screen, new Color(0.035f, 0.065f, 0.11f, 0.83f));
        var heading = panel.Find("Heading")?.GetComponent<TMP_Text>();
        TextLayout(heading, 0.035f, 0.035f, 0.26f, 0.09f, 68, TextAlignmentOptions.Left);
        if (heading != null) { heading.text = "LOBBY"; heading.fontStyle = FontStyles.Bold | FontStyles.Italic; Record(heading); }
        ImageAt(panel, "UI206LobbyLine", 0.035f, 0.125f, 0.24f, 0.006f, null, Cyan, false);
        BuildMenuMic(panel, 0.005f, 0.875f);
        TextLayout(Ref<TMP_Text>(screen, "_roomCodeText"), 0.64f, 0.035f, 0.25f, 0.07f, 36);
        var copy = Ref<Button>(screen, "_copyButton");
        Place(copy, 0.895f, 0.035f, 0.045f, 0.07f);
        ButtonStyle(copy, "Lobby/LobbyCopyIcon", "", true);
        var leave = Ref<Button>(screen, "_leaveButton");
        Place(leave, 0.945f, 0.035f, 0.045f, 0.07f);
        ButtonStyle(leave, "Lobby/LobbyExitIcon", "", true);
        TextLayout(Ref<TMP_Text>(screen, "_countText"), 0.42f, 0.10f, 0.22f, 0.055f, 34);
        ImageAt(panel, "UI206PlayerIcon", 0.37f, 0.10f, 0.045f, 0.055f, "Lobby/LobbyPlayerIcon");
        var preview = Preview(panel, false);
        Bind(screen, "_characterPreview", preview);
        var names = new TMP_Text[4];
        var plates = new Image[4];
        for (int i = 0; i < 4; i++)
        {
            // 旧オブジェクトを削除せず、新しい表示だけに参照を付け替える。
            var oldName = panel.Find("Member" + (i + 1));
            var oldColor = panel.Find("Color" + (i + 1));
            if (oldName != null) { oldName.gameObject.SetActive(false); Record(oldName.gameObject); }
            if (oldColor != null) { oldColor.gameObject.SetActive(false); Record(oldColor.gameObject); }
            plates[i] = ImageAt(panel, "UI206Member" + i, 0.055f + 0.225f * i, 0.56f, 0.215f, 0.077f,
                "Lobby/LobbyNamePlate", Color.gray, false);
            names[i] = TextAt(plates[i].transform, "Name", "参加待ち", 30, 0.04f, 0.06f, 0.92f, 0.88f);
        }
        BindArray(screen, "_memberTexts", names);
        BindArray(screen, "_memberColors", plates);
        var start = Ref<Button>(screen, "_startButton");
        Place(start, 0.76f, 0.86f, 0.22f, 0.10f);
        ButtonStyle(start, "Lobby/LobbyStartButton", "START");
        ImageAt(start.transform, "UI206StartArrow", 0.79f, 0.18f, 0.16f, 0.64f, "Lobby/LobbyStartArrow");
        var rules = Ref<Button>(screen, "_openRulesButton");
        Place(rules, 0.085f, 0.87f, 0.17f, 0.075f);
        ButtonStyle(rules, "Title/TitleMenuNormal", "ルール設定");
        TextLayout(Ref<TMP_Text>(screen, "_statusText"), 0.27f, 0.87f, 0.45f, 0.10f, 24);
        var registration = panel.Find("PlayerNameRegistration") as RectTransform;
        if (registration != null)
        {
            Place(registration, 0.04f, 0.65f, 0.43f, 0.19f);
            Paint(registration.GetComponent<Image>(), null, Dark, false, false);
            var nameInput = Ref<TMP_InputField>(screen, "_playerNameInput");
            Place(nameInput, 0.04f, 0.30f, 0.65f, 0.34f);
            InputStyle(nameInput);
            var register = Ref<Button>(screen, "_registerNameButton");
            Place(register, 0.71f, 0.30f, 0.25f, 0.34f);
            ButtonStyle(register, "Title/TitleMenuNormal", "登録");
            TextLayout(Ref<TMP_Text>(screen, "_playerNameStatus"), 0.04f, 0.68f, 0.92f, 0.28f, 24, TextAlignmentOptions.Left);
            TextLayout(registration.Find("Label")?.GetComponent<TMP_Text>(), 0.04f, 0.04f, 0.92f, 0.23f, 26, TextAlignmentOptions.Left);
        }
        var rulePanel = Ref<GameObject>(screen, "_rulePanel");
        Place(Rect(rulePanel), 0.21f, 0.15f, 0.58f, 0.70f);
        Paint(rulePanel.GetComponent<Image>(), null, Dark, false, true);
        // 既存のルール設定UIを最前面にするため独立Canvasを利用する。
        var canvas = Add<Canvas>(rulePanel);
        canvas.overrideSorting = true;
        canvas.sortingOrder = 35;
        Add<GraphicRaycaster>(rulePanel);
        Record(canvas);
        TextLayout(rulePanel.transform.Find("Heading")?.GetComponent<TMP_Text>(), 0.06f, 0.04f, 0.88f, 0.11f, 48);
        var mode = Ref<Button>(screen, "_modeButton");
        var difficulty = Ref<Button>(screen, "_difficultyButton");
        var call = Ref<Button>(screen, "_callModeButton");
        var close = Ref<Button>(screen, "_closeRulesButton");
        Place(mode, 0.10f, 0.18f, 0.80f, 0.12f); ButtonStyle(mode, "Title/TitleMenuNormal");
        Place(difficulty, 0.10f, 0.32f, 0.80f, 0.12f); ButtonStyle(difficulty, "Title/TitleMenuNormal");
        Place(call, 0.10f, 0.46f, 0.80f, 0.12f); ButtonStyle(call, "Title/TitleMenuNormal");
        TextLayout(Ref<TMP_Text>(screen, "_sectionText"), 0.10f, 0.60f, 0.28f, 0.10f, 32);
        var slider = Ref<Slider>(screen, "_sectionSlider");
        Place(slider, 0.40f, 0.60f, 0.49f, 0.10f); SliderStyle(slider);
        TextLayout(Ref<TMP_Text>(screen, "_ruleStatus"), 0.10f, 0.72f, 0.80f, 0.10f, 24);
        Place(close, 0.35f, 0.84f, 0.30f, 0.11f); ButtonStyle(close, "Title/TitleMenuNormal", "閉じる");
    }

    private static void BuildCalibration(VoiceCalibrationPanel panel)
    {
        Place(panel, 0.50f, 0.65f, 0.46f, 0.19f);
        Paint(panel.GetComponent<Image>(), null, Dark, false, false);
        var min = Ref<Slider>(panel, "_minSlider");
        var max = Ref<Slider>(panel, "_maxSlider");
        Place(min, 0.22f, 0.06f, 0.72f, 0.19f); SliderStyle(min);
        Place(max, 0.22f, 0.30f, 0.72f, 0.19f); SliderStyle(max);
        var fill = Ref<RectTransform>(panel, "_gaugeFill");
        var track = (RectTransform)fill.parent;
        Place(track, 0.05f, 0.54f, 0.90f, 0.17f);
        Paint(track.GetComponent<Image>(), "Settings/SettingsVoiceTestFrame", Color.white, false, false);
        Paint(fill.GetComponent<Image>(), "HUD/HUDVoiceFill", Color.white, false, false);
        TextLayout(Ref<TMP_Text>(panel, "_valueText"), 0.05f, 0.72f, 0.90f, 0.25f, 23);
        // 同名の旧ラベルも重複しないように配置する。
        var labels = panel.transform.Cast<Transform>().Where(t => t.name == "Label")
            .Select(t => t.GetComponent<TMP_Text>()).Where(t => t != null).ToArray();
        foreach (var label in labels)
        {
            if (label == Ref<TMP_Text>(panel, "_valueText")) continue;
            string text = label.text ?? "";
            if (text.Contains("最大") || text.Contains("100%")) TextLayout(label, 0.03f, 0.29f, 0.18f, 0.20f, 24);
            else if (text.Contains("最小") || text.Contains("0%")) TextLayout(label, 0.03f, 0.05f, 0.18f, 0.20f, 24);
            else { label.gameObject.SetActive(false); Record(label.gameObject); }
        }
    }

    private static void BuildSettings(SettingsScreen screen)
    {
        var panel = Panel(screen, Dark);
        var heading = panel.Find("Heading")?.GetComponent<TMP_Text>();
        TextLayout(heading, 0.045f, 0.055f, 0.40f, 0.11f, 76, TextAlignmentOptions.Left);
        if (heading != null) { heading.text = "SETTINGS"; heading.fontStyle = FontStyles.Italic; Record(heading); }
        ImageAt(panel, "UI206SettingsLine", 0.045f, 0.17f, 0.28f, 0.006f, null, Cyan, false);
        BuildMenuMic(panel, 0.025f, 0.875f);
        ImageAt(panel, "UI206SettingsDivider", 0.50f, 0.22f, 0.002f, 0.57f, null, Cyan, false);
        TextAt(panel, "UI206MicHeading", "MIC / マイク設定", 46, 0.06f, 0.20f, 0.40f, 0.09f, Cyan, TextAlignmentOptions.Left);
        TextAt(panel, "UI206SoundHeading", "SOUND / サウンド設定", 46, 0.55f, 0.20f, 0.40f, 0.09f, Cyan, TextAlignmentOptions.Left);
        TextLayout(panel.Find("ThresholdLabel")?.GetComponent<TMP_Text>(), 0.07f, 0.33f, 0.37f, 0.07f, 32, TextAlignmentOptions.Left);
        var threshold = Ref<Slider>(screen, "_thresholdSlider");
        Place(threshold, 0.07f, 0.42f, 0.36f, 0.06f); SliderStyle(threshold);
        TextLayout(panel.Find("MicLabel")?.GetComponent<TMP_Text>(), 0.07f, 0.55f, 0.37f, 0.07f, 32, TextAlignmentOptions.Left);
        var fill = Ref<RectTransform>(screen, "_micBarFill");
        var track = (RectTransform)fill.parent;
        Place(track, 0.07f, 0.64f, 0.36f, 0.075f);
        Paint(track.GetComponent<Image>(), "Settings/SettingsVoiceTestFrame", Color.white, false, false);
        Paint(fill.GetComponent<Image>(), "HUD/HUDVoiceFill", Color.white, false, false);
        TextLayout(panel.Find("VolumeLabel")?.GetComponent<TMP_Text>(), 0.56f, 0.33f, 0.37f, 0.07f, 32, TextAlignmentOptions.Left);
        var volume = Ref<Slider>(screen, "_volumeSlider");
        Place(volume, 0.56f, 0.42f, 0.36f, 0.06f); SliderStyle(volume);
        var back = Ref<Button>(screen, "_backButton");
        Place(back, 0.80f, 0.82f, 0.17f, 0.13f);
        ButtonStyle(back, "Settings/SettingsBackButton", "戻る", true);
    }

    private static void BuildMenuMic(Transform panel, float x, float y)
    {
        var icon = ImageAt(panel, "UI206MicStatus", x, y, 0.075f, 0.11f, "Common/UI_Mic_Off");
        var view = Add<MicrophoneStatusView>(icon.gameObject);
        Bind(view, "_icon", icon);
        Bind(view, "_onSprite", SpriteFor("Common/UI_Mic_On"));
        Bind(view, "_offSprite", SpriteFor("Common/UI_Mic_Off"));
    }

    private static void BuildResult(ResultScreen screen)
    {
        var panel = Panel(screen, new Color(0.035f, 0.065f, 0.10f, 0.91f));
        var old = Ref<Text>(screen, "_resultText", false);
        if (old != null) { old.enabled = false; Record(old); }
        TextAt(panel, "UI206ResultHeading", "RESULT", 64, 0.20f, 0.12f, 0.60f, 0.14f, Cyan);
        var result = TextAt(panel, "UI206ResultText", "脱出結果", 100, 0.17f, 0.29f, 0.66f, 0.19f);
        Bind(screen, "_styledResultText", result);
        var restart = Ref<Button>(screen, "_restartButton");
        var title = Ref<Button>(screen, "_titleButton");
        var leave = Ref<Button>(screen, "_leaveButton");
        Place(restart, 0.15f, 0.59f, 0.22f, 0.09f); ButtonStyle(restart, "Title/TitleMenuNormal", "リトライ");
        Place(title, 0.39f, 0.59f, 0.22f, 0.09f); ButtonStyle(title, "Title/TitleMenuNormal", "ロビーに戻る");
        Place(Rect(Ref<GameObject>(screen, "_onlineControls")), 0, 0, 1, 1);
        Place(leave, 0.63f, 0.59f, 0.22f, 0.09f); ButtonStyle(leave, "Title/TitleMenuNormal", "退出");
        TextLayout(Ref<TMP_Text>(screen, "_statusText"), 0.17f, 0.75f, 0.66f, 0.14f, 30);
    }

    private static void BuildHUD(GameObject root)
    {
        var old = root.GetComponentInChildren<ChaserDistanceView>(true);
        Require(old != null, "HUDの既存距離表示が見つかりません");
        CanvasSetup(root.GetComponent<Canvas>());
        // #159の危機演出は既存コンポーネントを維持する。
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
        var track = Child(content, "ProgressTrack");
        Place(track, 0.20f, 0.10f, 0.60f, 0.018f);
        var segments = new Image[24];
        for (int i = 0; i < segments.Length; i++)
            segments[i] = ImageAt(track, "Segment" + i, (i + 0.5f) / 24f - 0.043f, -0.8f, 0.086f, 2.6f, "HUD/HUDProgressSegment", Color.white, false);
        var team = Child(track, "TeamMarker");
        Marker(team, 0, 1f, 168, 60, 9);
        var teamIcons = new Image[4];
        for (int i = 0; i < 4; i++)
            teamIcons[i] = ImageAt(team, "Member" + i, i * 0.25f, 0, 0.24f, 0.62f, "Gimmick/Gimmick_Person");
        ImageAt(team, "Leader", 0.26f, 0.49f, 0.48f, 0.73f, "HUD/HUDLeaderMarker");
        var enemy = Child(track, "EnemyMarker");
        Marker(enemy, 0, 0, 142, 135, -49);
        ImageAt(enemy, "Icon", 0.17f, -0.13f, 0.66f, 0.85f, "HUD/HUDEnemyMarker");
        var enemyText = TextAt(enemy, "Distance", "", 30, 0, 0.72f, 1, 0.28f, new Color(1f, 0.40f, 0.44f));
        var goal = Child(track, "GoalMarker");
        Marker(goal, 1f, 0, 152, 135, -49);
        ImageAt(goal, "Icon", 0.18f, -0.13f, 0.64f, 0.85f, "HUD/HUDGoalIcon");
        var goalText = TextAt(goal, "Distance", "", 30, 0, 0.72f, 1, 0.28f);
        var warning = ImageAt(content, "Warning", 0.92f, 0.87f, 0.06f, 0.10f,
            "HUD/HUDTeamMarker", Color.white);
        var progress = Add<StageProgressView>(root);
        Bind(progress, "_content", content.gameObject);
        Bind(progress, "_track", track);
        BindArray(progress, "_segments", segments);
        Bind(progress, "_teamMarker", team);
        BindArray(progress, "_teamMembers", teamIcons);
        Bind(progress, "_enemyMarker", enemy);
        Bind(progress, "_enemyText", enemyText);
        Bind(progress, "_goalText", goalText);
        Bind(progress, "_warning", warning);
        var mic = Child(content, "Microphone");
        Place(mic, 0.025f, 0.90f, 0.24f, 0.065f);
        var icon = ImageAt(mic, "Icon", 0, 0, 0.13f, 1, "Common/UI_Mic_Off");
        var gauge = ImageAt(mic, "Gauge", 0.16f, 0.21f, 0.62f, 0.58f, "HUD/HUDVoiceBackground", Color.white, false);
        var fill = ImageAt(gauge.transform, "Fill", 0, 0, 0, 1, "HUD/HUDVoiceFill", Color.white, false);
        var value = TextAt(mic, "Value", "OFF", 28, 0.80f, 0, 0.20f, 1);
        var micView = Add<MicrophoneStatusView>(mic.gameObject);
        Bind(micView, "_icon", icon);
        Bind(micView, "_onSprite", SpriteFor("Common/UI_Mic_On"));
        Bind(micView, "_offSprite", SpriteFor("Common/UI_Mic_Off"));
        Bind(micView, "_fill", Rect(fill));
        Bind(micView, "_value", value);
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
        var panel = Child(root.transform, "UI206GimmickPanel");
        Place(panel, 0.34f, 0.18f, 0.45f, 0.29f);
        ImageAt(panel, "Background", 0, 0, 1, 1, "Gimmick/Gimmick_Background", Color.white, false);
        ImageAt(panel, "Frame", 0, 0, 1, 1, "Gimmick/Gimmick_Frame", Color.white, false);
        ImageAt(panel, "LeftConditionFrame", 0.10f, 0.10f, 0.22f, 0.15f, "Gimmick/Gimmick_ConditionFrame_L", Color.white, false);
        ImageAt(panel, "RightConditionFrame", 0.70f, 0.10f, 0.22f, 0.15f, "Gimmick/Gimmick_ConditionFrame_R", Color.white, false);
        ImageAt(panel, "Decoration", 0.75f, 0.73f, 0.16f, 0.12f, "Gimmick/Gimmick_Decoration");
        var condition = TextAt(panel, "Condition", "", 62, 0.24f, 0.28f, 0.65f, 0.48f);
        condition.richText = true;
        condition.fontSizeMin = 14f;
        var state = TextAt(panel, "State", "", 24, 0.34f, 0.11f, 0.32f, 0.13f, Cyan);
        var people = new Image[4];
        for (int i = 0; i < people.Length; i++)
            people[i] = ImageAt(panel, "Person" + i, 0.11f + i * 0.044f, 0.10f, 0.040f, 0.11f, "Gimmick/Gimmick_Person");
        var exclamation = ImageAt(panel, "Exclamation", 0.77f, 0.10f, 0.038f, 0.11f, "Gimmick/Gimmick_Exclamation");
        ImageAt(exclamation.transform, "Second", 1.1f, 0, 1, 1, "Gimmick/Gimmick_Exclamation");
        ImageAt(exclamation.transform, "Third", 2.2f, 0, 1, 1, "Gimmick/Gimmick_Exclamation");
        var check = ImageAt(panel, "Check", 0.36f, 0.27f, 0.28f, 0.43f, "Gimmick/Gimmick_Check",
            new Color(0.42f, 1f, 0.75f));
        var volume = Child(panel, "Volume");
        Place(volume, 0.09f, 0.26f, 0.12f, 0.58f);
        var volumeFrame = ImageAt(volume, "Frame", 0, 0, 1, 0.84f, "Gimmick/Volume_Frame", Color.white, false);
        var volumeTrack = Child(volumeFrame.transform, "Track");
        Place(volumeTrack, 0.14f, 0.06f, 0.72f, 0.88f);
        var volumeFill = ImageAt(volumeTrack, "Fill", 0, 0, 1, 1, "Gimmick/Volume_Fill", Color.white, false);
        volumeFill.type = Image.Type.Filled;
        volumeFill.fillMethod = Image.FillMethod.Vertical;
        volumeFill.fillOrigin = (int)Image.OriginVertical.Bottom;
        volumeFill.fillAmount = 0;
        Record(volumeFill);
        for (int i = 1; i < 6; i++)
            ImageAt(volumeTrack, "Divider" + i, 0, i / 6f - 0.007f, 1, 0.014f, null,
                new Color(0.06f, 0.07f, 0.09f), false);
        var threshold = ImageAt(volumeTrack, "Threshold", 0, 0, 1, 0.05f, "Gimmick/Volume_Threshold");
        var thresholdRect = Rect(threshold);
        thresholdRect.anchorMin = thresholdRect.anchorMax = new Vector2(0.5f, 0.75f);
        thresholdRect.sizeDelta = new Vector2(62f, 18f);
        thresholdRect.anchoredPosition = Vector2.zero;
        Record(thresholdRect);
        var volumeText = TextAt(volume, "Value", "0%", 24, 0, 0.84f, 1, 0.16f);
        var counts = new Image[10];
        for (int i = 0; i < counts.Length; i++)
            counts[i] = ImageAt(panel, "Count" + i, 0.25f + i * 0.049f, 0.77f, 0.045f, 0.055f,
                "Gimmick/Gimmick_HorizontalSegment", Color.white, false);
        var view = Add<GimmickPanelView>(root);
        Bind(view, "_panel", panel);
        Bind(view, "_conditionText", condition);
        Bind(view, "_stateText", state);
        Bind(view, "_volumeRoot", volume.gameObject);
        Bind(view, "_volumeFill", volumeFill);
        Bind(view, "_volumeTrack", volumeTrack);
        Bind(view, "_threshold", thresholdRect);
        Bind(view, "_volumeText", volumeText);
        BindArray(view, "_people", people);
        BindArray(view, "_segments", counts);
        Bind(view, "_exclamation", exclamation);
        Bind(view, "_check", check);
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
        Ref<TMP_InputField>(title, "_joinCodeInput");
        Ref<Button>(lobby, "_startButton"); Ref<Button>(lobby, "_copyButton"); Ref<Button>(lobby, "_leaveButton");
        Ref<TMP_InputField>(lobby, "_playerNameInput"); Ref<Button>(lobby, "_registerNameButton");
        Ref<Button>(lobby, "_openRulesButton"); Ref<Slider>(lobby, "_sectionSlider");
        Ref<CharacterPreviewView>(lobby, "_characterPreview");
        CheckArray(lobby, "_memberTexts", 4); CheckArray(lobby, "_memberColors", 4);
        Ref<Slider>(settings, "_thresholdSlider"); Ref<Slider>(settings, "_volumeSlider");
        Ref<RectTransform>(settings, "_micBarFill"); Ref<Button>(settings, "_backButton");
        Ref<Slider>(calibration, "_minSlider"); Ref<Slider>(calibration, "_maxSlider"); Ref<RectTransform>(calibration, "_gaugeFill");
        Ref<TMP_Text>(result, "_styledResultText"); Ref<Button>(result, "_restartButton");
        Ref<Button>(result, "_titleButton"); Ref<Button>(result, "_leaveButton");
        Ref<RectTransform>(progress, "_track"); Ref<RectTransform>(progress, "_teamMarker");
        Ref<RectTransform>(progress, "_enemyMarker"); CheckArray(progress, "_segments", 24);
        CheckArray(progress, "_teamMembers", 4);
        foreach (var status in microphones) { Ref<Sprite>(status, "_onSprite"); Ref<Sprite>(status, "_offSprite"); Ref<Image>(status, "_icon"); }
        Ref<RectTransform>(mic, "_fill");
        Ref<RectTransform>(gimmick, "_panel"); Ref<TMP_Text>(gimmick, "_conditionText");
        Ref<Image>(gimmick, "_volumeFill"); Ref<RectTransform>(gimmick, "_threshold");
        CheckArray(gimmick, "_people", 4); CheckArray(gimmick, "_segments", 10);
        var previews = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<CharacterPreviewView>(true)).ToArray();
        Require(previews.Length == 2, "主人公プレビューが重複または不足");
        foreach (var preview in previews) { Ref<GameObject>(preview, "_model"); Ref<RuntimeAnimatorController>(preview, "_controller"); CheckArray(preview, "_slots", 4); }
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

    private static void CheckArray(Component owner, string field, int length)
    {
        var prop = new SerializedObject(owner).FindProperty(field);
        Require(prop != null && prop.isArray && prop.arraySize == length, owner.name + ": " + field + " の要素数が不正");
        for (int i = 0; i < length; i++)
            Require(prop.GetArrayElementAtIndex(i).objectReferenceValue != null, owner.name + ": " + field + "[" + i + "] が未設定");
    }
}
