using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>#157の検証と本番HUD適用用。一時利用後はUnityから削除する。</summary>
public sealed class VoiceFeedbackSetup : EditorWindow
{
    private const string Root = "Assets/_Sandbox/VoiceFeedbackTest";
    private const string ProductionScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string ProductionHud = "Assets/_Project/Prefabs/UI/HUD.prefab";
    private const string SandboxScene = Root + "/VoiceFeedbackTest.unity";
    private const string FlashPath = "Assets/_Project/Art/VFX/T_GimmickPanelFlash.png";

    [MenuItem("Pre15/Issue 157/Voice Feedback Setup")]
    public static void Open() => GetWindow<VoiceFeedbackSetup>("Voice Feedback");

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("SandboxではHUDインスタンスを独立させて検証します。本番適用ではHUD.prefabだけを変更します。", MessageType.Info);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Apply to Sandbox")) Run(ApplyToSandbox);
            using (new EditorGUI.DisabledScope(AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null))
                if (GUILayout.Button("Apply to Production")) Run(ApplyToProduction);
        }
    }

    private static void Run(Action action)
    {
        try { action(); }
        catch (Exception exception) { Debug.LogError("[#157] 適用を中止しました: " + exception); }
    }

    private static void ApplyToSandbox()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!AssetDatabase.IsValidFolder(Root)) throw new InvalidOperationException("検証フォルダがありません。");
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null &&
            !AssetDatabase.CopyAsset(ProductionScene, SandboxScene)) throw new InvalidOperationException("シーンを複製できません。");
        Scene scene = EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
        // タイトル・ロビー・設定にもマイク表示があるため、ゲーム用HUDのパネルを起点に絞る。
        // Sandboxで一度Prefabを展開した後も、同じ構造から再適用できる。
        var hudCandidates = scene.GetRootGameObjects()
            .SelectMany(go => go.GetComponentsInChildren<GimmickPanelView>(true))
            .Select(view => view.transform)
            .Where(root => root.name == "HUD" &&
                root.Find("UI206Gameplay/Microphone")?.GetComponent<MicrophoneStatusView>() != null)
            .Distinct()
            .ToArray();
        if (hudCandidates.Length != 1)
            throw new InvalidOperationException("ゲーム用HUDを一意に特定できません。候補数: " + hudCandidates.Length);
        Transform hud = hudCandidates[0];
        if (PrefabUtility.IsPartOfPrefabInstance(hud.gameObject))
        {
            if (PrefabUtility.GetOutermostPrefabInstanceRoot(hud.gameObject) != hud.gameObject)
                throw new InvalidOperationException("HUDが別Prefab内にあります。");
            PrefabUtility.UnpackPrefabInstance(hud.gameObject, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
        }
        ConfigureHud(hud.gameObject);
        var networks = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<RunnerNetworkSync>(true)).ToArray();
        if (networks.Length != 1) throw new InvalidOperationException("RunnerNetworkSyncが一意に見つかりません。");
        var serialized = new SerializedObject(networks[0]);
        var solo = serialized.FindProperty("_soloMode");
        if (solo == null) throw new InvalidOperationException("ソロモード設定がありません。");
        solo.boolValue = true;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(networks[0]);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Sandboxを保存できません。");
        Debug.Log("[#157] Sandboxに適用しました: " + SandboxScene);
    }

    private static void ApplyToProduction()
    {
        if (!EditorUtility.DisplayDialog("#157 本番適用", "Sandboxで確認済みですか？ HUD.prefabだけを更新します。", "適用", "キャンセル")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var root = PrefabUtility.LoadPrefabContents(ProductionHud);
        try
        {
            ConfigureHud(root);
            PrefabUtility.SaveAsPrefabAsset(root, ProductionHud, out bool success);
            if (!success) throw new InvalidOperationException("本番HUDを保存できません。");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        Debug.Log("[#157] 本番HUDに適用しました。本番シーンで確認してください。");
    }

    private static void ConfigureHud(GameObject hud)
    {
        var microphone = hud.transform.Find("UI206Gameplay/Microphone") as RectTransform;
        var panel = hud.GetComponentInChildren<GimmickPanelView>(true);
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(FlashPath);
        var template = microphone != null ? microphone.Find("Value")?.GetComponent<TMP_Text>() : null;
        if (microphone == null || panel == null || texture == null || template == null)
            throw new InvalidOperationException("HUDの既存参照が見つかりません。");

        var box = microphone.Find("VoiceFeedback") as RectTransform;
        if (box == null)
        {
            var go = new GameObject("VoiceFeedback", typeof(RectTransform), typeof(Image));
            go.layer = microphone.gameObject.layer;
            box = (RectTransform)go.transform;
            box.SetParent(microphone, false);
        }
        SetRect(box, .096f, .026f, .35f, .14f);
        Image background = box.GetComponent<Image>();
        background.color = new Color(.025f, .07f, .10f, .88f);
        background.raycastTarget = false;
        TMP_Text word = MakeText(box, "Word", template, 22f, .06f, .53f, .94f, .94f);
        TMP_Text message = MakeText(box, "Message", template, 30f, .06f, .05f, .94f, .55f);
        word.text = "";
        message.text = "";
        var view = microphone.GetComponent<VoiceFeedbackView>();
        if (view == null) view = microphone.gameObject.AddComponent<VoiceFeedbackView>();
        var so = new SerializedObject(view);
        so.FindProperty("_feedbackRoot").objectReferenceValue = box.gameObject;
        so.FindProperty("_word").objectReferenceValue = word;
        so.FindProperty("_message").objectReferenceValue = message;
        so.FindProperty("_gimmickPanel").objectReferenceValue = panel;
        so.FindProperty("_flashTexture").objectReferenceValue = texture;
        so.ApplyModifiedPropertiesWithoutUndo();
        box.gameObject.SetActive(false);
        EditorUtility.SetDirty(view);
    }

    private static TMP_Text MakeText(RectTransform parent, string name, TMP_Text template, float size,
        float x0, float y0, float x1, float y1)
    {
        var text = parent.Find(name)?.GetComponent<TMP_Text>();
        if (text == null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            text = go.GetComponent<TMP_Text>();
            text.font = template.font;
            text.fontSharedMaterial = template.fontSharedMaterial;
        }
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.enableAutoSizing = true;
        text.fontSizeMin = 12f;
        text.fontSizeMax = size;
        text.fontSize = size;
        text.color = new Color(.72f, .83f, .87f);
        text.raycastTarget = false;
        text.richText = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        SetRect(text.rectTransform, x0, y0, x1, y1);
        return text;
    }

    private static void SetRect(RectTransform rect, float x0, float y0, float x1, float y1)
    {
        rect.anchorMin = new Vector2(x0, y0);
        rect.anchorMax = new Vector2(x1, y1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
    }
}
