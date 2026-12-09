using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// 設定画面の確認用を一括で作る（Tools メニュー）。
/// SettingsScreen.prefab の作成、TitleScreen.prefab への設定ボタン追加、SettingsTest.unity の作成を行う。
/// 確認後にこの Editor フォルダは削除する。
/// </summary>
internal static class SettingsTestCreator
{
    private const string SettingsPrefabPath = "Assets/_Project/Prefabs/UI/SettingsScreen.prefab";
    private const string TitlePrefabPath = "Assets/_Project/Prefabs/UI/TitleScreen.prefab";
    private const string SourceScenePath = "Assets/_Sandbox/TitleTest/TitleTest.unity";
    private const string ScenePath = "Assets/_Sandbox/SettingsTest/SettingsTest.unity";
    private const string VoiceSettingsPath = "Assets/_Project/Data/VoiceSettings.asset";
    private const string AbilityTablePath = "Assets/_Project/Data/AbilityTable.asset";

    [MenuItem("Tools/Create Settings Test")]
    private static void Create()
    {
        if (File.Exists(SettingsPrefabPath) || File.Exists(ScenePath))
        {
            Debug.LogError("[設定確認] SettingsScreen.prefab か SettingsTest.unity が既にあるため中止しました。");
            return;
        }

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScenePath) == null
            || AssetDatabase.LoadAssetAtPath<GameObject>(TitlePrefabPath) == null
            || AssetDatabase.LoadAssetAtPath<VoiceSettings>(VoiceSettingsPath) == null
            || AssetDatabase.LoadAssetAtPath<AbilityTable>(AbilityTablePath) == null)
        {
            Debug.LogError("[設定確認] TitleTest.unity・TitleScreen.prefab・VoiceSettings.asset・AbilityTable.asset のどれかが見つからないため中止しました。");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        TMP_FontAsset font = FindFont();

        GameObject settingsPrefab = CreateSettingsPrefab(font);
        AddSettingsButton(font);
        CreateScene(settingsPrefab);

        AssetDatabase.SaveAssets();
        Debug.Log("[設定確認] 作成しました。SettingsTest.unity を再生し、タイトルの「設定」から確認してください。");
    }

    private static TMP_FontAsset FindFont()
    {
        foreach (string guid in AssetDatabase.FindAssets("NotoSansJP t:TMP_FontAsset"))
        {
            return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(guid));
        }

        Debug.LogWarning("[設定確認] Noto Sans JP のフォントアセットが見つからないため、既定のフォントを使います(日本語が表示されない場合があります)。");
        return null;
    }

    private static GameObject CreateSettingsPrefab(TMP_FontAsset font)
    {
        var root = new GameObject("SettingsScreen", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(SettingsScreen));
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 20;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(root.transform, false);
        var panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.92f);

        CreateText(panel.transform, "Heading", "設定", 72f, new Vector2(0f, 400f), font);

        CreateText(panel.transform, "MicLabel", "マイクの音量(声が届いているか)", 36f, new Vector2(0f, 270f), font);
        RectTransform micFill = CreateMicBar(panel.transform, new Vector2(0f, 205f));

        CreateText(panel.transform, "ThresholdLabel", "声として拾い始める線(右ほど小声は拾わない)", 36f, new Vector2(0f, 90f), font);
        Slider thresholdSlider = CreateSlider(panel.transform, "ThresholdSlider", new Vector2(0f, 20f));

        CreateText(panel.transform, "VolumeLabel", "全体の音量", 36f, new Vector2(0f, -120f), font);
        Slider volumeSlider = CreateSlider(panel.transform, "VolumeSlider", new Vector2(0f, -190f));

        Button back = CreateButton(panel.transform, "BackButton", "戻る", new Vector2(0f, -340f), font);

        var so = new SerializedObject(root.GetComponent<SettingsScreen>());
        so.FindProperty("_panel").objectReferenceValue = panel;
        so.FindProperty("_thresholdSlider").objectReferenceValue = thresholdSlider;
        so.FindProperty("_volumeSlider").objectReferenceValue = volumeSlider;
        so.FindProperty("_micBarFill").objectReferenceValue = micFill;
        so.FindProperty("_backButton").objectReferenceValue = back;
        so.ApplyModifiedPropertiesWithoutUndo();

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, SettingsPrefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static void AddSettingsButton(TMP_FontAsset font)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(TitlePrefabPath);
        var so = new SerializedObject(root.GetComponent<TitleScreen>());
        Transform parent = ((GameObject)so.FindProperty("_panel").objectReferenceValue).transform;

        Button settings = CreateButton(parent, "SettingsButton", "設定", new Vector2(0f, -170f), font);
        so.FindProperty("_settingsButton").objectReferenceValue = settings;
        so.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(root, TitlePrefabPath);
        PrefabUtility.UnloadPrefabContents(root);
    }

    private static void CreateScene(GameObject settingsPrefab)
    {
        AssetDatabase.CopyAsset(SourceScenePath, ScenePath);
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        if (Object.FindAnyObjectByType<TitleScreen>() == null)
        {
            Debug.LogError("[設定確認] 元のシーンに TitleScreen がありません。");
            return;
        }

        // 設定ボタンを足したタイトルに差し替える
        TitleScreen oldTitle = Object.FindAnyObjectByType<TitleScreen>();
        PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(TitlePrefabPath));
        Object.DestroyImmediate(oldTitle.gameObject);

        PrefabUtility.InstantiatePrefab(settingsPrefab);

        // 声の入口(マイク+声量)。確認用の言葉の対応表を使う
        var voice = new GameObject("Voice", typeof(MicrophoneSource), typeof(AbilityActivator), typeof(VoiceAbilityInput));
        var activatorSo = new SerializedObject(voice.GetComponent<AbilityActivator>());
        activatorSo.FindProperty("_abilityTable").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AbilityTable>(AbilityTablePath);
        activatorSo.ApplyModifiedPropertiesWithoutUndo();
        var inputSo = new SerializedObject(voice.GetComponent<VoiceAbilityInput>());
        inputSo.FindProperty("_settings").objectReferenceValue = AssetDatabase.LoadAssetAtPath<VoiceSettings>(VoiceSettingsPath);
        inputSo.FindProperty("_abilityTable").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AbilityTable>(AbilityTablePath);
        inputSo.ApplyModifiedPropertiesWithoutUndo();

        if (Object.FindAnyObjectByType<EventSystem>() == null)
        {
            var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            eventSystem.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }

        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
    }

    private static RectTransform CreateMicBar(Transform parent, Vector2 position)
    {
        var back = new GameObject("MicBar", typeof(RectTransform), typeof(Image));
        back.transform.SetParent(parent, false);
        var backRect = back.GetComponent<RectTransform>();
        backRect.sizeDelta = new Vector2(900f, 36f);
        backRect.anchoredPosition = position;
        back.GetComponent<Image>().color = new Color(0.25f, 0.25f, 0.3f, 1f);

        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(back.transform, false);
        var fillRect = fill.GetComponent<RectTransform>();
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = new Vector2(0f, 1f);
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
        fill.GetComponent<Image>().color = new Color(0.3f, 0.85f, 0.4f, 1f);
        return fillRect;
    }

    private static Slider CreateSlider(Transform parent, string name, Vector2 position)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Slider));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(900f, 40f);
        rect.anchoredPosition = position;

        var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
        background.transform.SetParent(go.transform, false);
        var backgroundRect = background.GetComponent<RectTransform>();
        backgroundRect.anchorMin = new Vector2(0f, 0.35f);
        backgroundRect.anchorMax = new Vector2(1f, 0.65f);
        backgroundRect.offsetMin = Vector2.zero;
        backgroundRect.offsetMax = Vector2.zero;
        background.GetComponent<Image>().color = new Color(0.25f, 0.25f, 0.3f, 1f);

        var fillArea = new GameObject("Fill Area", typeof(RectTransform));
        fillArea.transform.SetParent(go.transform, false);
        var fillAreaRect = fillArea.GetComponent<RectTransform>();
        fillAreaRect.anchorMin = new Vector2(0f, 0.35f);
        fillAreaRect.anchorMax = new Vector2(1f, 0.65f);
        fillAreaRect.offsetMin = new Vector2(10f, 0f);
        fillAreaRect.offsetMax = new Vector2(-10f, 0f);

        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(fillArea.transform, false);
        var fillRect = fill.GetComponent<RectTransform>();
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = new Vector2(0f, 1f);
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
        fill.GetComponent<Image>().color = new Color(0.9f, 0.6f, 0.2f, 1f);

        var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
        handleArea.transform.SetParent(go.transform, false);
        var handleAreaRect = handleArea.GetComponent<RectTransform>();
        handleAreaRect.anchorMin = Vector2.zero;
        handleAreaRect.anchorMax = Vector2.one;
        handleAreaRect.offsetMin = new Vector2(10f, 0f);
        handleAreaRect.offsetMax = new Vector2(-10f, 0f);

        var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handle.transform.SetParent(handleArea.transform, false);
        var handleRect = handle.GetComponent<RectTransform>();
        handleRect.sizeDelta = new Vector2(24f, 0f);
        handle.GetComponent<Image>().color = Color.white;

        var slider = go.GetComponent<Slider>();
        slider.fillRect = fillRect;
        slider.handleRect = handleRect;
        slider.targetGraphic = handle.GetComponent<Image>();
        slider.direction = Slider.Direction.LeftToRight;
        return slider;
    }

    private static Button CreateButton(Transform parent, string name, string label, Vector2 position, TMP_FontAsset font)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(360f, 70f);
        rect.anchoredPosition = position;
        go.GetComponent<Image>().color = new Color(0.2f, 0.2f, 0.25f, 1f);
        CreateText(go.transform, "Label", label, 40f, Vector2.zero, font);
        return go.GetComponent<Button>();
    }

    private static void CreateText(Transform parent, string name, string text, float size, Vector2 position, TMP_FontAsset font)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(1400f, size * 1.4f);
        rect.anchoredPosition = position;
        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = size;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;
        tmp.raycastTarget = false;
        if (font != null)
        {
            tmp.font = font;
        }
    }
}
