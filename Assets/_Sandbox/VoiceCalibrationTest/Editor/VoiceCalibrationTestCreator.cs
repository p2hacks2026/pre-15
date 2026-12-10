using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 一時ツール（#120）。開いているシーンの待機画面（RoomWaitingScreen）に声量調整パネルを作って参照をつなぐ。
/// 実行・シーン保存・動作確認のあとで、このフォルダごと削除する。
/// </summary>
public static class VoiceCalibrationTestCreator
{
    [MenuItem("Tools/VoiceCalibrationTest/待機画面に声量調整パネルを作る")]
    private static void Create()
    {
        var waiting = Object.FindAnyObjectByType<RoomWaitingScreen>(FindObjectsInactive.Include);
        if (waiting == null)
        {
            Debug.LogError("[声量調整] 開いているシーンに RoomWaitingScreen がありません。");
            return;
        }

        var parent = new SerializedObject(waiting).FindProperty("_panel").objectReferenceValue as GameObject;
        if (parent == null) parent = waiting.gameObject;
        if (parent.GetComponentInChildren<VoiceCalibrationPanel>(true) != null)
        {
            Debug.LogWarning("[声量調整] すでにパネルがあります。");
            return;
        }

        var root = NewUi("VoiceCalibrationPanel", parent.transform);
        var rect = (RectTransform)root.transform;
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(1f, 0f);
        rect.anchoredPosition = new Vector2(-20f, 20f);
        rect.sizeDelta = new Vector2(420f, 230f);
        root.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
        var panel = root.AddComponent<VoiceCalibrationPanel>();

        AddLabel(root.transform, "声量調整・マイクテスト", new Vector2(0f, -10f), 22);
        var minSlider = AddSlider(root.transform, "MinSlider", "最小(0%)", -60f);
        var maxSlider = AddSlider(root.transform, "MaxSlider", "最大(100%)", -110f);

        var gaugeBg = NewUi("GaugeBackground", root.transform);
        var bgRect = (RectTransform)gaugeBg.transform;
        bgRect.anchorMin = new Vector2(0f, 1f); bgRect.anchorMax = new Vector2(1f, 1f);
        bgRect.pivot = new Vector2(0.5f, 1f);
        bgRect.anchoredPosition = new Vector2(0f, -150f);
        bgRect.sizeDelta = new Vector2(-40f, 20f);
        gaugeBg.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.2f);
        var fill = NewUi("GaugeFill", gaugeBg.transform);
        var fillRect = (RectTransform)fill.transform;
        fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = new Vector2(0f, 1f);
        fillRect.offsetMin = Vector2.zero; fillRect.offsetMax = Vector2.zero;
        fill.AddComponent<Image>().color = new Color(1f, 0.55f, 0.1f, 1f);

        var text = AddLabel(root.transform, "", new Vector2(0f, -175f), 18);

        var so = new SerializedObject(panel);
        so.FindProperty("_minSlider").objectReferenceValue = minSlider;
        so.FindProperty("_maxSlider").objectReferenceValue = maxSlider;
        so.FindProperty("_gaugeFill").objectReferenceValue = fillRect;
        so.FindProperty("_valueText").objectReferenceValue = text;
        so.ApplyModifiedPropertiesWithoutUndo();

        Undo.RegisterCreatedObjectUndo(root, "声量調整パネルを作る");
        EditorSceneManager.MarkSceneDirty(root.scene);
        Debug.Log("[声量調整] パネルを作りました。シーンを保存してください。");
    }

    private static GameObject NewUi(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    private static TMP_Text AddLabel(Transform parent, string text, Vector2 pos, float size)
    {
        var go = NewUi("Label", parent);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = new Vector2(0f, 1f); rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = pos;
        rect.sizeDelta = new Vector2(-20f, size * 2.4f);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.text = text; t.fontSize = size; t.color = Color.white;
        t.alignment = TextAlignmentOptions.Center;
        return t;
    }

    private static Slider AddSlider(Transform parent, string name, string label, float y)
    {
        var go = NewUi(name, parent);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = new Vector2(0f, 1f); rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(30f, y);
        rect.sizeDelta = new Vector2(-200f, 24f);

        var bg = NewUi("Background", go.transform);
        Stretch((RectTransform)bg.transform);
        bg.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.3f);
        var fillArea = NewUi("Fill Area", go.transform);
        Stretch((RectTransform)fillArea.transform);
        var fill = NewUi("Fill", fillArea.transform);
        Stretch((RectTransform)fill.transform);
        fill.AddComponent<Image>().color = new Color(0.4f, 0.8f, 1f, 1f);
        var handleArea = NewUi("Handle Slide Area", go.transform);
        Stretch((RectTransform)handleArea.transform);
        var handle = NewUi("Handle", handleArea.transform);
        var hRect = (RectTransform)handle.transform;
        hRect.sizeDelta = new Vector2(16f, 0f);
        var hImage = handle.AddComponent<Image>();
        hImage.color = Color.white;

        var slider = go.AddComponent<Slider>();
        slider.fillRect = (RectTransform)fill.transform;
        slider.handleRect = hRect;
        slider.targetGraphic = hImage;
        slider.direction = Slider.Direction.LeftToRight;

        var l = AddLabel(parent, label, new Vector2(-150f + 0f, y + 2f), 18);
        var lRect = (RectTransform)l.transform;
        lRect.anchorMin = new Vector2(1f, 1f); lRect.anchorMax = new Vector2(1f, 1f);
        lRect.pivot = new Vector2(1f, 1f);
        lRect.anchoredPosition = new Vector2(-10f, y + 2f);
        lRect.sizeDelta = new Vector2(160f, 30f);
        l.alignment = TextAlignmentOptions.Left;
        return slider;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
    }
}
