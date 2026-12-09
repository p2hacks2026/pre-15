using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// タイトル画面の確認用を一括で作る（Tools メニュー）。
/// TitleScreen.prefab の作成、ResultScreen.prefab へのボタン追加、TitleTest.unity の作成を行う。
/// 確認後にこの Editor フォルダは削除する。
/// </summary>
internal static class TitleTestCreator
{
    private const string TitlePrefabPath = "Assets/_Project/Prefabs/UI/TitleScreen.prefab";
    private const string ResultPrefabPath = "Assets/_Project/Prefabs/UI/ResultScreen.prefab";
    private const string SourceScenePath = "Assets/_Sandbox/MonsterTest/MonsterTest.unity";
    private const string ScenePath = "Assets/_Sandbox/TitleTest/TitleTest.unity";

    [MenuItem("Tools/Create Title Test")]
    private static void Create()
    {
        if (File.Exists(TitlePrefabPath) || File.Exists(ScenePath))
        {
            Debug.LogError("[タイトル確認] TitleScreen.prefab か TitleTest.unity が既にあるため中止しました。");
            return;
        }

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScenePath) == null
            || AssetDatabase.LoadAssetAtPath<GameObject>(ResultPrefabPath) == null)
        {
            Debug.LogError("[タイトル確認] MonsterTest.unity か ResultScreen.prefab が見つからないため中止しました。");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        TMP_FontAsset font = FindFont();

        AddResultButtons(font);
        GameObject titlePrefab = CreateTitlePrefab(font);
        CreateScene(titlePrefab);

        AssetDatabase.SaveAssets();
        Debug.Log("[タイトル確認] 作成しました。TitleTest.unity を再生して確認してください。");
    }

    private static TMP_FontAsset FindFont()
    {
        foreach (string guid in AssetDatabase.FindAssets("NotoSansJP t:TMP_FontAsset"))
        {
            return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(guid));
        }

        Debug.LogWarning("[タイトル確認] Noto Sans JP のフォントアセットが見つからないため、既定のフォントを使います(日本語が表示されない場合があります)。");
        return null;
    }

    private static void AddResultButtons(TMP_FontAsset font)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(ResultPrefabPath);
        ResultScreen screen = root.GetComponent<ResultScreen>();
        if (screen == null)
        {
            screen = root.GetComponentInChildren<ResultScreen>(true);
        }

        var so = new SerializedObject(screen);
        Transform parent = ((GameObject)so.FindProperty("_panel").objectReferenceValue).transform;

        Button restart = CreateButton(parent, "RestartButton", "リスタート", new Vector2(0f, -120f), font);
        Button title = CreateButton(parent, "TitleButton", "タイトルへ", new Vector2(0f, -200f), font);

        so.FindProperty("_restartButton").objectReferenceValue = restart;
        so.FindProperty("_titleButton").objectReferenceValue = title;
        so.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(root, ResultPrefabPath);
        PrefabUtility.UnloadPrefabContents(root);
    }

    private static GameObject CreateTitlePrefab(TMP_FontAsset font)
    {
        var root = new GameObject("TitleScreen", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(TitleScreen));
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;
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
        panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.8f);

        CreateText(panel.transform, "GameTitle", "ゲーム名(仮)", 96f, new Vector2(0f, 120f), font);
        Button start = CreateButton(panel.transform, "StartButton", "スタート", new Vector2(0f, -80f), font);

        var so = new SerializedObject(root.GetComponent<TitleScreen>());
        so.FindProperty("_panel").objectReferenceValue = panel;
        so.FindProperty("_startButton").objectReferenceValue = start;
        so.ApplyModifiedPropertiesWithoutUndo();

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, TitlePrefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static void CreateScene(GameObject titlePrefab)
    {
        AssetDatabase.CopyAsset(SourceScenePath, ScenePath);
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        GameFlow flow = Object.FindAnyObjectByType<GameFlow>();
        if (flow == null)
        {
            Debug.LogError("[タイトル確認] 元のシーンに GameFlow がありません。");
            return;
        }

        var so = new SerializedObject(flow);
        so.FindProperty("_requireStart").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();

        if (Object.FindAnyObjectByType<TitleScreen>() == null)
        {
            PrefabUtility.InstantiatePrefab(titlePrefab);
        }

        if (Object.FindAnyObjectByType<ResultScreen>() == null)
        {
            PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ResultPrefabPath));
        }

        if (Object.FindAnyObjectByType<EventSystem>() == null)
        {
            var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            eventSystem.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }

        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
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
        rect.sizeDelta = new Vector2(900f, size * 1.4f);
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
