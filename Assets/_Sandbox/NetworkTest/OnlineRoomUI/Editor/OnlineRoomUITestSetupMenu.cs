using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>作業者のメニュー操作で仮UIプレハブと独立した通信検証シーンを設定する。</summary>
internal static class OnlineRoomUITestSetupMenu
{
    private const string MenuPath = "Tools/P2Hacks/Setup Online Room UI";
    private const string SourcePath = "Assets/_Sandbox/NetworkTest/GameSync/GameSync.unity";
    private const string ScenePath = "Assets/_Sandbox/NetworkTest/OnlineRoomUI/OnlineRoomUI.unity";
    private const string UiPath = "Assets/_Project/Prefabs/UI/";
    private const string TitlePath = UiPath + "TitleScreen.prefab";
    private const string ResultPath = UiPath + "ResultScreen.prefab";
    private const string SettingsPath = UiPath + "SettingsScreen.prefab";
    private const string WaitingPath = UiPath + "RoomWaitingScreen.prefab";

    [MenuItem(MenuPath, true)]
    private static bool CanSetup() =>
        !EditorApplication.isPlayingOrWillChangePlaymode && PrefabStageUtility.GetCurrentPrefabStage() == null;

    [MenuItem(MenuPath)]
    private static void Setup()
    {
        if (!CanSetup() || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
        {
            if (SceneManager.GetActiveScene().path != ScenePath)
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log("[オンラインUI] 作成済みの検証シーンを開きました。上書きはしません。");
            return;
        }
        if (File.Exists(ScenePath))
        {
            Debug.LogError("[オンラインUI] 保存先に未インポートのシーンがあります。");
            return;
        }

        bool openedSource = false;
        bool saved = false;
        try
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourcePath) == null)
                throw new InvalidOperationException("GameSync.unity がありません。");

            var titlePrefab = RequirePrefab<TitleScreen>(TitlePath);
            RequirePrefab<ResultScreen>(ResultPath);
            RequirePrefab<SettingsScreen>(SettingsPath);
            TMP_FontAsset font = titlePrefab.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Select(label => label.font).FirstOrDefault(asset => asset != null);
            if (font == null) throw new InvalidOperationException("既存タイトルのTMPフォントがありません。");

            Scene scene = EditorSceneManager.OpenScene(SourcePath, OpenSceneMode.Single);
            openedSource = true;
            RunnerNetworkSync network = FindSingle<RunnerNetworkSync>(scene);
            RelaySessionController session = FindSingle<RelaySessionController>(scene);
            RunnerGameSync game = FindSingle<RunnerGameSync>(scene);
            RunnerVoiceSync voiceSync = FindSingle<RunnerVoiceSync>(scene);
            GameFlow flow = FindSingle<GameFlow>(scene);
            VoiceAbilityInput voiceInput = GetRef<VoiceAbilityInput>(voiceSync, "_voiceInput");
            RunnerSyncTestView runnerView = FindSingle<RunnerSyncTestView>(scene);
            VoiceSyncTestDriver voiceView = FindSingle<VoiceSyncTestDriver>(scene);
            GameSyncTestDriver gameView = FindSingle<GameSyncTestDriver>(scene);
            if (FindAll<OnlineRoomUI>(scene).Length != 0 || FindAll<TitleScreen>(scene).Length != 0 ||
                FindAll<ResultScreen>(scene).Length != 0 || FindAll<SettingsScreen>(scene).Length != 0 ||
                FindAll<RoomWaitingScreen>(scene).Length != 0)
                throw new InvalidOperationException("元シーンに既に画面が配置されています。");

            // 保存先の既存シーンは変更しない。プレハブの更新はこのメニュー操作時だけ行う。
            PrepareTitle(font);
            PrepareResult(font);
            PrepareWaiting(font);

            // RunnerSyncTestViewは無効でもAwakeでCanvasを生成するため、
            // 複製先シーンから検証用コンポーネントだけを外す。元シーン・スクリプトは削除しない。
            UnityEngine.Object.DestroyImmediate(runnerView);
            voiceView.enabled = false;
            gameView.enabled = false;

            TitleScreen title = Instantiate<TitleScreen>(TitlePath, scene);
            RoomWaitingScreen waiting = Instantiate<RoomWaitingScreen>(WaitingPath, scene);
            ResultScreen result = Instantiate<ResultScreen>(ResultPath, scene);
            SettingsScreen settings = Instantiate<SettingsScreen>(SettingsPath, scene);

