using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>#248の検証・本番UIをUnity上で設定する一時ツール。PR作成前に人が削除する。</summary>
internal static class InGameExitSetup
{
    private const string ProductionScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string ProductionHud = "Assets/_Project/Prefabs/UI/HUD.prefab";
    private const string SandboxDir = "Assets/_Sandbox/InGameExitTest";
    private const string SandboxScene = SandboxDir + "/InGameExitTest.unity";
    private const string IconPath = "Assets/_Project/Art/Sprites/UI/Lobby/LobbyExitIcon.png";
    private static readonly Color Cyan = new Color(0.38f, 0.85f, 0.94f, 1f);
    private static readonly Color PanelColor = new Color(0.055f, 0.12f, 0.18f, 0.97f);

    [MenuItem("P2hacks/#248/Create Sandbox")]
    private static void CreateSandbox() => Run(() =>
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!AssetDatabase.IsValidFolder(SandboxDir))
            AssetDatabase.CreateFolder("Assets/_Sandbox", "InGameExitTest");
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null &&
            !AssetDatabase.CopyAsset(ProductionScene, SandboxScene))
            throw new InvalidOperationException("検証シーンを複製できませんでした。");
        EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
        Debug.Log("[#248] 検証シーンを開きました。Apply to Sandboxを実行してください。");
    });

    [MenuItem("P2hacks/#248/Apply to Sandbox")]
    private static void ApplySandbox() => Run(() =>
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null)
            throw new InvalidOperationException("先にCreate Sandboxを実行してください。");
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Scene scene = EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
        var candidates = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Canvas>(true))
            .Where(canvas => canvas.name == "HUD" && canvas.GetComponent<StageProgressView>() != null).ToArray();
        if (candidates.Length != 1) throw new InvalidOperationException("HUDを一意に特定できません。");
        var networks = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<RunnerNetworkSync>(true)).ToArray();
        if (networks.Length != 1) throw new InvalidOperationException("RunnerNetworkSyncを一意に特定できません。");
        var soloMode = new SerializedObject(networks[0]);
        var mode = soloMode.FindProperty("_soloMode");
        if (mode == null) throw new InvalidOperationException("Solo Modeの設定がありません。");
        GameObject hud = candidates[0].gameObject;
        // 検証シーンのインスタンスだけを独立させ、元PrefabへのApplyを防ぐ。
        if (PrefabUtility.IsPartOfPrefabInstance(hud))
        {
            if (PrefabUtility.GetOutermostPrefabInstanceRoot(hud) != hud)
                throw new InvalidOperationException("HUDが別Prefabの内部にあります。");
            PrefabUtility.UnpackPrefabInstance(hud, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
        }
        Build(hud);
        mode.boolValue = true;
        soloMode.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(networks[0]);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[#248] Sandboxに退出UIを適用しました。");
    });

    [MenuItem("P2hacks/#248/Apply to Production")]
    private static void ApplyProduction() => Run(() =>
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null)
            throw new InvalidOperationException("先にSandboxで検証してください。");
        if (!EditorUtility.DisplayDialog("#248", "Sandboxで検証した退出UIを本番HUD.prefabに適用しますか？", "適用", "キャンセル")) return;
        GameObject hud = PrefabUtility.LoadPrefabContents(ProductionHud);
        try
        {
            Build(hud);
            PrefabUtility.SaveAsPrefabAsset(hud, ProductionHud);
        }
        finally { PrefabUtility.UnloadPrefabContents(hud); }
        EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
        Debug.Log("[#248] 本番HUDに退出UIを適用しました。EscapeStageで確認してください。");
    });

    [MenuItem("P2hacks/#248/Remove last solo guest")]
    private static void RemoveSoloGuest()
    {
        if (!EditorApplication.isPlaying) return;
        var network = UnityEngine.Object.FindAnyObjectByType<RunnerNetworkSync>();
        if (network == null || !network.IsSoloMode) return;
        var guests = network.JoinedMembers.Where(member => member.ClientId != Unity.Netcode.NetworkManager.ServerClientId)
            .OrderByDescending(member => member.JoinNumber).ToArray();
        if (guests.Length > 0 && network.TryRemoveSoloGuest(guests[0].ClientId))
            Debug.Log("[#248] 疑似ゲストを退出させました。");
    }

    private static void Run(Action action)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[#248] Playモードを終了してから実行してください。");
            return;
        }
        try { action(); }
        catch (Exception ex) { Debug.LogError("[#248] 適用を中止しました: " + ex); }
    }

    private static void Build(GameObject hud)
    {
        if (hud == null || hud.GetComponent<Canvas>() == null || hud.GetComponent<StageProgressView>() == null)
            throw new InvalidOperationException("対象HUDの構成が不正です。");
        if (hud.GetComponentInChildren<InGameExitView>(true) != null)
        {
            Debug.Log("[#248] 退出UIは適用済みです。");
            return;
        }
        if (hud.transform.Find("InGameExit") != null)
            throw new InvalidOperationException("InGameExitという別のオブジェクトがあります。");
        var font = hud.GetComponentsInChildren<TMP_Text>(true).Select(text => text.font).FirstOrDefault(asset => asset != null);
        var icon = AssetDatabase.LoadAllAssetsAtPath(IconPath).OfType<Sprite>().FirstOrDefault();
        if (font == null || icon == null)
            throw new InvalidOperationException("既存のHUDフォントまたは退出アイコンを読み込めません。");
        RectTransform root = Rect(hud.transform, "InGameExit", Vector2.zero, Vector2.one);
        root.SetAsLastSibling();
        // 発話待機時のGameStartUI（描画順300）より前面に置く。
        var canvas = root.gameObject.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 310;
        root.gameObject.AddComponent<GraphicRaycaster>();
        var view = root.gameObject.AddComponent<InGameExitView>();
        var exit = MakeButton(root, "ExitButton", new Vector2(.895f, .89f), new Vector2(.985f, .98f), font, "退出", PanelColor);
        var art = Rect(exit.transform, "Icon", new Vector2(.08f,.18f), new Vector2(.36f,.82f)).gameObject.AddComponent<Image>();
        art.sprite = icon;
        art.preserveAspect = true;
        art.raycastTarget = false;
        var exitLabel = exit.GetComponentInChildren<TMP_Text>();
        SetRect(exitLabel.rectTransform, new Vector2(.36f,0), Vector2.one);

        RectTransform notice = Rect(root, "DepartureNotice", new Vector2(.30f,.055f), new Vector2(.70f,.165f));
        Background(notice, PanelColor, false);
        var noticeText = Text(notice, "Text", font, "", 32, Cyan, new Vector2(.04f,.06f), new Vector2(.96f,.94f));

        RectTransform overlay = Rect(root, "Confirmation", Vector2.zero, Vector2.one);
        Background(overlay, new Color(0,0,0,.65f), true);
        RectTransform dialog = Rect(overlay, "Panel", new Vector2(.28f,.31f), new Vector2(.72f,.69f));
        Background(dialog, PanelColor, true);
        var line = Rect(dialog, "Accent", new Vector2(0,.985f), Vector2.one);
        Background(line, Cyan, false);
        Text(dialog, "Title", font, "ゲームから退出しますか？", 46, Cyan, new Vector2(.05f,.72f), new Vector2(.95f,.94f));
        var message = Text(dialog, "Message", font, "退出するとタイトル画面に戻ります。", 34, Color.white,
            new Vector2(.08f,.34f), new Vector2(.92f,.72f));
        var cancel = MakeButton(dialog, "Cancel", new Vector2(.09f,.08f), new Vector2(.47f,.30f), font, "キャンセル", new Color(.12f,.27f,.34f,1f));
        var confirm = MakeButton(dialog, "Confirm", new Vector2(.53f,.08f), new Vector2(.91f,.30f), font, "退出する", new Color(.53f,.16f,.20f,1f));
        var serialized = new SerializedObject(view);
        Set(serialized, "_exitButton", exit);
        Set(serialized, "_confirmation", overlay.gameObject);
        Set(serialized, "_message", message);
        Set(serialized, "_cancelButton", cancel);
        Set(serialized, "_confirmButton", confirm);
        Set(serialized, "_notice", notice.gameObject);
        Set(serialized, "_noticeText", noticeText);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        exit.gameObject.SetActive(false);
        overlay.gameObject.SetActive(false);
        notice.gameObject.SetActive(false);
        EditorUtility.SetDirty(hud);
    }

    private static void Set(SerializedObject obj, string name, UnityEngine.Object value)
    {
        var property = obj.FindProperty(name);
        if (property == null) throw new InvalidOperationException("参照項目がありません: " + name);
        property.objectReferenceValue = value;
    }

    private static RectTransform Rect(Transform parent, string name, Vector2 min, Vector2 max)
    {
        var child = new GameObject(name, typeof(RectTransform));
        child.layer = parent.gameObject.layer;
        var rect = (RectTransform)child.transform;
        rect.SetParent(parent, false);
        SetRect(rect, min, max);
        return rect;
    }

    private static void SetRect(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
    }

    private static Image Background(RectTransform rect, Color color, bool raycast)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }

    private static TMP_Text Text(Transform parent, string name, TMP_FontAsset font, string value,
        float size, Color color, Vector2 min, Vector2 max)
    {
        var text = Rect(parent, name, min, max).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.enableAutoSizing = true;
        text.fontSizeMin = size * .55f;
        text.fontSizeMax = size;
        text.color = color;
        text.alignment = TextAlignmentOptions.Center;
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }

    private static Button MakeButton(Transform parent, string name, Vector2 min, Vector2 max,
        TMP_FontAsset font, string label, Color color)
    {
        var rect = Rect(parent, name, min, max);
        var image = Background(rect, color, true);
        var outline = rect.gameObject.AddComponent<Outline>();
        outline.effectColor = Cyan;
        outline.effectDistance = new Vector2(1f, 1f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var palette = button.colors;
        palette.normalColor = Color.white;
        palette.highlightedColor = new Color(.75f, .95f, 1f, 1f);
        palette.pressedColor = new Color(.55f, .75f, .8f, 1f);
        button.colors = palette;
        Text(rect, "Label", font, label, 38, Color.white, new Vector2(.04f,.05f), new Vector2(.96f,.95f));
        return button;
    }
}
