using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Issue #182 の検証用カメラ調整。Play中は実行中のシーンだけを変更し、保存は停止後に行う。</summary>
public sealed class StageMapCameraSettingsWindow : EditorWindow
{
    private const string PreviewScene = "Assets/_Sandbox/StageMapIntegration/StageMapPreview.unity";
    private const string PendingKey = "p2hacks2026.pre-15.StageMapIntegration.CameraSettings";

    [Serializable]
    internal struct CameraSettings
    {
        public Vector3 Offset;
        public float LookHeight;
        public float HorizontalPosition;
        public float FieldOfView;

        public static CameraSettings Recommended => new CameraSettings
        {
            Offset = new Vector3(0f, 3f, -10f),
            LookHeight = 1.5f,
            HorizontalPosition = 0.65f,
            FieldOfView = 60f
        };
    }

    [MenuItem("Tools/Stage Map Integration/Camera Settings", false, 108)]
    public static void Open() => GetWindow<StageMapCameraSettingsWindow>("Map Camera");

    [InitializeOnLoadMethod]
    private static void RegisterPlayModeCallback()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode && HasPending)
            SavePending();
    }

    private static bool HasPending => !string.IsNullOrEmpty(SessionState.GetString(PendingKey, ""));

    private static Camera FindPreviewCamera()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || scene.path != PreviewScene ||
            PrefabStageUtility.GetCurrentPrefabStage() != null) return null;
        var cameras = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
            .Where(camera => camera.CompareTag("MainCamera") &&
                camera.GetComponent<SideViewCamera>() != null).ToArray();
        return cameras.Length == 1 ? cameras[0] : null;
    }

    internal static bool TryRead(Camera camera, out CameraSettings settings)
    {
        settings = default;
        if (camera == null) return false;
        SideViewCamera view = camera.GetComponent<SideViewCamera>();
        if (view == null) return false;
        var serialized = new SerializedObject(view);
        var offset = serialized.FindProperty("_offset");
        var lookHeight = serialized.FindProperty("_lookHeightOffset");
        var horizontal = serialized.FindProperty("_horizontalPosition");
        if (offset == null || lookHeight == null || horizontal == null) return false;
        settings = new CameraSettings
        {
            Offset = offset.vector3Value,
            LookHeight = lookHeight.floatValue,
            HorizontalPosition = horizontal.floatValue,
            FieldOfView = camera.fieldOfView
        };
        return true;
    }

    internal static void Apply(Camera camera, CameraSettings settings)
    {
        SideViewCamera view = camera.GetComponent<SideViewCamera>();
        var serialized = new SerializedObject(view);
        serialized.FindProperty("_offset").vector3Value = settings.Offset;
        serialized.FindProperty("_lookHeightOffset").floatValue = settings.LookHeight;
        serialized.FindProperty("_horizontalPosition").floatValue = settings.HorizontalPosition;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        camera.fieldOfView = settings.FieldOfView;
        if (!EditorApplication.isPlaying)
        {
            PrefabUtility.RecordPrefabInstancePropertyModifications(view);
            PrefabUtility.RecordPrefabInstancePropertyModifications(camera);
            EditorSceneManager.MarkSceneDirty(camera.gameObject.scene);
        }
    }

    private static bool SavePending()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || !HasPending) return false;
        Camera camera = FindPreviewCamera();
        if (!TryRead(camera, out _))
        {
            Debug.LogWarning("[マップ統合] カメラ設定を保留しています。StageMapPreviewを開いて保存してください。");
            return false;
        }
        var settings = JsonUtility.FromJson<CameraSettings>(SessionState.GetString(PendingKey, ""));
        Apply(camera, settings);
        if (!EditorSceneManager.SaveScene(camera.gameObject.scene))
        {
            Debug.LogError("[マップ統合] カメラ設定の保存に失敗しました。設定は保留しています。");
            return false;
        }
        SessionState.EraseString(PendingKey);
        Debug.Log("[マップ統合] カメラ設定を検証シーンに保存しました。");
        return true;
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("マップ・カメラ調整", EditorStyles.boldLabel);
        Camera camera = FindPreviewCamera();
        if (!TryRead(camera, out CameraSettings settings))
        {
            EditorGUILayout.HelpBox("StageMapPreview.unityを開いてください。本番シーンは直接変更しません。", MessageType.Info);
            return;
        }

        EditorGUILayout.HelpBox(EditorApplication.isPlaying
            ? "Gameビューを見ながら調整できます。保存を押すと停止後に検証シーンへ書き戻します。"
            : "Playしてから調整すると実際の画面で確認できます。変更は検証シーンのみが対象です。", MessageType.Info);

        if (HasPending && !EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorGUILayout.HelpBox("Play中に保存した設定があります。", MessageType.Warning);
            if (GUILayout.Button("保留中の設定を保存"))
            {
                SavePending();
                return;
            }
        }

        EditorGUI.BeginChangeCheck();
        settings.Offset.y = EditorGUILayout.Slider("カメラの高さ (m)", settings.Offset.y, 0f, 6f);
        settings.Offset.z = -EditorGUILayout.Slider("カメラの距離 (m)", -settings.Offset.z, 5f, 20f);
        settings.LookHeight = EditorGUILayout.Slider("注視点の高さ補正 (m)", settings.LookHeight, -2f, 4f);
        settings.HorizontalPosition = EditorGUILayout.Slider("列の水平位置 (%)",
            settings.HorizontalPosition * 100f, 25f, 75f) / 100f;
        settings.FieldOfView = EditorGUILayout.Slider("Field of View", settings.FieldOfView, 30f, 90f);
        if (EditorGUI.EndChangeCheck()) Apply(camera, settings);

        EditorGUILayout.Space();
        if (GUILayout.Button("推奨初期値に戻す"))
        {
            settings = CameraSettings.Recommended;
            Apply(camera, settings);
        }
        if (GUILayout.Button(EditorApplication.isPlaying ? "現在の設定を保存（停止後に反映）" : "検証シーンに保存"))
        {
            SessionState.SetString(PendingKey, JsonUtility.ToJson(settings));
            if (EditorApplication.isPlaying)
                Debug.Log("[マップ統合] 現在のカメラ設定を保存予約しました。Playを停止してください。");
            else
                SavePending();
        }
        if (HasPending)
            EditorGUILayout.HelpBox("保存予約済み。さらに調整した場合は、もう一度保存を押してください。", MessageType.Info);
    }
}