            Bind(title, ("_gameFlow", flow), ("_settingsScreen", settings));
            Bind(result, ("_gameFlow", flow));
            Bind(settings, ("_voiceInput", voiceInput));
            var flowProperties = new SerializedObject(flow);
            RequireProperty(flowProperties, "_requireStart").boolValue = true;
            flowProperties.ApplyModifiedPropertiesWithoutUndo();

            SetScenePanelActive(waiting, false);
            SetScenePanelActive(result, false);
            SetScenePanelActive(settings, false);

            var online = network.gameObject.AddComponent<OnlineRoomUI>();
            Bind(online, ("_session", session), ("_network", network), ("_game", game),
                ("_title", title), ("_waiting", waiting), ("_result", result), ("_settings", settings));

            if (File.Exists(ScenePath) || AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
                throw new IOException("同名の検証シーンが存在します。");

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new IOException("検証シーンを保存できませんでした。");

            saved = true;
            Selection.activeGameObject = online.gameObject;
            Debug.Log("[オンラインUI] 配置が完了しました: " + ScenePath, online);
        }
        catch (Exception exception)
        {
            Debug.LogError("[オンラインUI] 配置に失敗しました: " + exception.Message +
                "。プレハブが一部保存されている場合は内容を確認してから再実行してください。");
        }
        finally
        {
            if (openedSource && !saved) EditorSceneManager.OpenScene(SourcePath, OpenSceneMode.Single);
        }
    }

    private static void PrepareTitle(TMP_FontAsset font)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(TitlePath);
        try
        {
            var view = root.GetComponent<TitleScreen>();
            var props = new SerializedObject(view);
            if (RequireProperty(props, "_onlineControls").objectReferenceValue != null)
            {
                ValidateRefs(view, "_createButton", "_joinCodeInput", "_joinButton", "_statusText");
                return;
            }

            GameObject panel = GetRef<GameObject>(view, "_panel");
            RectTransform group = NewRect(panel.transform, "OnlineControls", Vector2.zero, Vector2.zero);
            Stretch(group);
            Button create = NewButton(group, "CreateRoomButton", "ルーム作成", font, new Vector2(0, 0), new Vector2(360, 66));
            TMP_InputField input = NewInput(group, font, new Vector2(-95, -83), new Vector2(390, 66));
            Button join = NewButton(group, "JoinRoomButton", "参加", font, new Vector2(205, -83), new Vector2(190, 66));
            TMP_Text status = NewText(group, "ConnectionStatus", "", font, new Vector2(0, -280), new Vector2(1200, 140), 30);

            Bind(view, ("_onlineControls", group.gameObject), ("_createButton", create),
                ("_joinCodeInput", input), ("_joinButton", join), ("_statusText", status));
            group.gameObject.SetActive(false); // オフラインの既存シーンでは表示しない。
            SavePrefab(root, TitlePath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void PrepareResult(TMP_FontAsset font)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(ResultPath);
        try
        {
            var view = root.GetComponent<ResultScreen>();
            var props = new SerializedObject(view);
            if (RequireProperty(props, "_onlineControls").objectReferenceValue != null)
            {
                ValidateRefs(view, "_leaveButton", "_statusText", "_offlineHint");
                return;
            }

            GameObject panel = GetRef<GameObject>(view, "_panel");
            Transform hint = panel.transform.Find("HintText");
            if (hint == null) throw new InvalidOperationException("既存の結果画面のキー案内がありません。");
            RectTransform group = NewRect(panel.transform, "OnlineControls", Vector2.zero, Vector2.zero);
            Stretch(group);
            Button leave = NewButton(group, "LeaveRoomButton", "退出", font, new Vector2(0, -290), new Vector2(360, 66));
            TMP_Text status = NewText(group, "ConnectionStatus", "", font, new Vector2(0, -400), new Vector2(1200, 140), 30);

            Bind(view, ("_onlineControls", group.gameObject), ("_offlineHint", hint.gameObject),
                ("_leaveButton", leave), ("_statusText", status));
            group.gameObject.SetActive(false);
            SavePrefab(root, ResultPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void PrepareWaiting(TMP_FontAsset font)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(WaitingPath) != null)
        {
            GameObject prefab = RequirePrefab<RoomWaitingScreen>(WaitingPath);
            var view = prefab.GetComponent<RoomWaitingScreen>();
            ValidateRefs(view, "_panel", "_roomCodeText", "_countText", "_statusText",
                "_copyButton", "_startButton", "_leaveButton");
            var props = new SerializedObject(view);
            ValidateArray(RequireProperty(props, "_memberTexts"));
            ValidateArray(RequireProperty(props, "_memberColors"));
            return;
        }
        if (File.Exists(WaitingPath)) throw new IOException("同名の待機画面Prefabが存在します。");

        var root = new GameObject("RoomWaitingScreen", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(RoomWaitingScreen));
        try
        {
            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            RectTransform panel = NewRect(root.transform, "Panel", Vector2.zero, Vector2.zero);
            Stretch(panel);
            panel.gameObject.AddComponent<Image>().color = new Color(0.07f, 0.10f, 0.14f, 0.96f);

            NewText(panel, "Heading", "参加者募集中", font, new Vector2(0, 375), new Vector2(1200, 90), 60);
            TMP_Text code = NewText(panel, "RoomCode", "参加コード: 取得中", font, new Vector2(-100, 265), new Vector2(820, 65), 38);
            Button copy = NewButton(panel, "CopyCodeButton", "コピー", font, new Vector2(420, 265), new Vector2(180, 60));
            TMP_Text count = NewText(panel, "PlayerCount", "参加人数 0 / 4", font, new Vector2(0, 180), new Vector2(900, 55), 34);

            TMP_Text[] memberTexts = new TMP_Text[4];
            Image[] memberColors = new Image[4];
            for (int i = 0; i < 4; i++)
            {
                float y = 105 - i * 70;
                RectTransform dot = NewRect(panel, "Color" + (i + 1), new Vector2(-440, y), new Vector2(35, 35));
                memberColors[i] = dot.gameObject.AddComponent<Image>();
                memberColors[i].color = Color.gray;
                memberColors[i].raycastTarget = false;
                memberTexts[i] = NewText(panel, "Member" + (i + 1), "参加待ち", font,
                    new Vector2(55, y), new Vector2(900, 60), 34);
                memberTexts[i].alignment = TextAlignmentOptions.Left;
            }

            Button start = NewButton(panel, "StartGameButton", "ゲーム開始", font, new Vector2(0, -220), new Vector2(360, 66));
            Button leave = NewButton(panel, "LeaveRoomButton", "退出", font, new Vector2(0, -305), new Vector2(360, 66));
            TMP_Text status = NewText(panel, "ConnectionStatus", "", font, new Vector2(0, -420), new Vector2(1200, 140), 30);

            var view = root.GetComponent<RoomWaitingScreen>();
            Bind(view, ("_panel", panel.gameObject), ("_roomCodeText", code), ("_countText", count),
                ("_statusText", status), ("_copyButton", copy), ("_startButton", start), ("_leaveButton", leave));
            var props = new SerializedObject(view);
            SetArray(RequireProperty(props, "_memberTexts"), memberTexts);
            SetArray(RequireProperty(props, "_memberColors"), memberColors);
            props.ApplyModifiedPropertiesWithoutUndo();
            panel.gameObject.SetActive(false);
            SavePrefab(root, WaitingPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static RectTransform NewRect(Transform parent, string name, Vector2 position, Vector2 size)
    {
        if (parent.Find(name) != null) throw new InvalidOperationException("同名のUIが存在します: " + name);
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static void Stretch(RectTransform rect, float inset = 0f)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
    }

    private static TMP_Text NewText(Transform parent, string name, string text, TMP_FontAsset font,
        Vector2 position, Vector2 size, float fontSize)
    {
        var rect = NewRect(parent, name, position, size);
        var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = font;
        label.fontSize = fontSize;
        label.enableAutoSizing = true;
        label.fontSizeMin = Mathf.Min(fontSize, 22f);
        label.fontSizeMax = fontSize;
        label.text = text;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.raycastTarget = false;
        return label;
    }

    private static Button NewButton(Transform parent, string name, string text, TMP_FontAsset font,
        Vector2 position, Vector2 size)
    {
        var rect = NewRect(parent, name, position, size);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.25f, 0.32f, 0.41f, 1f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var label = NewText(rect, "Label", text, font, Vector2.zero, size, 34);
        Stretch(label.rectTransform, 5);
        return button;
    }

    private static TMP_InputField NewInput(Transform parent, TMP_FontAsset font, Vector2 position, Vector2 size)
    {
        var rect = NewRect(parent, "JoinCodeInput", position, size);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.13f, 0.17f, 0.22f, 1f);
        RectTransform viewport = NewRect(rect, "TextArea", Vector2.zero, size);
        Stretch(viewport, 12);
        viewport.gameObject.AddComponent<RectMask2D>();

        TMP_Text placeholder = NewText(viewport, "Placeholder", "参加コードを入力", font, Vector2.zero, size, 28);
        Stretch(placeholder.rectTransform);
        placeholder.alignment = TextAlignmentOptions.Left;
        placeholder.color = new Color(0.7f, 0.74f, 0.8f, 1f);
        TMP_Text inputText = NewText(viewport, "Text", "", font, Vector2.zero, size, 32);
        Stretch(inputText.rectTransform);
        inputText.alignment = TextAlignmentOptions.Left;
        inputText.enableAutoSizing = false;

        var input = rect.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic = image;
        input.textViewport = viewport;
        input.textComponent = inputText;
        input.placeholder = placeholder;
        input.contentType = TMP_InputField.ContentType.Alphanumeric;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = 32;
        input.text = "";
        return input;
    }

    private static GameObject RequirePrefab<T>(string path) where T : Component
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null || prefab.GetComponent<T>() == null)
            throw new InvalidOperationException("Prefabまたはコンポーネントがありません: " + path);
        return prefab;
    }

    private static T Instantiate<T>(string path, Scene scene) where T : Component
    {
        GameObject instance = PrefabUtility.InstantiatePrefab(RequirePrefab<T>(path), scene) as GameObject;
        if (instance == null) throw new InvalidOperationException("Prefabを配置できません: " + path);
        return instance.GetComponent<T>();
    }

    private static void SavePrefab(GameObject root, string path)
    {
        PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
        if (!success) throw new IOException("Prefabを保存できません: " + path);
    }

    private static void SetScenePanelActive(Component view, bool active)
    {
        GameObject panel = GetRef<GameObject>(view, "_panel");
        panel.SetActive(active);
        PrefabUtility.RecordPrefabInstancePropertyModifications(panel);
    }

    private static T[] FindAll<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

    private static T FindSingle<T>(Scene scene) where T : Component
    {
        T[] components = FindAll<T>(scene);
        if (components.Length != 1)
            throw new InvalidOperationException(typeof(T).Name + " が1個ではありません。");
        return components[0];
    }

    private static SerializedProperty RequireProperty(SerializedObject props, string name)
    {
        SerializedProperty property = props.FindProperty(name);
        if (property == null) throw new InvalidOperationException("プロパティがありません: " + name);
        return property;
    }

    private static T GetRef<T>(UnityEngine.Object target, string field) where T : UnityEngine.Object
    {
        var value = RequireProperty(new SerializedObject(target), field).objectReferenceValue as T;
        if (value == null) throw new InvalidOperationException("参照がありません: " + target.name + "." + field);
        return value;
    }

    private static void ValidateRefs(UnityEngine.Object target, params string[] fields)
    {
        foreach (string field in fields) GetRef<UnityEngine.Object>(target, field);
    }

    private static void ValidateArray(SerializedProperty property)
    {
        if (!property.isArray || property.arraySize != 4)
            throw new InvalidOperationException("参加者表示の配列は4個必要です: " + property.name);
        for (int i = 0; i < property.arraySize; i++)
            if (property.GetArrayElementAtIndex(i).objectReferenceValue == null)
                throw new InvalidOperationException("参加者表示の参照がありません: " + property.name);
    }

    private static void SetArray(SerializedProperty property, UnityEngine.Object[] values)
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++)
            property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    private static void Bind(UnityEngine.Object target, params (string field, UnityEngine.Object value)[] refs)
    {
        var props = new SerializedObject(target);
        foreach (var pair in refs)
        {
            if (pair.value == null) throw new InvalidOperationException("設定する参照がありません: " + pair.field);
            RequireProperty(props, pair.field).objectReferenceValue = pair.value;
        }
        props.ApplyModifiedPropertiesWithoutUndo();
        if (PrefabUtility.IsPartOfPrefabInstance(target))
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }
}
