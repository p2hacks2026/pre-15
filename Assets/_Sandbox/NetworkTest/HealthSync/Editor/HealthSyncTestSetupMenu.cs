using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

internal static class HealthSyncTestSetupMenu
{
    private const string MenuPath = "Tools/Network/Setup Health Sync Test";
    private const string ScenePath = "Assets/_Sandbox/NetworkTest/HealthSync/HealthSyncTest.unity";
    private const string UndoName = "HP同期検証の表示設定";
    private const string CanvasName = "HealthSyncCanvas";
    private const string TextName = "HealthText";

    [MenuItem(MenuPath, true)]
    private static bool CanSetupHealthSyncTest()
    {
        return !EditorApplication.isPlayingOrWillChangePlaymode &&
            PrefabStageUtility.GetCurrentPrefabStage() == null && SceneManager.GetActiveScene().path == ScenePath;
    }

    [MenuItem(MenuPath)]
    private static void SetupHealthSyncTest()
    {
        if (!CanSetupHealthSyncTest())
        {
            return;
        }

        var scene = SceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects();
        var panels = roots.SelectMany(root => root.GetComponentsInChildren<HealthSyncTestPanel>(true)).ToArray();
        if (panels.Length > 1)
        {
            Debug.LogWarning("HealthSyncTestPanel が複数あります。使用するパネルを1つにしてください。");
            return;
        }

        var panel = panels.SingleOrDefault();
        var display = panel == null ? null :
            new SerializedObject(panel).FindProperty("_display").objectReferenceValue as UnityEngine.UI.Text;
        Canvas canvas = null;
        if (display == null)
        {
            var objects = roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            var canvases = objects.Where(item => item.name == CanvasName).ToArray();
            var labels = objects.Where(item => item.name == TextName).ToArray();
            if (canvases.Length > 1 || labels.Length > 1)
            {
                Debug.LogWarning("HP表示用の同名オブジェクトが複数あります。使用する Text を Display に指定してください。");
                return;
            }
            if ((canvases.Length == 1 && !canvases[0].TryGetComponent(out canvas)) ||
                (labels.Length == 1 && !labels[0].TryGetComponent(out display)))
            {
                Debug.LogWarning("HP表示用の名前が別の種類のオブジェクトに使われています。Hierarchy を確認してください。");
                return;
            }
            if (display != null)
            {
                var parentCanvas = display.GetComponentInParent<Canvas>(true);
                if (parentCanvas == null || (canvas != null && canvas != parentCanvas))
                {
                    Debug.LogWarning("HealthText の親 Canvas を特定できません。HP表示用 Canvas の子に配置してください。");
                    return;
                }
                canvas = parentCanvas;
            }
            if (canvas == null && panel != null)
            {
                canvas = panel.GetComponentInParent<Canvas>(true);
            }
        }
        else if (!display.raycastTarget)
        {
            Debug.Log("HP同期検証の表示は設定済みです。", panel);
            return;
        }

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(UndoName);
        try
        {
            if (display == null)
            {
                if (canvas == null)
                {
                    canvas = CreateCanvas();
                }
                display = CreateText(canvas);
            }
            if (display.raycastTarget)
            {
                Undo.RecordObject(display, UndoName);
                display.raycastTarget = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(display);
            }
            if (panel == null)
            {
                panel = Undo.AddComponent<HealthSyncTestPanel>(canvas.gameObject);
            }
            var serializedPanel = new SerializedObject(panel);
            var property = serializedPanel.FindProperty("_display");
            if (property.objectReferenceValue == null)
            {
                property.objectReferenceValue = display;
                serializedPanel.ApplyModifiedProperties();
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(group);
            Debug.Log("HP同期検証の表示を設定しました。シーンを保存してください。", panel);
        }
        catch
        {
            Undo.RevertAllDownToGroup(group);
            throw;
        }
    }

    private static Canvas CreateCanvas()
    {
        var root = new GameObject(CanvasName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Undo.RegisterCreatedObjectUndo(root, UndoName);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // RelayのCanvasと同じ基準で拡縮し、表示専用なのでRaycasterは追加しない。
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(960f, 540f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        return canvas;
    }

    private static UnityEngine.UI.Text CreateText(Canvas canvas)
    {
        var child = new GameObject(TextName, typeof(RectTransform), typeof(UnityEngine.UI.Text));
        Undo.RegisterCreatedObjectUndo(child, UndoName);
        Undo.SetTransformParent(child.transform, canvas.transform, false, UndoName);
        // 上部のRelayパネルの下に余白を残し、下端に最大5人分の表示領域を確保する。
        var rect = (RectTransform)child.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.right;
        rect.pivot = new Vector2(0.5f, 0f);
        rect.offsetMin = new Vector2(16f, 12f);
        rect.offsetMax = new Vector2(-16f, 232f);
        var text = child.GetComponent<UnityEngine.UI.Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 18;
        text.alignment = TextAnchor.LowerLeft;
        text.color = Color.white;
        text.supportRichText = false;
        text.raycastTarget = false;
        return text;
    }
}
