using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>作業者がSandbox・本番へゴール扉を設定する一時ツール。</summary>
public sealed class GoalDoorSetup : EditorWindow
{
    private const string ProductionScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SandboxFolder = "Assets/_Sandbox/GoalDoorTest";
    private const string SandboxScene = SandboxFolder + "/GoalDoorTest.unity";
    private const string SandboxPrefab = SandboxFolder + "/GoalDoor.prefab";
    private const string ProductionPrefab = "Assets/_Project/Prefabs/Stage/GoalDoor.prefab";
    private const string ModelPath = "Assets/_Project/Art/Models/Door_01.fbx";
    private const string FontPath = "Assets/_ThirdParty/Fonts/NotoSansJP/NotoSansJP-Regular SDF.asset";

    [MenuItem("Tools/Pre15/#242 Goal Door Setup")]
    private static void ShowWindow() => GetWindow<GoalDoorSetup>("#242 Goal Door");

    private void OnGUI()
    {
        EditorGUILayout.LabelField("ゴール扉 / #242", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Sandboxで設定・動作確認後、本番へ適用してください。既存のPrefabは上書きしません。", MessageType.Info);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("1. Create Sandbox")) Run(CreateSandbox);
            if (GUILayout.Button("2. Apply to Sandbox")) Run(ApplyToSandbox);
            if (GUILayout.Button("3. Apply to Production")) Run(ApplyToProduction);
        }
    }

    private static void Run(Action action)
    {
        try { action(); }
        catch (Exception e) { Debug.LogError("[#242] 処理を中止しました: " + e); }
    }

    private static void CreateSandbox()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null &&
            !AssetDatabase.CopyAsset(ProductionScene, SandboxScene))
            throw new InvalidOperationException("検証シーンを複製できません。");
        EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
    }

    private static void ApplyToSandbox() => Apply(SandboxScene, SandboxPrefab, false);
    private static void ApplyToProduction()
    {
        if (!EditorUtility.DisplayDialog("#242", "Sandboxで動作確認済みですか？ 本番シーンの編集担当と調整してください。", "適用", "キャンセル")) return;
        Apply(ProductionScene, ProductionPrefab, true);
    }

    private static T FindUnique<T>(Scene scene) where T : Component
    {
        var found = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
        if (found.Length != 1) throw new InvalidOperationException(typeof(T).Name + " を一意に特定できません。");
        return found[0];
    }

    private static void Apply(string scenePath, string prefabPath, bool production)
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        var stage = FindUnique<StageGenerator>(scene);
        var exit = FindUnique<ExitPoint>(scene);
        var existing = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<GoalDoorView>(true)).ToArray();
        if (existing.Length > 1) throw new InvalidOperationException("ゴール扉が複数存在します。");

        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
        {
            if (production)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(SandboxPrefab) == null ||
                    !AssetDatabase.CopyAsset(SandboxPrefab, prefabPath))
                    throw new InvalidOperationException("検証用Prefabを本番へ複製できません。");
            }
            else CreatePrefab(prefabPath);
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null || prefab.GetComponent<GoalDoorView>() == null)
            throw new InvalidOperationException("ゴール用Prefabが不正です。");
        GoalDoorView view;
        if (existing.Length == 1)
        {
            view = existing[0];
            if (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(view.gameObject) != prefabPath)
                throw new InvalidOperationException("既存のゴール扉が別のPrefabを参照しています。");
        }
        else
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, stage.StageRoot);
            view = instance.GetComponent<GoalDoorView>();
            Undo.RegisterCreatedObjectUndo(instance, "Create Goal Door");
        }
        if (view.transform.parent != stage.StageRoot)
            Undo.SetTransformParent(view.transform, stage.StageRoot, "Parent Goal Door");
        // 実行時にStageGeneratorが正しい開始位置と出口距離からXを再計算する。
        view.SetTrackPosition(exit.Distance);
        PrefabUtility.RecordPrefabInstancePropertyModifications(view.transform);

        var serialized = new SerializedObject(exit);
        serialized.FindProperty("_goalDoor").objectReferenceValue = view;
        serialized.FindProperty("_goalStopDistance").floatValue = 2f;
        serialized.ApplyModifiedProperties();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("シーンを保存できません。");
        Selection.activeGameObject = view.gameObject;
        Debug.Log("[#242] 適用完了: " + scenePath);
    }

    private static void CreatePrefab(string path)
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        var clip = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<AnimationClip>().SingleOrDefault(c => c.name == "Door_Open");
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (model == null || clip == null || font == null)
            throw new InvalidOperationException("扉モデル・Door_Open・日本語フォントの参照が不足しています。");

        var root = new GameObject("GoalDoor");
        try
        {
            var modelRoot = new GameObject("DoorVisual").transform;
            modelRoot.SetParent(root.transform, false);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, modelRoot);
            var animator = instance.GetComponent<Animator>();
            if (animator == null) animator = instance.AddComponent<Animator>();
            animator.applyRootMotion = false;

            var renderers = instance.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) throw new InvalidOperationException("扉のRendererが見つかりません。");
            Bounds bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            // 走行方向がXなので、扉の薄い軸をXに向ける。
            if (bounds.size.x > bounds.size.z) modelRoot.localRotation = Quaternion.Euler(0f, 90f, 0f);
            bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            modelRoot.position += new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);

            var labelObject = new GameObject("GoalPrompt");
            labelObject.transform.SetParent(root.transform, false);
            labelObject.transform.localPosition = new Vector3(0f, bounds.size.y + 0.55f, 0f);
            var label = labelObject.AddComponent<TextMeshPro>();
            label.font = font;
            label.fontSize = 5f;
            label.alignment = TextAlignmentOptions.Center;
            label.color = Color.white;
            label.rectTransform.sizeDelta = new Vector2(7f, 2f);
            label.text = "全員で大声！\nらすと！\n0 / 4";

            var view = root.AddComponent<GoalDoorView>();
            var serialized = new SerializedObject(view);
            serialized.FindProperty("_animator").objectReferenceValue = animator;
            serialized.FindProperty("_openClip").objectReferenceValue = clip;
            serialized.FindProperty("_label").objectReferenceValue = label;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                throw new InvalidOperationException("ゴール扉Prefabを保存できません。");
        }
        finally { DestroyImmediate(root); }
    }
}
