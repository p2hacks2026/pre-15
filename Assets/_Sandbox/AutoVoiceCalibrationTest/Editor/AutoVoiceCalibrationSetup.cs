using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>#246専用。一時的に既存の声量調整パネルへボタン・案内を追加する。</summary>
public static class AutoVoiceCalibrationSetup
{
    private const string ProductionPath = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SandboxPath = "Assets/_Sandbox/AutoVoiceCalibrationTest/AutoVoiceCalibrationTest.unity";
    private const string Menu = "Tools/P2HACKS/#246 Auto Voice Calibration/";
    private const string ButtonName = "AutoCalibrationButton";
    private const string StatusName = "AutoCalibrationStatus";

    [MenuItem(Menu + "Create and Apply Sandbox")]
    public static void CreateAndApplySandbox() => Run(true);

    [MenuItem(Menu + "Apply to Production")]
    public static void ApplyToProduction() => Run(false);

    private static void Run(bool sandbox)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[#246] Playを停止してから実行してください。");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        string path = sandbox ? SandboxPath : ProductionPath;
        try
        {
            if (sandbox && AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxPath) == null)
            {
                if (!AssetDatabase.CopyAsset(ProductionPath, SandboxPath))
                    throw new InvalidOperationException("Sandboxシーンを複製できません。");
            }

            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            ApplyToScene(scene);
            Debug.Log("[#246] 自動声量調整を適用しました: " + path);
        }
        catch (Exception exception)
        {
            Debug.LogError("[#246] 処理を中止しました: " + exception);
        }
    }

    private static void ApplyToScene(Scene scene)
    {
        var panels = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<VoiceCalibrationPanel>(true)).ToArray();
        var rooms = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RoomWaitingScreen>(true)).ToArray();
        if (panels.Length != 1 || rooms.Length != 1)
            throw new InvalidOperationException("声量調整パネル・ロビーを一意に特定できません。");

        VoiceCalibrationPanel panel = panels[0];
        var roomData = new SerializedObject(rooms[0]);
        var calibrationProperty = roomData.FindProperty("_calibrationPanel");
        var personalProperty = roomData.FindProperty("_personalPanel");
        var registrationProperty = roomData.FindProperty("_registrationPanel");
        if (calibrationProperty == null || calibrationProperty.objectReferenceValue != panel.gameObject ||
            personalProperty == null || !(personalProperty.objectReferenceValue is GameObject personal) ||
            !panel.transform.IsChildOf(personal.transform))
            throw new InvalidOperationException("既存のプレイヤー設定と声量調整パネルの参照が一致しません。");
        if (PrefabUtility.GetCorrespondingObjectFromSource(panel) != null)
            throw new InvalidOperationException("声量調整パネルがシーン側の追加オブジェクトではありません。適用先を確認してください。");

        var data = new SerializedObject(panel);
        var value = RequireReference<TMP_Text>(data, "_valueText");
        RequireReference<Slider>(data, "_minSlider");
        RequireReference<Slider>(data, "_maxSlider");
        RequireReference<RectTransform>(data, "_gaugeFill");
        RequireProperty(data, "_autoCalibrationButton");
        RequireProperty(data, "_autoCalibrationButtonLabel");
        RequireProperty(data, "_autoCalibrationStatus");

        var heading = FindUniqueChild(panel.transform, "UI206CalibrationHeading", true);
        if (!(heading is RectTransform) || heading.GetComponent<TMP_Text>() == null ||
            value.transform.parent != panel.transform)
            throw new InvalidOperationException("既存の声量調整の見出し・数値表示を特定できません。");

        GameObject registration = registrationProperty?.objectReferenceValue as GameObject;
        if (registration == null)
        {
            var registrations = personal.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name == "PlayerNameRegistration").ToArray();
            if (registrations.Length == 1) registration = registrations[0].gameObject;
        }
        if (registration == null)
            throw new InvalidOperationException("既存の名前登録ボタンの親を特定できません。");

        var templates = registration.GetComponentsInChildren<Button>(true)
            .Where(b => b.name == "RegisterButton").ToArray();
        if (templates.Length != 1 || templates[0].GetComponentsInChildren<TMP_Text>(true).Length != 1 ||
            templates[0].GetComponent<Image>() == null)
            throw new InvalidOperationException("既存のボタン素材を一意に特定できません。");

        Transform buttonTransform = FindUniqueChild(panel.transform, ButtonName, false);
        Transform statusTransform = FindUniqueChild(panel.transform, StatusName, false);
        if (buttonTransform != null && (buttonTransform.GetComponent<Button>() == null ||
            buttonTransform.GetComponentsInChildren<TMP_Text>(true).Length != 1))
            throw new InvalidOperationException("既存の自動調整ボタンの構造が不正です。");
        if (statusTransform != null && statusTransform.GetComponent<TMP_Text>() == null)
            throw new InvalidOperationException("既存の案内テキストの構造が不正です。");

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("#246 自動声量調整の適用");
        try
        {
            // 既存の登録ボタンの画像・文字・状態色をそのまま利用する。
            GameObject buttonObject;
            if (buttonTransform == null)
            {
                buttonObject = UnityEngine.Object.Instantiate(templates[0].gameObject, panel.transform, false);
                buttonObject.name = ButtonName;
                Undo.RegisterCreatedObjectUndo(buttonObject, "#246 自動調整ボタン");
            }
            else buttonObject = buttonTransform.gameObject;
            Button button = buttonObject.GetComponent<Button>();
            TMP_Text label = buttonObject.GetComponentInChildren<TMP_Text>(true);
            Undo.RecordObject(button, "#246 ボタン設定");
            Undo.RecordObject(label, "#246 ボタン文字");
            button.onClick = new Button.ButtonClickedEvent();
            button.interactable = true;
            Navigation navigation = button.navigation;
            navigation.mode = Navigation.Mode.Automatic;
            button.navigation = navigation;
            label.text = "自動調整";
            label.raycastTarget = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 12f;
            label.fontSizeMax = 28f;
            label.alignment = TextAlignmentOptions.Center;
            SetRect((RectTransform)buttonObject.transform, 0.73f, 0.835f, 0.95f, 0.985f);
            SetRect(label.rectTransform, 0.03f, 0.02f, 0.97f, 0.98f);

            // 既存の見出しと数値表示を横に分ける。スライダーとゲージの位置は変えない。
            SetRect((RectTransform)heading, 0.04f, 0.835f, 0.70f, 0.985f);
            SetRect(value.rectTransform, 0.05f, 0.01f, 0.46f, 0.20f);
            TMP_Text status;
            if (statusTransform == null)
            {
                GameObject obj = UnityEngine.Object.Instantiate(value.gameObject, panel.transform, false);
                obj.name = StatusName;
                Undo.RegisterCreatedObjectUndo(obj, "#246 案内テキスト");
                status = obj.GetComponent<TMP_Text>();
            }
            else status = statusTransform.GetComponent<TMP_Text>();
            Undo.RecordObject(status, "#246 案内文字");
            SetRect(status.rectTransform, 0.49f, 0.01f, 0.95f, 0.20f);
            status.text = "自動調整で声量を設定";
            status.raycastTarget = false;
            status.alignment = TextAlignmentOptions.Center;
            status.enableAutoSizing = true;
            status.fontSizeMin = 12f;
            status.fontSizeMax = 27f;

            Undo.RecordObject(panel, "#246 自動調整の参照");
            data.Update();
            data.FindProperty("_autoCalibrationButton").objectReferenceValue = button;
            data.FindProperty("_autoCalibrationButtonLabel").objectReferenceValue = label;
            data.FindProperty("_autoCalibrationStatus").objectReferenceValue = status;
            data.ApplyModifiedProperties();
            EditorUtility.SetDirty(panel);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("シーンを保存できませんでした。");
            Undo.CollapseUndoOperations(group);
        }
        catch
        {
            Undo.RevertAllDownToGroup(group);
            throw;
        }
    }

    private static SerializedProperty RequireProperty(SerializedObject data, string name)
        => data.FindProperty(name) ?? throw new InvalidOperationException("参照項目がありません: " + name);

    private static T RequireReference<T>(SerializedObject data, string name) where T : UnityEngine.Object
        => RequireProperty(data, name).objectReferenceValue as T
            ?? throw new InvalidOperationException("既存の参照がありません: " + name);

    private static Transform FindUniqueChild(Transform parent, string name, bool required)
    {
        var matches = parent.Cast<Transform>().Where(t => t.name == name).ToArray();
        if (matches.Length > 1 || (required && matches.Length != 1))
            throw new InvalidOperationException("対象を一意に特定できません: " + name);
        return matches.Length == 1 ? matches[0] : null;
    }

    private static void SetRect(RectTransform rect, float left, float bottom, float right, float top)
    {
        Undo.RecordObject(rect, "#246 レイアウト");
        rect.anchorMin = new Vector2(left, bottom);
        rect.anchorMax = new Vector2(right, top);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
    }
}
