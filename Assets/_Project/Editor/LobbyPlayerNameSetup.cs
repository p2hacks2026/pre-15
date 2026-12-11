using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

/// <summary>一時ツール。開いているシーンの待機画面に名前登録欄を追加する。</summary>
public static class LobbyPlayerNameSetup
{
    [MenuItem("Tools/P2Hacks/Setup Lobby Player Name")]
    private static void Setup()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded) return;

        int count = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (RoomWaitingScreen screen in root.GetComponentsInChildren<RoomWaitingScreen>(true))
        {
            var data = new SerializedObject(screen);
            var inputProperty = data.FindProperty("_playerNameInput");
            var buttonProperty = data.FindProperty("_registerNameButton");
            var statusProperty = data.FindProperty("_playerNameStatus");
            if (inputProperty.objectReferenceValue != null && buttonProperty.objectReferenceValue != null &&
                statusProperty.objectReferenceValue != null) continue;
            var panel = data.FindProperty("_panel").objectReferenceValue as GameObject;
            var source = data.FindProperty("_statusText").objectReferenceValue as TMP_Text;
            if (panel == null || !(panel.transform is RectTransform) || source == null)
            {
                Debug.LogWarning("[名前登録] 待機画面のPanel・Status Textを確認してください。", screen);
                continue;
            }
            if (panel.transform.Find("PlayerNameRegistration") != null)
            {
                Debug.LogWarning("[名前登録] 既存のPlayerNameRegistrationの参照を手動設定してください。", screen);
                continue;
            }

            RectTransform group = CreateRect("PlayerNameRegistration", panel.transform,
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(18f, 18f), new Vector2(420f, 120f));
            group.pivot = Vector2.zero;
            group.anchoredPosition = new Vector2(18f, 18f);
            Undo.AddComponent<LayoutElement>(group.gameObject).ignoreLayout = true;
            var background = Undo.AddComponent<Image>(group.gameObject);
            background.color = new Color(0.12f, 0.14f, 0.18f, 0.96f);
            background.raycastTarget = false;

            AddText("Label", group, source, "名前（ひらがな1～4文字）", new Vector2(12, -6),
                new Vector2(396, 28), TextAlignmentOptions.MidlineLeft);
            RectTransform fieldRect = CreateRect("NameInput", group, new Vector2(0, 1), new Vector2(0, 1),
                new Vector2(12, -36), new Vector2(282, 36));
            var fieldImage = Undo.AddComponent<Image>(fieldRect.gameObject);
            fieldImage.color = new Color(0.22f, 0.24f, 0.29f, 1f);
            var input = Undo.AddComponent<TMP_InputField>(fieldRect.gameObject);
            input.targetGraphic = fieldImage;
            RectTransform viewport = CreateRect("Text Area", fieldRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.offsetMin = new Vector2(8, 2);
            viewport.offsetMax = new Vector2(-8, -2);
            Undo.AddComponent<RectMask2D>(viewport.gameObject);
            var text = AddStretchText("Text", viewport, source, "", Color.white);
            var placeholder = AddStretchText("Placeholder", viewport, source, "なまえ", new Color(0.7f, 0.7f, 0.7f));
            input.textViewport = viewport;
            input.textComponent = text;
            input.placeholder = placeholder;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = SpeechVocabularyRegistry.MaxPlayerNameLength;

            RectTransform buttonRect = CreateRect("RegisterButton", group, new Vector2(0, 1), new Vector2(0, 1),
                new Vector2(302, -36), new Vector2(106, 36));
            var buttonImage = Undo.AddComponent<Image>(buttonRect.gameObject);
            buttonImage.color = new Color(0.25f, 0.48f, 0.57f, 1f);
            var button = Undo.AddComponent<Button>(buttonRect.gameObject);
            button.targetGraphic = buttonImage;
            var buttonText = AddStretchText("Label", buttonRect, source, "登録", Color.white);
            buttonText.alignment = TextAlignmentOptions.Center;
            var status = AddText("NameStatus", group, source, "名前を登録してください。", new Vector2(12, -76),
                new Vector2(396, 40), TextAlignmentOptions.MidlineLeft);
            status.fontSize = 16;
            status.enableWordWrapping = true;
            Undo.RecordObject(screen, "名前登録の参照設定");
            inputProperty.objectReferenceValue = input;
            buttonProperty.objectReferenceValue = button;
            statusProperty.objectReferenceValue = status;
            data.ApplyModifiedProperties();
            EditorUtility.SetDirty(screen);
            count++;
        }

        if (count > 0) EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[名前登録] 設定した待機画面: " + count + "。配置を確認してシーンを保存してください。");
    }

    private static RectTransform CreateRect(string name, Transform parent, Vector2 min, Vector2 max,
        Vector2 position, Vector2 size)
    {
        var obj = new GameObject(name, typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(obj, "名前登録UI");
        Undo.SetTransformParent(obj.transform, parent, "名前登録UI");
        var rect = (RectTransform)obj.transform;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static TextMeshProUGUI AddText(string name, Transform parent, TMP_Text source, string value,
        Vector2 position, Vector2 size, TextAlignmentOptions alignment)
    {
        var rect = CreateRect(name, parent, new Vector2(0, 1), new Vector2(0, 1), position, size);
        var text = Undo.AddComponent<TextMeshProUGUI>(rect.gameObject);
        ConfigureText(text, source, value, Color.white);
        text.alignment = alignment;
        return text;
    }

    private static TextMeshProUGUI AddStretchText(string name, Transform parent, TMP_Text source, string value, Color color)
    {
        var rect = CreateRect(name, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        var text = Undo.AddComponent<TextMeshProUGUI>(rect.gameObject);
        ConfigureText(text, source, value, color);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        return text;
    }

    private static void ConfigureText(TextMeshProUGUI text, TMP_Text source, string value, Color color)
    {
        text.font = source.font;
        text.fontSize = 20;
        text.color = color;
        text.text = value;
        text.raycastTarget = false;
        text.enableWordWrapping = false;
    }
}
