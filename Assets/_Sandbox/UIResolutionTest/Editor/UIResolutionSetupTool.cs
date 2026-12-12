using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Pre15.Editor
{
    /// <summary>
    /// Issue #216 専用。一時的な検証・適用ツール。
    /// </summary>
    internal static class UIResolutionSetupTool
    {
        private const string Menu = "Tools/Issue 216/UI Resolution/";
        private const string ProductionScene = "Assets/_Project/Scenes/EscapeStage.unity";
        private const string ProductionPrefabs = "Assets/_Project/Prefabs/UI";
        private const string SandboxRoot = "Assets/_Sandbox/UIResolutionTest";
        private const string SandboxScene = SandboxRoot + "/UIResolutionTest.unity";
        private const string SandboxPrefabs = SandboxRoot + "/Prefabs";
        private static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);
        // 1920×1080の領域内で、左端の距離と右端のゴール表示を含めて中央に収める。
        private static readonly Vector2 ProgressTrackMin = new Vector2(390f / 1920f, 0.855f);
        private static readonly Vector2 ProgressTrackMax = new Vector2(1420f / 1920f, 0.88f);
        private const string TeamMarkerPath = "Assets/_Project/Art/Sprites/UI/HUD/HUDTeamMarker.png";
        private static readonly Vector2 ApproachMin = new Vector2(0.57f, 0.555f);
        private static readonly Vector2 ApproachMax = new Vector2(0.87f, 0.765f);
        private static readonly Vector2 WaitingMin = new Vector2(0.32f, 0.505f);
        private static readonly Vector2 WaitingMax = new Vector2(0.68f, 0.765f);
        private static readonly string[] PrefabNames =
        {
            "TitleScreen", "RoomWaitingScreen", "SettingsScreen", "HUD", "ResultScreen"
        };

        [MenuItem(Menu + "1. Create Test Environment", false, 10)]
        private static void CreateTestEnvironment()
        {
            RunEditorAction(() =>
            {
                if (AssetDatabase.LoadMainAssetAtPath(SandboxScene) != null ||
                    AssetDatabase.IsValidFolder(SandboxPrefabs))
                    throw new InvalidOperationException(
                        "検証環境または作成途中のファイルが既に存在します。上書きしません。\n" +
                        "作成失敗後に再実行する場合は、本番シーンを開き、Projectウィンドウで " +
                        SandboxScene + " と " + SandboxPrefabs +
                        " のうち存在する生成物のみを削除してください。Editorフォルダは残してください。");

                if (!EditorUtility.DisplayDialog("UI検証環境の作成",
                    "本番シーンと5つのUI Prefabを検証用に複製します。現在のシーンは保存してください。",
                    "作成", "キャンセル")) return;
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                RequireSavedScenes();
                RequirePrefabs(ProductionPrefabs);
                // 元Prefabの名前検査を先に行い、失敗時に複製を残さない。
                foreach (string name in PrefabNames)
                    RequireUniqueSiblingNames(AssetDatabase.LoadAssetAtPath<GameObject>(
                        PrefabPath(ProductionPrefabs, name)));
                if (!AssetDatabase.IsValidFolder(SandboxRoot))
                    throw new InvalidOperationException("検証用フォルダが見つかりません。");

                // 複製はUnityのAPIで行い、元のアセットは変更しない。
                AssetDatabase.CreateFolder(SandboxRoot, "Prefabs");
                var replacements = new Dictionary<string, GameObject>();
                foreach (string name in PrefabNames)
                {
                    string source = PrefabPath(ProductionPrefabs, name);
                    string destination = PrefabPath(SandboxPrefabs, name);
                    if (!AssetDatabase.CopyAsset(source, destination))
                        throw new InvalidOperationException("Prefabの複製に失敗: " + source);
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(destination);
                    if (asset == null) throw new InvalidOperationException("Prefabを読み込めません: " + destination);
                    RequireUniqueSiblingNames(asset);
                    replacements.Add(source, asset);
                }
                if (!AssetDatabase.CopyAsset(ProductionScene, SandboxScene))
                    throw new InvalidOperationException("検証シーンの複製に失敗しました。");

                Scene scene = EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
                var instances = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Select(t => t.gameObject)
                    .Where(PrefabUtility.IsOutermostPrefabInstanceRoot)
                    .Where(go => replacements.ContainsKey(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go)))
                    .ToArray();

                foreach (string source in replacements.Keys)
                    if (!instances.Any(go => PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go) == source))
                        throw new InvalidOperationException("対象Prefabのシーン内インスタンスが見つかりません: " + source);

                // シーン側の追加オブジェクトも含め、置換前の階層・コンポーネント・参照を記録する。
                var hierarchy = instances.SelectMany(go => go.GetComponentsInChildren<Transform>(true))
                    .ToDictionary(t => t, t => (parent: t.parent, name: t.name, sibling: t.GetSiblingIndex()));
                var components = instances.SelectMany(go => go.GetComponentsInChildren<Component>(true))
                    .Where(c => c != null).ToArray();
                var references = CaptureSceneReferences(scene);
                var renamed = new Dictionary<GameObject, string>();
                try
                {
                    // Prefab本体の同名は従来どおり中断。シーン追加の同名のみ一時的に解消する。
                    foreach (var instance in instances)
                    {
                        TemporarilyRenameAddedDuplicates(instance, renamed);
                        RequireUniqueSiblingNames(instance);
                    }

                    var settings = new PrefabReplacingSettings
                    {
                        objectMatchMode = ObjectMatchMode.ByHierarchy,
                        prefabOverridesOptions = PrefabOverridesOptions.KeepAllPossibleOverrides,
                        changeRootNameToAssetName = false
                    };
                    foreach (var instance in instances)
                    {
                        string source = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance);
                        PrefabUtility.ReplacePrefabAssetOfPrefabInstance(
                            instance, replacements[source], settings, InteractionMode.UserAction);
                        if (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance) !=
                            AssetDatabase.GetAssetPath(replacements[source]))
                            throw new InvalidOperationException("参照の差し替えに失敗: " + source);
                    }
                }
                finally
                {
                    // 例外時も、残っているシーン追加オブジェクトの名前を元に戻す。
                    foreach (var entry in renamed)
                        if (entry.Key != null) entry.Key.name = entry.Value;
                }

                // 既存オブジェクトの消失・親子関係や参照の変化があれば保存しない。
                foreach (var entry in hierarchy)
                {
                    if (entry.Key == null || entry.Key.parent != entry.Value.parent ||
                        entry.Key.name != entry.Value.name ||
                        entry.Key.GetSiblingIndex() != entry.Value.sibling)
                        throw new InvalidOperationException("Prefab置換前後でUI階層が変化しました。検証シーンは保存しません: " +
                            entry.Value.name);
                }
                if (components.Any(c => c == null))
                    throw new InvalidOperationException("Prefab置換時に既存コンポーネントが失われました。検証シーンは保存しません。");
                RequireSceneReferencesPreserved(references);
                Debug.Log($"[UI216] シーン追加の同名オブジェクト {renamed.Count}件の名前を復元し、階層・参照を確認しました。");

                // 保存後の依存関係を確認し、検証環境から本番UI Prefabを変更しないようにする。
                SaveScene(scene);
                RequireIsolatedSandbox();
                Debug.Log("[UI216] 検証環境を作成しました。Dry Runで設定と参照を確認してください。");
            });
        }

        [MenuItem(Menu + "2. Dry Run", false, 20)]
        private static void DryRun()
        {
            RunEditorAction(() =>
            {
                Scene scene = RequireTargetScene();
                string directory = scene.path == SandboxScene ? SandboxPrefabs : ProductionPrefabs;
                RequirePrefabs(directory);
                foreach (string name in PrefabNames)
                {
                    GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(directory, name));
                    InspectRoot(asset, "Prefab: " + name);
                }
                foreach (GameObject root in scene.GetRootGameObjects())
                    InspectRoot(root, "Scene: " + scene.name);
                Debug.Log("[UI216] Dry Run完了。ファイルは変更していません。Anchor等の警告は確認候補です。");
            });
        }

        [MenuItem(Menu + "3. Apply to Sandbox", false, 30)]
        private static void ApplyToSandbox()
        {
            RunEditorAction(() =>
            {
                Scene scene = RequireTargetScene();
                if (scene.path != SandboxScene)
                    throw new InvalidOperationException("先にUIResolutionTestシーンを開いてください。");
                RequireSavedScenes();
                RequireIsolatedSandbox();
                ApplySettings(scene, SandboxPrefabs);
                Debug.Log("[UI216] 検証環境へ適用しました。Playして16:9とFree Aspectを確認してください。");
            });
        }

        [MenuItem(Menu + "4. Validate", false, 40)]
        private static void Validate()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != SandboxScene && scene.path != ProductionScene)
            {
                Debug.LogWarning("[UI216] 対象シーンを開いてください。");
                return;
            }

            if (EditorApplication.isPlaying)
            {
                // Play中の解像度と実際の描画領域を記録する。永続的な変更は行わない。
                Canvas.ForceUpdateCanvases();
                Debug.Log($"[UI216] Game解像度: {Screen.width} x {Screen.height}, " +
                          $"アスペクト比: {(float)Screen.width / Mathf.Max(1, Screen.height):F4}");
                foreach (Canvas canvas in UnityEngine.Object.FindObjectsByType<Canvas>(
                    FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (!canvas.isActiveAndEnabled || !IsScreenRoot(canvas)) continue;
                    InspectCanvas(canvas);
                    Rect rect = canvas.pixelRect;
                    Debug.Log($"[UI216] {PathOf(canvas.transform)}: pixelRect={rect}, scaleFactor={canvas.scaleFactor:F4}", canvas);
                    // 直下の可視コンテナの比率を出す。動的UIは同じ状態で比較する。
                    foreach (Transform child in canvas.transform)
                    {
                        if (!child.gameObject.activeInHierarchy || !(child is RectTransform ui)) continue;
                        LogScreenBounds(ui, canvas);
                    }
                }
                Debug.Log("[UI216] Play中の診断完了。表示・入力・動的UIは目視と操作で確認してください。");
                return;
            }

            try
            {
                if (scene.path == SandboxScene) RequireIsolatedSandbox();
                else RequireNoSandboxDependency();
                string directory = scene.path == SandboxScene ? SandboxPrefabs : ProductionPrefabs;
                RequirePrefabs(directory);
                foreach (string name in PrefabNames)
                {
                    GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(directory, name));
                    ValidateLayout(asset);
                }
                foreach (GameObject root in scene.GetRootGameObjects()) ValidateLayout(root);
                Debug.Log("[UI216] 静的検査完了。警告と参照を確認し、Play中の表示検証を行ってください。");
            }
            catch (Exception ex)
            {
                Debug.LogError("[UI216] 検査中断: " + ex.Message);
            }
        }

        [MenuItem(Menu + "5. Apply to Production", false, 50)]
        private static void ApplyToProduction()
        {
            RunEditorAction(() =>
            {
                RequireIsolatedSandbox();
                Scene sandbox = RequireTargetScene();
                if (sandbox.path != SandboxScene)
                    throw new InvalidOperationException("検証済みのUIResolutionTestシーンを開いてください。");
                RequireSavedScenes();
                if (!AllScalersNormalized(sandbox, SandboxPrefabs) || !AllHudLayoutsConfigured(sandbox, SandboxPrefabs))
                    throw new InvalidOperationException("検証環境の未適用設定があります。先にApply to Sandboxを実行してください。");
                if (!EditorUtility.DisplayDialog("本番UIへの反映",
                    "16:9の全画面の表示・操作を確認し、Free Aspectの参考確認も完了しましたか？\n" +
                    "検証済みのCanvas ScalerとHUD配置設定を本番へ反映します。検証シーン全体は上書きしません。",
                    "本番へ反映", "キャンセル")) return;

                RequirePrefabs(ProductionPrefabs);
                Scene scene = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
                RequireNoSandboxDependency();
                ApplySettings(scene, ProductionPrefabs);
                RequireNoSandboxDependency();
                Debug.Log("[UI216] 本番へ適用しました。EscapeStageをPlayし、同じ確認を行ってください。");
            });
        }

        private static void ApplySettings(Scene scene, string directory)
        {
            RequirePrefabs(directory);
            int changed = 0;
            foreach (string name in PrefabNames)
            {
                string path = PrefabPath(directory, name);
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    int count = ApplyRoot(root);
                    if (count == 0) continue;
                    PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
                    if (!success) throw new InvalidOperationException("Prefabの保存に失敗: " + path);
                    changed += count;
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            // Prefab側の更新後、シーン側に残るOverrideと直接配置されたCanvasを検査する。
            int sceneChanges = 0;
            foreach (GameObject root in scene.GetRootGameObjects()) sceneChanges += ApplyRoot(root);
            if (sceneChanges > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                SaveScene(scene);
            }
            Debug.Log($"[UI216] 変更したCanvas Scaler・HUD設定: Prefab {changed}件 / Scene {sceneChanges}件。");
        }

        private static int ApplyRoot(GameObject root)
        {
            int changed = 0;
            foreach (Canvas canvas in root.GetComponentsInChildren<Canvas>(true))
            {
                if (!IsScreenRoot(canvas)) continue;
                var scaler = canvas.GetComponent<CanvasScaler>();
                if (scaler == null)
                {
                    Debug.LogWarning("[UI216] Canvas Scalerがありません。自動追加せず要確認: " + PathOf(canvas.transform), canvas);
                    continue;
                }
                if (NormalizeCanvasScaler(scaler)) changed++;
            }
            foreach (StageProgressView view in root.GetComponentsInChildren<StageProgressView>(true))
                changed += ApplyHudLayout(view, true);
            return changed;
        }

        private static bool NormalizeCanvasScaler(CanvasScaler scaler)
        {
            if (IsNormalized(scaler)) return false;
            Undo.RecordObject(scaler, "UI216 Normalize Canvas Scaler");
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceResolution;
            // Fit In Parent の16:9領域を常に基準解像度に保つ。横長でも高さに合わせる。
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            scaler.matchWidthOrHeight = 0.5f;
            EditorUtility.SetDirty(scaler);
            if (PrefabUtility.IsPartOfPrefabInstance(scaler))
                PrefabUtility.RecordPrefabInstancePropertyModifications(scaler);
            Debug.Log("[UI216] Canvas Scalerを変更: " + PathOf(scaler.transform), scaler);
            return true;
        }

        private static bool IsNormalized(CanvasScaler scaler)
        {
            return scaler != null &&
                   scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize &&
                   scaler.referenceResolution == ReferenceResolution &&
                   scaler.screenMatchMode == CanvasScaler.ScreenMatchMode.Expand &&
                   Mathf.Approximately(scaler.matchWidthOrHeight, 0.5f);
        }

        private static bool AllScalersNormalized(Scene scene, string directory)
        {
            RequirePrefabs(directory);
            var roots = scene.GetRootGameObjects().Concat(PrefabNames.Select(name =>
                AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(directory, name))));
            return roots.SelectMany(root => root.GetComponentsInChildren<Canvas>(true))
                .Where(IsScreenRoot)
                .All(canvas => IsNormalized(canvas.GetComponent<CanvasScaler>()));
        }

        // #206で作成されたHUDの既存参照と画像を利用し、進行バーの上下に余白を確保する。
        // apply=false では検査のみ行い、Prefab・Sceneは変更しない。
        private static int ApplyHudLayout(StageProgressView view, bool apply)
        {
            var panel = view.GetComponent<GimmickPanelView>();
            if (panel == null)
                throw new InvalidOperationException("HUDのGimmickPanelViewが見つかりません: " + PathOf(view.transform));
            using (var progress = new SerializedObject(view))
            using (var gimmick = new SerializedObject(panel))
            {
                var track = progress.FindProperty("_track")?.objectReferenceValue as RectTransform;
                var spriteProperty = progress.FindProperty("_teamPositionSprite");
                var safeArea = track != null ? track.parent as RectTransform : null;
                var background = safeArea != null
                    ? safeArea.Find("TopReadability")?.GetComponent<Image>() : null;
                // ギミックパネルの回数用画像ではなく、進行バー専用の素材を指定する。
                Sprite mark = AssetDatabase.LoadAllAssetsAtPath(TeamMarkerPath)
                    .OfType<Sprite>().SingleOrDefault();
                if (track == null || safeArea == null || background == null || spriteProperty == null || mark == null)
                    throw new InvalidOperationException("HUDの既存参照またはHUDTeamMarker素材が不足しています: " + PathOf(view.transform));

                int changed = 0;
                changed += SetHudSafeArea(safeArea, apply);
                changed += SetHudRect(track, ProgressTrackMin, ProgressTrackMax, apply);
                // 上部の背景画像だけを非表示にする。既存GameObjectや参照は削除しない。
                changed += HideProgressBackground(background, apply);
                if (spriteProperty.objectReferenceValue != mark)
                {
                    changed++;
                    if (apply)
                    {
                        spriteProperty.objectReferenceValue = mark;
                        progress.ApplyModifiedProperties();
                    }
                }

                int panelChanges = 0;
                panelChanges += SetHudVector(gimmick, "_approachMin", ApproachMin, apply);
                panelChanges += SetHudVector(gimmick, "_approachMax", ApproachMax, apply);
                panelChanges += SetHudVector(gimmick, "_waitingMin", WaitingMin, apply);
                panelChanges += SetHudVector(gimmick, "_waitingMax", WaitingMax, apply);
                if (apply && panelChanges > 0) gimmick.ApplyModifiedProperties();
                changed += panelChanges;
                if (apply && changed > 0)
                    Debug.Log($"[UI216] HUDの余白・列マーカー・ギミック位置を変更: {changed}件", view);
                return changed;
            }
        }

        private static int HideProgressBackground(Image background, bool apply)
        {
            if (!background.enabled) return 0;
            if (apply)
            {
                Undo.RecordObject(background, "UI216 Hide Progress Background");
                background.enabled = false;
                EditorUtility.SetDirty(background);
                if (PrefabUtility.IsPartOfPrefabInstance(background))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(background);
            }
            return 1;
        }

        private static int SetHudSafeArea(RectTransform area, bool apply)
        {
            // 既存のAspectRatioFitterを利用し、親Canvas内の中央に16:9領域を保つ。
            // Fitterが制御するアンカーやサイズは直接変更しない。
            var fitter = area.GetComponent<AspectRatioFitter>();
            if (fitter == null)
                throw new InvalidOperationException("HUDの16:9表示領域が見つかりません: " + PathOf(area));
            float ratio = ReferenceResolution.x / ReferenceResolution.y;
            bool rectChanged = area.pivot != new Vector2(0.5f, 0.5f);
            bool fitterChanged = !fitter.enabled ||
                fitter.aspectMode != AspectRatioFitter.AspectMode.FitInParent ||
                !Mathf.Approximately(fitter.aspectRatio, ratio);
            if (apply && rectChanged)
            {
                Undo.RecordObject(area, "UI216 HUD Safe Area");
                area.pivot = new Vector2(0.5f, 0.5f);
                EditorUtility.SetDirty(area);
                if (PrefabUtility.IsPartOfPrefabInstance(area))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(area);
            }
            if (apply && fitterChanged)
            {
                Undo.RecordObject(fitter, "UI216 HUD Safe Area");
                fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fitter.aspectRatio = ratio;
                fitter.enabled = true;
                EditorUtility.SetDirty(fitter);
                if (PrefabUtility.IsPartOfPrefabInstance(fitter))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(fitter);
            }
            return (rectChanged ? 1 : 0) + (fitterChanged ? 1 : 0);
        }

        private static int SetHudVector(SerializedObject target, string propertyName, Vector2 value, bool apply)
        {
            var property = target.FindProperty(propertyName);
            if (property == null || property.propertyType != SerializedPropertyType.Vector2)
                throw new InvalidOperationException("HUD設定が見つかりません: " + propertyName);
            if (property.vector2Value == value) return 0;
            if (apply) property.vector2Value = value;
            return 1;
        }

        private static int SetHudRect(RectTransform rect, Vector2 min, Vector2 max, bool apply)
        {
            if (rect.anchorMin == min && rect.anchorMax == max &&
                rect.offsetMin == Vector2.zero && rect.offsetMax == Vector2.zero) return 0;
            if (apply)
            {
                Undo.RecordObject(rect, "UI216 HUD Layout");
                rect.anchorMin = min;
                rect.anchorMax = max;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                EditorUtility.SetDirty(rect);
                if (PrefabUtility.IsPartOfPrefabInstance(rect))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(rect);
            }
            return 1;
        }

        private static bool AllHudLayoutsConfigured(Scene scene, string directory)
        {
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(directory, "HUD"));
            if (asset == null) return false;
            var assetViews = asset.GetComponentsInChildren<StageProgressView>(true);
            var sceneViews = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<StageProgressView>(true)).ToArray();
            return assetViews.Length > 0 && sceneViews.Length > 0 &&
                   assetViews.Concat(sceneViews).All(view => ApplyHudLayout(view, false) == 0);
        }

        private static bool IsScreenRoot(Canvas canvas)
        {
            if (canvas.renderMode == RenderMode.WorldSpace) return false;
            for (Transform parent = canvas.transform.parent; parent != null; parent = parent.parent)
                if (parent.GetComponent<Canvas>() != null) return false;
            return true;
        }

        private static void InspectRoot(GameObject root, string label)
        {
            foreach (Canvas canvas in root.GetComponentsInChildren<Canvas>(true))
            {
                Debug.Log("[UI216] " + label, canvas);
                InspectCanvas(canvas);
                if (!IsScreenRoot(canvas)) continue;
                var rects = canvas.GetComponentsInChildren<RectTransform>(true);
                foreach (RectTransform rect in rects) InspectRectTransform(rect);
                Debug.Log($"[UI216] {PathOf(canvas.transform)}: RectTransform {rects.Length}件 / " +
                          $"LayoutGroup {canvas.GetComponentsInChildren<LayoutGroup>(true).Length}件 / " +
                          $"AspectRatioFitter {canvas.GetComponentsInChildren<AspectRatioFitter>(true).Length}件 / " +
                          $"ContentSizeFitter {canvas.GetComponentsInChildren<ContentSizeFitter>(true).Length}件。一般のAnchorは自動変更しません。", canvas);
            }
            foreach (StageProgressView view in root.GetComponentsInChildren<StageProgressView>(true))
            {
                int changes = ApplyHudLayout(view, false);
                Debug.Log($"[UI216] HUD配置・列マーカーの修正候補: {changes}件 / {label}", view);
            }
        }

        private static void InspectCanvas(Canvas canvas)
        {
            string path = PathOf(canvas.transform);
            if (!IsScreenRoot(canvas))
            {
                Debug.Log($"[UI216] {path}: {canvas.renderMode} / ネストCanvasは設定変更の対象外。", canvas);
                return;
            }
            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                Debug.LogWarning("[UI216] Canvas Scalerなし: " + path, canvas);
                return;
            }
            string state = IsNormalized(scaler) ? "一致" : "変更候補";
            Debug.Log($"[UI216] {path}: {state} / {scaler.uiScaleMode} / " +
                      $"{scaler.referenceResolution} / {scaler.screenMatchMode} / Match={scaler.matchWidthOrHeight:F2}", canvas);
            if (!scaler.enabled)
                Debug.LogWarning("[UI216] Canvas Scalerが無効です。要確認: " + path, scaler);
        }

        private static void InspectRectTransform(RectTransform rectTransform)
        {
            // 意図的な画面外配置・Stretch・ゲージの動的Anchorを維持する。
            Vector2 min = rectTransform.anchorMin;
            Vector2 max = rectTransform.anchorMax;
            if (min.x > max.x || min.y > max.y ||
                min.x < 0f || min.y < 0f || max.x > 1f || max.y > 1f ||
                !IsFinite(rectTransform.anchoredPosition) || !IsFinite(rectTransform.sizeDelta))
                Debug.LogWarning($"[UI216] RectTransform確認候補: {PathOf(rectTransform)} " +
                                 $"anchor={min}..{max}, position={rectTransform.anchoredPosition}, sizeDelta={rectTransform.sizeDelta}", rectTransform);
        }

        private static bool IsFinite(Vector2 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                   !float.IsNaN(value.y) && !float.IsInfinity(value.y);
        }

        private static void ValidateLayout(GameObject root)
        {
            InspectRoot(root, root.name);
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject) > 0)
                    Debug.LogWarning("[UI216] Missing Script: " + PathOf(child), child);
                foreach (MonoBehaviour behaviour in child.GetComponents<MonoBehaviour>())
                {
                    if (behaviour == null) continue;
                    using (var serialized = new SerializedObject(behaviour))
                    {
                        SerializedProperty property = serialized.GetIterator();
                        while (property.NextVisible(true))
                        {
                            if (property.propertyType == SerializedPropertyType.ObjectReference &&
                                property.objectReferenceValue == null && property.objectReferenceInstanceIDValue != 0)
                                Debug.LogWarning($"[UI216] 参照切れ候補: {PathOf(child)} / {behaviour.GetType().Name}.{property.propertyPath}", behaviour);
                        }
                    }
                }
            }
        }

        private static void LogScreenBounds(RectTransform rect, Canvas canvas)
        {
            if (Screen.width <= 0 || Screen.height <= 0) return;
            if (canvas.renderMode == RenderMode.ScreenSpaceCamera && canvas.worldCamera == null) return;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var points = corners.Select(c => RectTransformUtility.WorldToScreenPoint(camera, c)).ToArray();
            float x0 = points.Min(p => p.x) / Screen.width;
            float y0 = points.Min(p => p.y) / Screen.height;
            float x1 = points.Max(p => p.x) / Screen.width;
            float y1 = points.Max(p => p.y) / Screen.height;
            Debug.Log($"[UI216] {PathOf(rect)}: 画面比率 x={x0:F3}..{x1:F3}, y={y0:F3}..{y1:F3}", rect);
        }

        private static void TemporarilyRenameAddedDuplicates(GameObject root,
            Dictionary<GameObject, string> renamed)
        {
            foreach (Transform parent in root.GetComponentsInChildren<Transform>(true))
            {
                var groups = parent.Cast<Transform>().GroupBy(child => child.name)
                    .Where(group => group.Count() > 1).Select(group => group.ToArray()).ToArray();
                foreach (var siblings in groups)
                {
                    // 元Prefabに対応するものが複数ある場合、名前では安全に照合できない。
                    if (siblings.Count(child =>
                        PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject) != null) > 1)
                        throw new InvalidOperationException("Prefab由来の同名オブジェクトがあります: " + PathOf(parent));
                    foreach (Transform child in siblings)
                    {
                        GameObject go = child.gameObject;
                        if (PrefabUtility.GetCorrespondingObjectFromSource(go) != null) continue;
                        renamed.Add(go, go.name);
                        // シーン内だけの一時名。元Prefabの名前や階層は変えない。
                        go.name = "__UI216_Temporary_" + Guid.NewGuid().ToString("N");
                    }
                }
            }
        }

        private static List<(Component owner, string path, UnityEngine.Object target)>
            CaptureSceneReferences(Scene scene)
        {
            var references = new List<(Component owner, string path, UnityEngine.Object target)>();
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Component component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                using (var serialized = new SerializedObject(component))
                {
                    var property = serialized.GetIterator();
                    while (property.NextVisible(true))
                    {
                        if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var target = property.objectReferenceValue;
                        // Prefabアセット自体への参照は置換で変化するため、シーン内参照だけを比較。
                        if (target == null || EditorUtility.IsPersistent(target)) continue;
                        if (target is GameObject || target is Component)
                            references.Add((component, property.propertyPath, target));
                    }
                }
            }
            return references;
        }

        private static void RequireSceneReferencesPreserved(
            List<(Component owner, string path, UnityEngine.Object target)> references)
        {
            foreach (var reference in references)
            {
                if (reference.owner == null || reference.target == null)
                    throw new InvalidOperationException("Prefab置換でシーン内参照の対象が失われました: " + reference.path);
                using (var serialized = new SerializedObject(reference.owner))
                {
                    var property = serialized.FindProperty(reference.path);
                    if (property == null || property.propertyType != SerializedPropertyType.ObjectReference ||
                        property.objectReferenceValue != reference.target)
                        throw new InvalidOperationException("Prefab置換でシーン内参照が変化しました: " +
                            PathOf(reference.owner.transform) + " / " + reference.path);
                }
            }
        }

        private static void RequireUniqueSiblingNames(GameObject root)
        {
            // 階層パスでの照合が曖昧な場合は参照の破損を避けるため中断する。
            foreach (Transform parent in root.GetComponentsInChildren<Transform>(true))
            {
                var names = new HashSet<string>();
                foreach (Transform child in parent)
                    if (!names.Add(child.name))
                        throw new InvalidOperationException("同名の兄弟オブジェクトがあり、安全に参照を置換できません: " + PathOf(parent));
            }
        }

        private static string PrefabPath(string directory, string name)
        {
            return directory + "/" + name + ".prefab";
        }

        private static void RequirePrefabs(string directory)
        {
            foreach (string name in PrefabNames)
                if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(directory, name)) == null)
                    throw new InvalidOperationException("Prefabが見つかりません: " + PrefabPath(directory, name));
        }

        private static void RequireIsolatedSandbox()
        {
            RequirePrefabs(SandboxPrefabs);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null)
                throw new InvalidOperationException("検証シーンがありません。");
            string[] dependencies = AssetDatabase.GetDependencies(SandboxScene, true);
            foreach (string name in PrefabNames)
            {
                if (dependencies.Contains(PrefabPath(ProductionPrefabs, name)))
                    throw new InvalidOperationException("本番UI Prefabへの参照が残っています: " + name);
                if (!dependencies.Contains(PrefabPath(SandboxPrefabs, name)))
                    throw new InvalidOperationException("検証用UI Prefabへの参照がありません: " + name);
            }
        }

        private static void RequireNoSandboxDependency()
        {
            if (AssetDatabase.GetDependencies(ProductionScene, true)
                .Any(path => path.StartsWith(SandboxRoot + "/", StringComparison.Ordinal)))
                throw new InvalidOperationException("本番シーンからIssue #216のSandboxへの参照があります。");
        }

        private static Scene RequireTargetScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ProductionScene && scene.path != SandboxScene)
                throw new InvalidOperationException("EscapeStageまたはUIResolutionTestを開いてください。");
            if (SceneManager.sceneCount != 1)
                throw new InvalidOperationException("対象シーンのみ開いてください。");
            return scene;
        }

        private static void RequireSavedScenes()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new InvalidOperationException("シーンに未保存の変更があります。先に保存してください。");
        }

        private static void SaveScene(Scene scene)
        {
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("シーンの保存に失敗: " + scene.path);
        }

        private static string PathOf(Transform transform)
        {
            string path = transform.name;
            for (Transform parent = transform.parent; parent != null; parent = parent.parent)
                path = parent.name + "/" + path;
            return path;
        }

        private static void RunEditorAction(Action action)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[UI216] Playを停止してから実行してください。");
                return;
            }
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Debug.LogError("[UI216] 処理中断: " + ex.Message + "\n" +
                               "途中の変更が残る場合があります。変更一覧とConsoleを確認してください。");
            }
        }
    }
}
