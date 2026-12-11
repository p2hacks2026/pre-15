using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>#161の一時設定ツール。開いている対象シーンだけに表示を追加する。</summary>
public static class GameStartUISetup
{
    private const string MainScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SoloScene = "Assets/_Sandbox/SoloPlayTest/SoloPlayTest.unity";
    private const string RootName = "GameStartUI";
    // 最新のHUDで使用している既存フォント。
    private const string FontGuid = "678ee9de42967874a829574a2459893b";

    [MenuItem("Tools/P2HACKS/#161 Apply Game Start UI")]
    private static void Apply()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            (scene.path != MainScene && scene.path != SoloScene))
        {
            EditorUtility.DisplayDialog("#161", "Playを停止し、EscapeStageまたはSoloPlayTestを開いてください。", "OK");
            return;
        }

        var existing = scene.GetRootGameObjects().FirstOrDefault(root => root.name == RootName);
        if (existing != null)
        {
            Selection.activeGameObject = existing;
            EditorUtility.DisplayDialog("#161", "GameStartUIが既にあります。重複して追加しません。", "OK");
            return;
        }

        var network = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RunnerNetworkSync>(true)).FirstOrDefault();
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(FontGuid));
        if (network == null || font == null)
        {
            Debug.LogError("[#161] RunnerNetworkSyncまたは既存の日本語フォントが見つかりません。");
            return;
        }

        var root = new GameObject(RootName, typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GameStartUI));
        Undo.RegisterCreatedObjectUndo(root, "#161 開始UIを追加");
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 300;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var prompt = CreateLabel(root.transform, font, "Prompt", GameStartCondition.Word + "！", 100f, 40f);
        var progress = CreateLabel(root.transform, font, "Progress", "0 / 4", 48f, -55f);

        var serialized = new SerializedObject(root.GetComponent<GameStartUI>());
        serialized.FindProperty("_network").objectReferenceValue = network;
        serialized.FindProperty("_prompt").objectReferenceValue = prompt;
        serialized.FindProperty("_progress").objectReferenceValue = progress;
        serialized.ApplyModifiedProperties();
        prompt.gameObject.SetActive(false);
        progress.gameObject.SetActive(false);
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = root;
        Debug.Log("[#161] 開始UIを追加しました。シーンを保存してください。", root);
    }

    private static TextMeshProUGUI CreateLabel(Transform parent, TMP_FontAsset font,
        string name, string value, float size, float y)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, y);
        rect.sizeDelta = new Vector2(1000f, 140f);
        var label = go.GetComponent<TextMeshProUGUI>();
        label.font = font;
        label.text = value;
        label.fontSize = size;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.raycastTarget = false;
        return label;
    }
}
