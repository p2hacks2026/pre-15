using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>Issue #182 の一時ツール。検証用のコピーだけを編集し、確認後に本番へ反映する。</summary>
public static class StageMapIntegrationMenu
{
    private const string Menu = "Tools/Stage Map Integration/";
    private const string Folder = "Assets/_Sandbox/StageMapIntegration/";
    private const string ProductionPanel = "Assets/_Project/Prefabs/Stage/Panel_Mvp_0.prefab";
    private const string ProductionScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string ModelPath = "Assets/_Project/Art/Models/EscapeStage_Map.fbx";
    private const string PreviewPanel = Folder + "Panel_MapPreview.prefab";
    private const string PreviewScene = Folder + "StageMapPreview.unity";
    private const string VisualName = "CorridorVisual";
    private const float PanelLength = 10f;
    private const float StageLength = 120f;
    private const float RearVisualLength = 30f;
    private const string ForegroundName = "ForegroundFloor";
    private static readonly Color TemporaryBackground = new Color32(16, 20, 28, 255);

    [MenuItem(Menu + "Create Preview", false, 100)]
    public static void CreatePreview()
    {
        if (!Ready()) return;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel) != null ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(PreviewScene) != null)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel) == null ||
                AssetDatabase.LoadAssetAtPath<SceneAsset>(PreviewScene) == null)
            {
                Debug.LogError("[マップ統合] 検証アセットが一部だけ存在します。Unityで内容を確認してください。");
                return;
            }

            Scene existing = EditorSceneManager.OpenScene(PreviewScene, OpenSceneMode.Single);
            if (!CheckStage(existing, AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel), out _, out _) ||
                !TrySoloMode(existing, out SerializedObject _, out SerializedProperty mode) || !mode.boolValue)
            {
                Debug.LogError("[マップ統合] 既存の検証シーンの参照・ソロ設定が不正です。上書きしません。");
                return;
            }
            SoloPlayTestWindow.Open();
            return;
        }

        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(ProductionPanel);
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (source == null || model == null || AssetDatabase.LoadAssetAtPath<SceneAsset>(ProductionScene) == null)
        {
            Debug.LogError("[マップ統合] 元のパネル・モデル・本番シーンが見つかりません。");
            return;
        }
        Scene production = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
        if (!CheckStage(production, source, out _, out _) ||
            !TrySoloMode(production, out SerializedObject _, out SerializedProperty sourceMode) || sourceMode.boolValue ||
            FindDirectional(production) == null)
        {
            Debug.LogError("[マップ統合] 本番のステージ・ソロ設定・ライトが想定と異なります。");
            return;
        }
        if (!AssetDatabase.CopyAsset(ProductionPanel, PreviewPanel))
        {
            Debug.LogError("[マップ統合] 検証用Prefabを複製できませんでした。");
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(PreviewPanel);
        try
        {
            if (root.transform.Find(VisualName) != null)
                throw new InvalidOperationException("既に廊下モデルが組み込まれています。");

            // モデルだけを追加し、元の床・壁のColliderとルートは保持する。
            var visual = new GameObject(VisualName);
            visual.transform.SetParent(root.transform, false);
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(model, visual.transform);
            if (instance == null) throw new InvalidOperationException("モデルを配置できません。");
            foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            foreach (Camera camera in instance.GetComponentsInChildren<Camera>(true))
                camera.enabled = false;
            foreach (Light light in instance.GetComponentsInChildren<Light>(true))
                light.enabled = false;

            // 初期値のみ、長い軸をX方向へ向ける。実際の進行方向は人が確認する。
            Bounds initial = GetBounds(visual);
            if (initial.size.z > initial.size.x)
                visual.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            FitVisual(visual, PanelLength);
            foreach (Transform child in root.transform)
            {
                if (child.name == "Floor" || child.name == "BackWall" ||
                    child.name.StartsWith("Stripe_", StringComparison.Ordinal))
                    foreach (Renderer renderer in child.GetComponentsInChildren<Renderer>(true))
                        renderer.enabled = false;
            }
            PrefabUtility.SaveAsPrefabAsset(root, PreviewPanel, out bool saved);
            if (!saved) throw new InvalidOperationException("検証用Prefabを保存できません。");
        }
        catch (Exception exception)
        {
            Debug.LogError("[マップ統合] " + exception.Message);
            return;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        if (!EditorSceneManager.SaveScene(production, PreviewScene, true))
        {
            Debug.LogError("[マップ統合] 検証用シーンを複製できませんでした。");
            return;
        }
        Scene preview = EditorSceneManager.OpenScene(PreviewScene, OpenSceneMode.Single);
        GameObject panel = AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel);
        if (!CheckStage(preview, source, out SerializedObject stage, out SerializedProperty sequence) ||
            !TrySoloMode(preview, out SerializedObject network, out SerializedProperty soloMode) ||
            panel == null)
        {
            Debug.LogError("[マップ統合] 検証先の参照を設定できません。");
            return;
        }
        for (int i = 0; i < sequence.arraySize; i++)
            sequence.GetArrayElementAtIndex(i).objectReferenceValue = panel;
        stage.ApplyModifiedPropertiesWithoutUndo();
        soloMode.boolValue = true;
        network.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(stage.targetObject);
        PrefabUtility.RecordPrefabInstancePropertyModifications(network.targetObject);

        // 軽い初期調整。見た目に合わせて検証シーンのInspectorで変更できる。
        Light directional = FindDirectional(preview);
        if (directional != null)
        {
            directional.color = new Color(0.94f, 0.97f, 1f);
            directional.intensity = 1.1f;
            directional.shadowStrength = 0.85f;
        }
        EditorSceneManager.MarkSceneDirty(preview);
        if (!EditorSceneManager.SaveScene(preview))
        {
            Debug.LogError("[マップ統合] 検証シーンを保存できません。");
            return;
        }
        Debug.Log("[マップ統合] 検証環境を作成しました。Prefabの向き・床面・手前側の遮蔽物を確認してください。");
        SoloPlayTestWindow.Open();
    }

    [MenuItem(Menu + "Refresh Preview", false, 101)]
    public static void RefreshPreview()
    {
        if (!Ready()) return;
        GameObject panel = AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel);
        GameObject original = AssetDatabase.LoadAssetAtPath<GameObject>(ProductionPanel);
        if (panel == null || original == null || AssetDatabase.LoadAssetAtPath<SceneAsset>(PreviewScene) == null)
        {
            Debug.LogError("[マップ統合] 先にCreate Previewを実行してください。");
            return;
        }

        Scene old = EditorSceneManager.OpenScene(PreviewScene, OpenSceneMode.Single);
        if (!CheckStage(old, panel, out SerializedObject oldStage, out _) ||
            !TrySoloMode(old, out _, out SerializedProperty oldMode) || !oldMode.boolValue ||
            !TryCaptureAppearance(old, oldStage, out Appearance appearance))
        {
            Debug.LogError("[マップ統合] 既存の検証シーンの設定を取得できません。上書きしません。");
            return;
        }
        if (!EditorUtility.DisplayDialog("検証シーンの更新",
            "調整済みPrefab、パネル長・枚数、背景色、カメラ構図、ライト、環境光、後方パネル数を保持します。その他のシーン編集は最新の本番シーンで置き換えます。",
            "更新する", "キャンセル")) return;

        Scene production = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
        if (!CheckStage(production, original, out SerializedObject stage, out SerializedProperty sequence) ||
            !TrySoloMode(production, out SerializedObject network, out SerializedProperty mode) || mode.boolValue ||
            !CanApplyAppearance(production, stage))
        {
            Debug.LogError("[マップ統合] 本番シーンの設定が想定と異なります。上書きしません。");
            return;
        }
        // 元シーンには一切保存しない。コピー先を開いてから検証用参照を設定する。
        if (!EditorSceneManager.SaveScene(production, PreviewScene, true))
        {
            Debug.LogError("[マップ統合] 検証シーンの更新に失敗しました。");
            return;
        }
        Scene preview = EditorSceneManager.OpenScene(PreviewScene, OpenSceneMode.Single);
        if (!CheckStage(preview, original, out stage, out sequence) ||
            !TrySoloMode(preview, out network, out mode) || !CanApplyAppearance(preview, stage))
        {
            Debug.LogError("[マップ統合] 複製先の設定に失敗しました。Git差分を確認してください。");
            return;
        }
        SetPanelLayout(stage, panel, appearance.PanelLength);
        mode.boolValue = true;
        network.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(stage.targetObject);
        PrefabUtility.RecordPrefabInstancePropertyModifications(network.targetObject);
        ApplyAppearance(preview, stage, appearance);
        EditorSceneManager.MarkSceneDirty(preview);
        if (!EditorSceneManager.SaveScene(preview))
        {
            Debug.LogError("[マップ統合] 検証シーンの保存に失敗しました。");
            return;
        }
        Debug.Log("[マップ統合] 調整内容を維持して検証シーンを更新しました。");
        SoloPlayTestWindow.Open();
    }

    [MenuItem(Menu + "Apply Temporary Settings", false, 102)]
    public static void ApplyTemporarySettings()
    {
        if (!Ready()) return;
        GameObject panel = AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel);
        if (panel == null || AssetDatabase.LoadAssetAtPath<SceneAsset>(PreviewScene) == null)
        {
            Debug.LogError("[マップ統合] 先にCreate Previewを実行してください。");
            return;
        }
        Scene preview = EditorSceneManager.OpenScene(PreviewScene, OpenSceneMode.Single);
        if (!CheckStage(preview, panel, out SerializedObject stage, out _) ||
            !TrySoloMode(preview, out _, out SerializedProperty mode) || !mode.boolValue ||
            !TryCaptureAppearance(preview, stage, out Appearance appearance))
        {
            Debug.LogError("[マップ統合] 検証シーンの設定が想定と異なります。");
            return;
        }
        appearance.RearCount = Mathf.CeilToInt(RearVisualLength / appearance.PanelLength);
        appearance.CameraFlags = CameraClearFlags.SolidColor;
        appearance.Background = TemporaryBackground;
        appearance.LightIntensity = 0.8f;
        appearance.ShadowStrength = 0.65f;
        ApplyAppearance(preview, stage, appearance);
        EditorSceneManager.MarkSceneDirty(preview);
        if (!EditorSceneManager.SaveScene(preview))
        {
            Debug.LogError("[マップ統合] 検証シーンの保存に失敗しました。");
            return;
        }
        Debug.Log("[マップ統合] 後方パネル・背景色・ライトの暫定設定を反映しました。Prefabは変更していません。");
        SoloPlayTestWindow.Open();
    }

    [MenuItem(Menu + "Fit Model", false, 103)]
    public static void FitModel()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        // Prefab Modeで向きを手動調整した後にも使える。
        var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
        if (prefabStage == null || prefabStage.assetPath != PreviewPanel)
        {
            var panel = AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel);
            if (panel != null) AssetDatabase.OpenAsset(panel);
            Debug.Log("[マップ統合] 検証用Prefabを開き、CorridorVisualの向きを確認してからFit Modelを実行してください。");
            return;
        }
        Transform visual = prefabStage.prefabContentsRoot.transform.Find(VisualName);
        if (visual == null)
        {
            Debug.LogError("[マップ統合] CorridorVisualが見つかりません。");
            return;
        }
        try
        {
            Undo.RecordObject(visual, "Fit Corridor Model");
            FitVisual(visual.gameObject, GetPrefabPanelLength(prefabStage.prefabContentsRoot));
            EditorSceneManager.MarkSceneDirty(prefabStage.scene);
            Selection.activeGameObject = visual.gameObject;
        }
        catch (Exception exception)
        {
            Debug.LogError("[マップ統合] " + exception.Message);
        }
    }

    [MenuItem(Menu + "Add Foreground Floor", false, 104)]
    public static void AddForegroundFloor()
    {
        if (!Ready()) return;
        GameObject preview = AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel);
        if (preview == null || preview.transform.Find(VisualName) == null)
        {
            Debug.LogError("[マップ統合] 先にCreate Previewで廊下を配置してください。");
            return;
        }
        // 再実行時は調整済みの床を上書きしない。
        const string floorName = ForegroundName;
        if (preview.transform.Find(floorName) != null)
        {
            AssetDatabase.OpenAsset(preview);
            Debug.Log("[マップ統合] ForegroundFloorは配置済みです。Prefab Modeで調整してください。");
            return;
        }

        // 既存の本番用マテリアルを再利用する。共有素材の設定は変更しない。
        Material material = AssetDatabase.LoadAssetAtPath<Material>(
            "Assets/_Project/Art/Materials/M_Mvp_Wall.mat");
        if (material == null)
        {
            Debug.LogError("[マップ統合] 手前の床用マテリアルが見つかりません。");
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(PreviewPanel);
        try
        {
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = floorName;
            floor.transform.SetParent(root.transform, false);
            // カメラ側（-Z）にのみ追加する。通常の床や当たり判定は変更しない。
            float factor = GetPrefabPanelLength(root) / PanelLength;
            floor.transform.localPosition = new Vector3(PanelLength * 0.5f, -0.25f, -5.5f) * factor;
            floor.transform.localRotation = Quaternion.identity;
            floor.transform.localScale = new Vector3(PanelLength, 0.3f, 7f) * factor;
            Object.DestroyImmediate(floor.GetComponent<BoxCollider>());
            MeshRenderer renderer = floor.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            PrefabUtility.SaveAsPrefabAsset(root, PreviewPanel, out bool saved);
            if (!saved) throw new InvalidOperationException("検証用Prefabの保存に失敗しました。");
        }
        catch (Exception exception)
        {
            Debug.LogError("[マップ統合] " + exception.Message);
            return;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        Debug.Log("[マップ統合] 手前の床を追加しました。ソロモードで見た目を確認してください。");
    }

    [MenuItem(Menu + "Scale Map/1x", false, 105)]
    public static void ScaleMap1() => ScaleMap(1f);

    [MenuItem(Menu + "Scale Map/1.5x", false, 106)]
    public static void ScaleMap15() => ScaleMap(1.5f);

    [MenuItem(Menu + "Scale Map/2x", false, 107)]
    public static void ScaleMap2() => ScaleMap(2f);

    private static void ScaleMap(float factor)
    {
        if (!Ready()) return;
        GameObject panel = AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel);
        if (panel == null || panel.transform.Find(VisualName) == null ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(PreviewScene) == null)
        {
            Debug.LogError("[マップ統合] 先に検証環境を作成してください。");
            return;
        }
        Scene preview = EditorSceneManager.OpenScene(PreviewScene, OpenSceneMode.Single);
        if (!CheckStage(preview, panel, out SerializedObject stage, out _) ||
            !TrySoloMode(preview, out _, out SerializedProperty mode) || !mode.boolValue ||
            !TryCaptureAppearance(preview, stage, out Appearance appearance))
        {
            Debug.LogError("[マップ統合] 検証シーンの設定が想定と異なります。");
            return;
        }
        float targetLength = PanelLength * factor;
        float currentLength = appearance.PanelLength;
        if (!Mathf.Approximately(GetPrefabPanelLength(panel), currentLength))
        {
            Debug.LogError("[マップ統合] Prefabとシーンのパネル長が一致しません。Git差分を確認してください。");
            return;
        }
        if (Mathf.Approximately(targetLength, currentLength))
        {
            Debug.Log("[マップ統合] 指定の倍率は既に適用されています。");
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(PreviewPanel);
        try
        {
            // 全子オブジェクトを原点（X始端・床面Y=0・Z中心）から等比拡大する。
            // ルートを単位Scaleのまま維持するので、生成位置とゲーム側の座標系は変わらない。
            float ratio = targetLength / currentLength;
            foreach (Transform child in root.transform)
            {
                child.localPosition *= ratio;
                child.localScale *= ratio;
            }
            Transform foreground = root.transform.Find(ForegroundName);
            if (foreground != null) foreground.gameObject.SetActive(factor <= 1f);

            PrefabUtility.SaveAsPrefabAsset(root, PreviewPanel, out bool saved);
            if (!saved) throw new InvalidOperationException("検証用Prefabの保存に失敗しました。");
        }
        catch (Exception exception)
        {
            Debug.LogError("[マップ統合] " + exception.Message);
            return;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        panel = AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel);
        appearance.PanelLength = targetLength;
        if (appearance.RearCount > 0)
            appearance.RearCount = Mathf.CeilToInt(RearVisualLength / targetLength);
        SetPanelLayout(stage, panel, targetLength);
        ApplyAppearance(preview, stage, appearance);
        EditorSceneManager.MarkSceneDirty(preview);
        if (!EditorSceneManager.SaveScene(preview))
        {
            Debug.LogError("[マップ統合] 検証シーンの保存に失敗しました。PrefabとシーンのGit差分を確認してください。");
            return;
        }
        Debug.Log("[マップ統合] " + factor + "倍、パネル長 " + targetLength +
            "m、枚数 " + Mathf.RoundToInt(StageLength / targetLength) + "、全長120m。");
        SoloPlayTestWindow.Open();
    }

    [MenuItem(Menu + "Toggle Foreground Floor", false, 108)]
    public static void ToggleForegroundFloor()
    {
        if (!Ready()) return;
        GameObject panel = AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel);
        if (panel == null || panel.transform.Find(ForegroundName) == null)
        {
            Debug.LogWarning("[マップ統合] 手前の仮床がありません。");
            return;
        }
        GameObject root = PrefabUtility.LoadPrefabContents(PreviewPanel);
        try
        {
            GameObject floor = root.transform.Find(ForegroundName).gameObject;
            floor.SetActive(!floor.activeSelf);
            PrefabUtility.SaveAsPrefabAsset(root, PreviewPanel, out bool saved);
            if (!saved) throw new InvalidOperationException("検証用Prefabの保存に失敗しました。");
            Debug.Log("[マップ統合] 手前の仮床: " + (floor.activeSelf ? "表示" : "非表示"));
        }
        catch (Exception exception)
        {
            Debug.LogError("[マップ統合] " + exception.Message);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    [MenuItem(Menu + "Apply to Production", false, 109)]
    public static void ApplyToProduction()
    {
        if (!Ready()) return;
        GameObject panel = AssetDatabase.LoadAssetAtPath<GameObject>(PreviewPanel);
        GameObject original = AssetDatabase.LoadAssetAtPath<GameObject>(ProductionPanel);
        if (panel == null || original == null || AssetDatabase.LoadAssetAtPath<SceneAsset>(PreviewScene) == null ||
            panel.transform.Find(VisualName) == null)
        {
            Debug.LogError("[マップ統合] 検証環境を先に作成してください。");
            return;
        }

        // 本番から検証専用アセットを参照させない。
        if (AssetDatabase.GetDependencies(PreviewPanel, true)
            .Any(path => path != PreviewPanel && path.StartsWith("Assets/_Sandbox/", StringComparison.Ordinal)))
        {
            Debug.LogError("[マップ統合] 検証用PrefabにSandbox依存があります。本番反映を中止します。");
            return;
        }
        Scene preview = EditorSceneManager.OpenScene(PreviewScene, OpenSceneMode.Single);
        if (!CheckStage(preview, panel, out SerializedObject previewStage, out _) ||
            !TrySoloMode(preview, out SerializedObject _, out SerializedProperty mode) || !mode.boolValue)
        {
            Debug.LogError("[マップ統合] 検証シーンの参照・ソロ設定が不正です。");
            return;
        }
        if (!TryCaptureAppearance(preview, previewStage, out Appearance appearance) ||
            !Mathf.Approximately(GetPrefabPanelLength(panel), appearance.PanelLength))
        {
            Debug.LogError("[マップ統合] 検証用の外観設定を取得できません。");
            return;
        }
        if (!EditorUtility.DisplayDialog("本番マップへの反映",
            "ソロ検証が完了し、現在の本番Prefabを置き換えてよいことを確認してください。\n" +
            "検証用Prefabの見た目、パネル長・枚数、後方パネル数、カメラ背景・構図、Directional Light・環境光を本番へ反映します。",
            "本番へ反映", "キャンセル")) return;

        Scene production = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
        if (!CheckStage(production, original, out SerializedObject productionStage, out _) ||
            !TrySoloMode(production, out SerializedObject _, out SerializedProperty productionMode) ||
            productionMode.boolValue || !CanApplyAppearance(production, productionStage))
        {
            Debug.LogError("[マップ統合] 本番設定が想定と異なります。反映を中止します。");
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(PreviewPanel);
        try
        {
            // 既存の本番パス・GUID・ルート名を維持し、元の子名も変更しない。
            root.name = original.name;
            if (root.transform.localPosition != Vector3.zero ||
                root.transform.localRotation != Quaternion.identity ||
                root.transform.localScale != Vector3.one)
                throw new InvalidOperationException("パネルのルートTransformが変更されています。");
            PrefabUtility.SaveAsPrefabAsset(root, ProductionPanel, out bool saved);
            if (!saved) throw new InvalidOperationException("本番Prefabを保存できません。");
        }
        catch (Exception exception)
        {
            Debug.LogError("[マップ統合] " + exception.Message + "。Git差分を確認してください。");
            return;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        original = AssetDatabase.LoadAssetAtPath<GameObject>(ProductionPanel);
        if (!CheckStage(production, original, out _, out _))
        {
            Debug.LogError("[マップ統合] 本番Prefabの参照が変化しました。シーンを保存せずGit差分を確認してください。");
            return;
        }
        SetPanelLayout(productionStage, original, appearance.PanelLength);
        ApplyAppearance(production, productionStage, appearance);
        EditorSceneManager.MarkSceneDirty(production);
        if (!EditorSceneManager.SaveScene(production))
        {
            Debug.LogError("[マップ統合] 本番シーンの保存に失敗しました。Git差分を確認してください。");
            return;
        }
        Debug.Log("[マップ統合] 本番反映完了。参照とGit差分を確認し、ソロモードで最終確認してください。");
    }

    // シーンをまたいで保持するのは外観に必要な値だけ。シーン上の参照は保持しない。
    private struct Appearance
    {
        public float PanelLength;
        public int RearCount;
        public CameraClearFlags CameraFlags;
        public Color Background;
        public StageMapCameraSettingsWindow.CameraSettings CameraComposition;
        public Color LightColor;
        public float LightIntensity;
        public Quaternion LightRotation;
        public LightShadows Shadows;
        public float ShadowStrength;
        public UnityEngine.Rendering.AmbientMode AmbientMode;
        public Color AmbientSky;
        public Color AmbientEquator;
        public Color AmbientGround;
        public float AmbientIntensity;
    }

    private static Camera FindMainCamera(Scene scene)
    {
        var cameras = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
            .Where(camera => camera.CompareTag("MainCamera")).ToArray();
        return cameras.Length == 1 ? cameras[0] : null;
    }

    private static bool CanApplyAppearance(Scene scene, SerializedObject stage)
    {
        return stage.FindProperty("_rearVisualPanelCount") != null &&
            StageMapCameraSettingsWindow.TryRead(FindMainCamera(scene), out _) &&
            FindDirectional(scene) != null;
    }

    private static bool TryCaptureAppearance(Scene scene, SerializedObject stage, out Appearance appearance)
    {
        appearance = default;
        if (!CanApplyAppearance(scene, stage)) return false;
        Camera camera = FindMainCamera(scene);
        Light light = FindDirectional(scene);
        if (!StageMapCameraSettingsWindow.TryRead(camera, out var composition)) return false;
        appearance = new Appearance
        {
            PanelLength = stage.FindProperty("_panelLength").floatValue,
            RearCount = stage.FindProperty("_rearVisualPanelCount").intValue,
            CameraFlags = camera.clearFlags,
            Background = camera.backgroundColor,
            CameraComposition = composition,
            LightColor = light.color,
            LightIntensity = light.intensity,
            LightRotation = light.transform.rotation,
            Shadows = light.shadows,
            ShadowStrength = light.shadowStrength,
            AmbientMode = RenderSettings.ambientMode,
            AmbientSky = RenderSettings.ambientSkyColor,
            AmbientEquator = RenderSettings.ambientEquatorColor,
            AmbientGround = RenderSettings.ambientGroundColor,
            AmbientIntensity = RenderSettings.ambientIntensity
        };
        return true;
    }

    private static void ApplyAppearance(Scene scene, SerializedObject stage, Appearance appearance)
    {
        stage.Update();
        stage.FindProperty("_rearVisualPanelCount").intValue = Mathf.Max(0, appearance.RearCount);
        stage.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(stage.targetObject);
        Camera camera = FindMainCamera(scene);
        camera.clearFlags = appearance.CameraFlags;
        camera.backgroundColor = appearance.Background;
        StageMapCameraSettingsWindow.Apply(camera, appearance.CameraComposition);
        PrefabUtility.RecordPrefabInstancePropertyModifications(camera);
        Light light = FindDirectional(scene);
        light.color = appearance.LightColor;
        light.intensity = appearance.LightIntensity;
        light.transform.rotation = appearance.LightRotation;
        light.shadows = appearance.Shadows;
        light.shadowStrength = appearance.ShadowStrength;
        PrefabUtility.RecordPrefabInstancePropertyModifications(light);
        PrefabUtility.RecordPrefabInstancePropertyModifications(light.transform);
        RenderSettings.ambientMode = appearance.AmbientMode;
        RenderSettings.ambientSkyColor = appearance.AmbientSky;
        RenderSettings.ambientEquatorColor = appearance.AmbientEquator;
        RenderSettings.ambientGroundColor = appearance.AmbientGround;
        RenderSettings.ambientIntensity = appearance.AmbientIntensity;
    }

    private static bool Ready()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
        if (PrefabStageUtility.GetCurrentPrefabStage() != null)
        {
            Debug.LogWarning("[マップ統合] Prefab Modeを保存して閉じてください。");
            return false;
        }
        return EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
    }

    private static bool CheckStage(Scene scene, GameObject expectedPanel,
        out SerializedObject stage, out SerializedProperty sequence)
    {
        stage = null;
        sequence = null;
        if (expectedPanel == null) return false;
        var generators = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<StageGenerator>(true)).ToArray();
        if (generators.Length != 1) return false;
        stage = new SerializedObject(generators[0]);
        sequence = stage.FindProperty("_sequence");
        var length = stage.FindProperty("_panelLength");
        if (length == null || !IsSupportedLength(length.floatValue) ||
            sequence == null || sequence.arraySize != Mathf.RoundToInt(StageLength / length.floatValue)) return false;
        for (int i = 0; i < sequence.arraySize; i++)
            if (sequence.GetArrayElementAtIndex(i).objectReferenceValue != expectedPanel) return false;
        return true;
    }

    private static bool IsSupportedLength(float length) =>
        Mathf.Approximately(length, PanelLength) ||
        Mathf.Approximately(length, PanelLength * 1.5f) ||
        Mathf.Approximately(length, PanelLength * 2f);

    private static float GetPrefabPanelLength(GameObject panel)
    {
        // 元の床は幅・長さの基準として残っている。描画モデルの継ぎ目用の重なりを含めない。
        Transform floor = panel.transform.Find("Floor");
        return floor != null ? Mathf.Abs(floor.localScale.x) : 0f;
    }

    private static void SetPanelLayout(SerializedObject stage, GameObject panel, float length)
    {
        stage.Update();
        SerializedProperty sequence = stage.FindProperty("_sequence");
        stage.FindProperty("_panelLength").floatValue = length;
        sequence.arraySize = Mathf.RoundToInt(StageLength / length);
        for (int i = 0; i < sequence.arraySize; i++)
            sequence.GetArrayElementAtIndex(i).objectReferenceValue = panel;
        stage.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(stage.targetObject);
    }

    private static bool TrySoloMode(Scene scene, out SerializedObject network, out SerializedProperty mode)
    {
        network = null;
        mode = null;
        var components = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RunnerNetworkSync>(true)).ToArray();
        if (components.Length != 1) return false;
        network = new SerializedObject(components[0]);
        mode = network.FindProperty("_soloMode");
        return mode != null;
    }

    private static Light FindDirectional(Scene scene)
    {
        var lights = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Light>(true))
            .Where(light => light.type == LightType.Directional && light.name == "Directional Light").ToArray();
        return lights.Length == 1 ? lights[0] : null;
    }

    private static Bounds GetBounds(GameObject visual)
    {
        var renderers = visual.GetComponentsInChildren<Renderer>(true)
            .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
        if (renderers.Length == 0) throw new InvalidOperationException("有効なRendererがありません。");
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
        if (bounds.size.x <= 0.0001f || float.IsNaN(bounds.size.x) || float.IsInfinity(bounds.size.x))
            throw new InvalidOperationException("モデルのX方向の寸法が不正です。");
        return bounds;
    }

    private static void FitVisual(GameObject visual, float length)
    {
        // 長さだけを基準に等比拡縮する。床面・幅・高さは実際のモデルを見て手動調整する。
        Bounds bounds = GetBounds(visual);
        if (!IsSupportedLength(length)) throw new InvalidOperationException("パネル長が不正です。");
        visual.transform.localScale *= length / bounds.size.x;
        bounds = GetBounds(visual);
        Vector3 target = visual.transform.parent.TransformPoint(new Vector3(0f, 0f, 0f));
        visual.transform.position += target - new Vector3(bounds.min.x, bounds.min.y, bounds.center.z);
        Debug.Log("[マップ統合] モデル寸法: " + bounds.size.ToString("F2") +
            "。床面・手前の壁・接続部はGameビューで確認してください。");
    }
}
