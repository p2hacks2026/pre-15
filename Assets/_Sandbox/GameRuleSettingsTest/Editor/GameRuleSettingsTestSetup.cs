using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>#186の仮UIを検証シーンまたは本番シーンに配置する一時ツール。</summary>
public static class GameRuleSettingsTestSetup
{
    private const string Source = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string Test = "Assets/_Sandbox/GameRuleSettingsTest/EscapeStageRuleSettingsTest.unity";

    [MenuItem("Tools/Game Rule Settings/1. Create Test Scene")]
    private static void CreateTest()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Test) == null && !AssetDatabase.CopyAsset(Source, Test))
        {
            Debug.LogError("[#186] 検証シーンを複製できませんでした。");
            return;
        }
        EditorSceneManager.OpenScene(Test, OpenSceneMode.Single);
        Install();
    }

    [MenuItem("Tools/Game Rule Settings/2. Apply To Production Scene")]
    private static void ApplyProduction()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            !EditorUtility.DisplayDialog("#186", "本番シーンに仮UIを追加します。PrefabにはApplyしません。", "適用", "中止") ||
            !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(Source, OpenSceneMode.Single);
        Install();
    }

    [MenuItem("Tools/Game Rule Settings/3. Check Settings")]
    private static void CheckSettings()
    {
        var store = new GameRuleSettingsStore();
        var initial = GameRuleSettings.CreateDefault();
        var changed = new GameRuleSettings(GameMode.Random, 30, GameDifficulty.Hard, LeaderCallMode.NameOnly);
        var endless = new GameRuleSettings(GameMode.Endless, 30, GameDifficulty.Hard, LeaderCallMode.NameOnly);
        bool ok = store.Settings.Equals(initial) &&
            !store.TryUpdate(new GameRuleSettings(GameMode.Random, 4, GameDifficulty.Normal, LeaderCallMode.ColorAndName)) &&
            !store.TryUpdate(new GameRuleSettings(GameMode.Random, 31, GameDifficulty.Normal, LeaderCallMode.ColorAndName)) &&
            !store.TryUpdate(new GameRuleSettings((GameMode)99, 10, GameDifficulty.Normal, LeaderCallMode.ColorAndName)) &&
            !store.TryUpdate(new GameRuleSettings(GameMode.Random, 10, (GameDifficulty)99, LeaderCallMode.ColorAndName)) &&
            !store.TryUpdate(new GameRuleSettings(GameMode.Random, 10, GameDifficulty.Normal, (LeaderCallMode)99)) &&
            store.TryUpdate(changed) && store.TryUpdate(endless) && !store.TryLock() &&
            !store.TryUpdate(new GameRuleSettings(GameMode.Endless, 10, GameDifficulty.Hard, LeaderCallMode.NameOnly)) &&
            !store.TryUpdate(new GameRuleSettings(GameMode.Endless, 30, GameDifficulty.Easy, LeaderCallMode.NameOnly)) &&
            store.TryUpdate(changed) && store.TryLock() && !store.TryUpdate(initial) && store.Settings.Equals(changed);
        store.Unlock();
        ok = ok && store.Settings.Equals(changed) && store.TryUpdate(initial);
        store.Reset();
        ok = ok && !store.IsLocked && store.Settings.Equals(initial);
        if (!ok)
        {
            Debug.LogError("[#186] 設定値・変更制限の検証に失敗しました。");
            return;
        }
        Debug.Log("[#186] 設定値・変更制限の検証に成功しました。");
        if (!Application.isPlaying) return;
        var network = Object.FindAnyObjectByType<RunnerNetworkSync>();
        if (network == null || !network.IsConnected || network.CanEditRuleSettings) return;
        var current = network.RuleSettings;
        var attempt = new GameRuleSettings(current.Mode, current.SectionCount, current.Difficulty,
            current.CallMode == LeaderCallMode.NameOnly ? LeaderCallMode.ColorAndName : LeaderCallMode.NameOnly);
        if (network.TryUpdateRuleSettings(attempt) || !network.RuleSettings.Equals(current))
            Debug.LogError("[#186] 権限のない設定変更が受理されました。");
        else Debug.Log("[#186] 権限のない設定変更が拒否されました。");
    }

    private static void Install()
    {
        Scene scene = SceneManager.GetActiveScene();
        RoomWaitingScreen waiting = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            waiting = root.GetComponentInChildren<RoomWaitingScreen>(true);
            if (waiting != null) break;
        }
        if (waiting == null)
        {
            Debug.LogError("[#186] RoomWaitingScreenが見つかりません。");
            return;
        }
        var serialized = new SerializedObject(waiting);
        GameObject parent = serialized.FindProperty("_panel").objectReferenceValue as GameObject;
        TMP_Text template = serialized.FindProperty("_roomCodeText").objectReferenceValue as TMP_Text;
        if (parent == null || template == null)
        {
            Debug.LogError("[#186] パネルまたはフォント参照が見つかりません。");
            return;
        }
        if (parent.transform.Find("GameRulePanel") != null || parent.transform.Find("OpenGameRules") != null)
        {
            Debug.Log("[#186] 既に仮UIが配置されています。");
            return;
        }
        Button open = MakeButton(parent.transform, "OpenGameRules", template, "ルール設定", new Vector2(440, 350), new Vector2(260, 64));
        RectTransform panel = MakeRect(parent.transform, "GameRulePanel", Vector2.zero, Vector2.zero);
        panel.anchorMin = Vector2.zero;
        panel.anchorMax = Vector2.one;
        panel.offsetMin = panel.offsetMax = Vector2.zero;
        Image shade = panel.gameObject.AddComponent<Image>();
        shade.color = new Color(0.035f, 0.05f, 0.08f, 0.98f);
        MakeText(panel, "Heading", template, "ゲームルール設定", new Vector2(0, 330), new Vector2(850, 70), 44);
        Button mode = MakeButton(panel, "Mode", template, "モード：ランダム", new Vector2(0, 235), new Vector2(680, 64));
        TMP_Text sections = MakeText(panel, "Sections", template, "区間数：10", new Vector2(0, 145), new Vector2(680, 50), 32);
        Slider slider = MakeSlider(panel);
        Button difficulty = MakeButton(panel, "Difficulty", template, "難易度：普通", new Vector2(0, -5), new Vector2(680, 64));
        Button call = MakeButton(panel, "CallMode", template, "呼びかけ：色・名前の両方", new Vector2(0, -90), new Vector2(680, 64));
        TMP_Text status = MakeText(panel, "RuleStatus", template, "", new Vector2(0, -185), new Vector2(850, 80), 26);
        Button close = MakeButton(panel, "Close", template, "戻る", new Vector2(0, -285), new Vector2(300, 64));
        Bind(serialized, "_rulePanel", panel.gameObject);
        Bind(serialized, "_openRulesButton", open);
        Bind(serialized, "_closeRulesButton", close);
        Bind(serialized, "_modeButton", mode);
        Bind(serialized, "_difficultyButton", difficulty);
        Bind(serialized, "_callModeButton", call);
        Bind(serialized, "_sectionSlider", slider);
        Bind(serialized, "_sectionText", sections);
        Bind(serialized, "_ruleStatus", status);
        serialized.ApplyModifiedProperties();
        panel.gameObject.SetActive(false);
        if (PrefabUtility.IsPartOfPrefabInstance(waiting))
            PrefabUtility.RecordPrefabInstancePropertyModifications(waiting);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[#186] 仮UI配置完了: " + scene.path);
    }

    private static void Bind(SerializedObject target, string name, Object value) =>
        target.FindProperty(name).objectReferenceValue = value;

    private static RectTransform MakeRect(Transform parent, string name, Vector2 position, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static TMP_Text MakeText(Transform parent, string name, TMP_Text template, string text,
        Vector2 position, Vector2 size, float fontSize)
    {
        var rect = MakeRect(parent, name, position, size);
        var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = template.font;
        label.fontSize = fontSize;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.raycastTarget = false;
        label.text = text;
        return label;
    }

    private static Button MakeButton(Transform parent, string name, TMP_Text template, string text,
        Vector2 position, Vector2 size)
    {
        var rect = MakeRect(parent, name, position, size);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.18f, 0.25f, 0.36f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        MakeText(rect, "Label", template, text, Vector2.zero, size, 30);
        return button;
    }

    private static Slider MakeSlider(Transform parent)
    {
        var rect = MakeRect(parent, "SectionSlider", new Vector2(0, 85), new Vector2(620, 48));
        var slider = rect.gameObject.AddComponent<Slider>();
        var track = MakeRect(rect, "Track", Vector2.zero, new Vector2(620, 12));
        track.gameObject.AddComponent<Image>().color = new Color(0.3f, 0.35f, 0.45f);
        var area = MakeRect(rect, "HandleArea", Vector2.zero, new Vector2(580, 48));
        var handle = MakeRect(area, "Handle", Vector2.zero, new Vector2(40, 48));
        var image = handle.gameObject.AddComponent<Image>();
        image.color = Color.white;
        slider.handleRect = handle;
        slider.targetGraphic = image;
        slider.minValue = GameRuleSettings.MinSectionCount;
        slider.maxValue = GameRuleSettings.MaxSectionCount;
        slider.wholeNumbers = true;
        slider.SetValueWithoutNotify(GameRuleSettings.DefaultSectionCount);
        return slider;
    }
}
