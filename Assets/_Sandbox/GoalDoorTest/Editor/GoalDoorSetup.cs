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
    private const string EffectsPath = "Assets/_Project/Art/VFX/";
    [SerializeField, Min(0.1f)] private float _doorScale = 2.4f;

    [MenuItem("Tools/Pre15/#242 Goal Door Setup")]
    private static void ShowWindow() => GetWindow<GoalDoorSetup>("#242 Goal Door");

    private void OnGUI()
    {
        EditorGUILayout.LabelField("ゴール扉 / #242", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Sandboxで設定・動作確認後、本番へ適用してください。ゴール用Prefabのみ更新します。", MessageType.Info);
        _doorScale = Mathf.Max(0.1f, EditorGUILayout.FloatField("扉の倍率", _doorScale));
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

    private void ApplyToSandbox() => Apply(SandboxScene, SandboxPrefab, false, _doorScale);
    private static void ApplyToProduction()
    {
        if (!EditorUtility.DisplayDialog("#242", "Sandboxで動作確認済みですか？ 本番シーンの編集担当と調整してください。", "適用", "キャンセル")) return;
        var sandbox = AssetDatabase.LoadAssetAtPath<GameObject>(SandboxPrefab);
        if (sandbox == null) throw new InvalidOperationException("検証用Prefabがありません。");
        Apply(ProductionScene, ProductionPrefab, true, sandbox.transform.localScale.x);
    }

    private static T FindUnique<T>(Scene scene) where T : Component
    {
        var found = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
        if (found.Length != 1) throw new InvalidOperationException(typeof(T).Name + " を一意に特定できません。");
        return found[0];
    }

    private static void Apply(string scenePath, string prefabPath, bool production, float scale)
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        var stage = FindUnique<StageGenerator>(scene);
        var exit = FindUnique<ExitPoint>(scene);
        var train = FindUnique<RunnerTrain>(scene);
        var leader = FindUnique<LeaderSwitch>(scene);
        var camera = FindUnique<SideViewCamera>(scene);
        FindUnique<GimmickPanelView>(scene);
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
        UpdatePrefab(prefabPath, scale, production);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null || prefab.GetComponent<GoalDoorView>() == null)
            throw new InvalidOperationException("ゴール用Prefabが不正です。");
        // Prefab再保存後にシーン側の参照を取得し直す。
        existing = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<GoalDoorView>(true)).ToArray();
        if (existing.Length > 1) throw new InvalidOperationException("ゴール扉が複数存在します。");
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
        view.transform.localScale = prefab.transform.localScale;
        PrefabUtility.RecordPrefabInstancePropertyModifications(view.transform);

        var gimmick = view.GetComponent<Gimmick>();
        if (gimmick == null) throw new InvalidOperationException("ゴール用ギミックがありません。");
        gimmick.Setup(train, leader, null, 63, exit.Distance);
        EditorUtility.SetDirty(gimmick);
        PrefabUtility.RecordPrefabInstancePropertyModifications(gimmick);
        var viewData = new SerializedObject(view);
        viewData.FindProperty("_gimmick").objectReferenceValue = gimmick;
        viewData.FindProperty("_train").objectReferenceValue = train;
        viewData.FindProperty("_leaderSwitch").objectReferenceValue = leader;
        viewData.FindProperty("_stage").objectReferenceValue = stage;
        viewData.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(view);

        var oldLabel = viewData.FindProperty("_label").objectReferenceValue as TMP_Text;
        if (oldLabel != null)
        {
            oldLabel.gameObject.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(oldLabel.gameObject);
        }

        // 既存の横視点カメラに出口の上限だけを追加する。通常のカメラ設定は変更しない。
        var cameraData = new SerializedObject(camera);
        cameraData.FindProperty("_goalDoor").objectReferenceValue = view;
        cameraData.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(camera);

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
        if (model == null || clip == null)
            throw new InvalidOperationException("扉モデル・Door_Openの参照が不足しています。");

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

            var view = root.AddComponent<GoalDoorView>();
            var serialized = new SerializedObject(view);
            serialized.FindProperty("_animator").objectReferenceValue = animator;
            serialized.FindProperty("_openClip").objectReferenceValue = clip;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                throw new InvalidOperationException("ゴール扉Prefabを保存できません。");
        }
        finally { DestroyImmediate(root); }
    }

    private static void UpdatePrefab(string path, float scale, bool production)
    {
        var progress = AssetDatabase.LoadAssetAtPath<GameObject>(EffectsPath + "VFX_GimmickProgress.prefab");
        var condition = AssetDatabase.LoadAssetAtPath<GameObject>(EffectsPath + "VFX_GimmickConditionComplete.prefab");
        var complete = AssetDatabase.LoadAssetAtPath<GameObject>(EffectsPath + "VFX_GimmickComplete.prefab");
        if (progress == null || condition == null || complete == null)
            throw new InvalidOperationException("既存のギミック達成演出が見つかりません。");

        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var view = root.GetComponent<GoalDoorView>();
            if (view == null) throw new InvalidOperationException("ゴール扉Prefabが不正です。");
            root.transform.localScale = Vector3.one * scale;
            var gimmick = root.GetComponent<Gimmick>();
            if (gimmick == null) gimmick = root.AddComponent<Gimmick>();
            var speech = new GimmickSpeechCondition();
            speech.ConfigureSpeech(ExitPoint.GoalWord + "！", GimmickSpeechCondition.SpeakerMode.Any,
                Color.white, "", VolumeRequirement.Loud, GimmickSpeechCondition.PositionMode.Any);
            speech.ConfigureProgress(1, false, 0f);
            speech.ConfigurePeople(PeopleRequirement.All, 1);
            gimmick.SetConditionRoot(speech);
            var gimmickData = new SerializedObject(gimmick);
            gimmickData.FindProperty("_stopDistance").floatValue = 2f;
            gimmickData.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(gimmick);

            var effect = root.GetComponent<GimmickPresentationEffect>();
            if (effect == null) effect = root.AddComponent<GimmickPresentationEffect>();
            var effectData = new SerializedObject(effect);
            effectData.FindProperty("_onProgressChanged").FindPropertyRelative("_effectPrefab").objectReferenceValue = progress;
            effectData.FindProperty("_onConditionCompleted").FindPropertyRelative("_effectPrefab").objectReferenceValue = condition;
            effectData.FindProperty("_onResolved").FindPropertyRelative("_effectPrefab").objectReferenceValue = complete;
            effectData.ApplyModifiedPropertiesWithoutUndo();

            var viewData = new SerializedObject(view);
            viewData.FindProperty("_gimmick").objectReferenceValue = gimmick;
            ConfigureExitVisuals(root, viewData, production, scale);
            var oldLabel = viewData.FindProperty("_label").objectReferenceValue as TMP_Text;
            if (oldLabel != null) oldLabel.gameObject.SetActive(false);
            viewData.ApplyModifiedPropertiesWithoutUndo();
            if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                throw new InvalidOperationException("ゴール扉Prefabを更新できません。");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }


    // 扉の見た目の境界を閉鎖時のモデルから求め、倍率を変えても床と開口に合わせる。
    private static void ConfigureExitVisuals(GameObject root, SerializedObject viewData, bool production, float scale)
    {
        var animator = viewData.FindProperty("_animator").objectReferenceValue as Animator;
        if (animator == null) throw new InvalidOperationException("ゴール扉のAnimatorがありません。");
        var renderers = animator.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) throw new InvalidOperationException("ゴール扉のRendererがありません。");
        Bounds worldBounds = renderers[0].bounds;
        foreach (var renderer in renderers) worldBounds.Encapsulate(renderer.bounds);
        Vector3 min = root.transform.InverseTransformPoint(worldBounds.min);
        Vector3 max = root.transform.InverseTransformPoint(worldBounds.max);
        Vector3 size = max - min;
        Vector3 center = (min + max) * 0.5f;
        if (size.x <= 0f || size.y <= 0f || size.z <= 0f)
            throw new InvalidOperationException("ゴール扉の大きさを計算できません。");

        // カメラ側(-Z)の端を右端の基準にする。開放アニメーションでは変化させない。
        viewData.FindProperty("_cameraBoundaryLocal").vector3Value = new Vector3(max.x, center.y, min.z);

        string folder = production ? "Assets/_Project/Art/Materials/" : SandboxFolder + "/";
        var wallMaterial = GetExitMaterial(folder + "M_GoalEndWall.mat", new Color(0.055f, 0.07f, 0.09f));
        var whiteMaterial = GetExitMaterial(folder + "M_GoalExitWhite.mat", Color.white);

        // 出口から先のパネルを画面に露出させない終端面。判定用のColliderは付けない。
        // 通路・前景床・天井を覆う範囲を、扉の倍率とは独立したワールド寸法で確保する。
        float wallX = max.x + 0.12f / scale;
        float thickness = 0.04f / scale;
        float wallYMin = Mathf.Min(min.y, -3f / scale);
        float wallYMax = Mathf.Max(max.y, 12f / scale);
        float wallZMin = Mathf.Min(min.z, -20f / scale);
        float wallZMax = Mathf.Max(max.z, 10f / scale);
        var wall = SetVisualCube(root.transform, "GoalEndWall", wallMaterial,
            new Vector3(wallX, (wallYMin + wallYMax) * 0.5f, (wallZMin + wallZMax) * 0.5f),
            new Vector3(thickness, wallYMax - wallYMin, wallZMax - wallZMin));
        wall.SetActive(true);

        // 扉本体の奥、終端面より手前に白い面を配置する。開口の縁からはみ出さないよう少し縮める。
        var glow = SetVisualCube(root.transform, "GoalExitGlow", whiteMaterial,
            new Vector3(max.x + 0.04f / scale, min.y + size.y * 0.46f, center.z),
            new Vector3(thickness, size.y * 0.92f, size.z * 0.86f));
        glow.SetActive(false);

        Transform lightRoot = root.transform.Find("GoalExitLight");
        if (lightRoot == null)
        {
            lightRoot = new GameObject("GoalExitLight").transform;
            lightRoot.SetParent(root.transform, false);
        }
        lightRoot.localPosition = new Vector3(min.x - 0.4f / scale, center.y, center.z);
        lightRoot.localRotation = Quaternion.identity;
        lightRoot.localScale = Vector3.one;
        var light = lightRoot.GetComponent<Light>();
        if (light == null) light = lightRoot.gameObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = Color.white;
        light.range = 6f;
        light.intensity = 0f;
        light.shadows = LightShadows.None;
        light.enabled = false;

        viewData.FindProperty("_exitGlow").objectReferenceValue = glow;
        viewData.FindProperty("_exitLight").objectReferenceValue = light;
    }

    private static Material GetExitMaterial(string path, Color color)
    {
        // ユーザーがEditorツールを適用した時だけ専用マテリアルを作成する。
        // Prefabから直接参照し、ビルド時のShader.Findへの依存を避ける。
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) throw new InvalidOperationException("URP/Unlitシェーダーがありません。");
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            material.SetColor("_BaseColor", color);
            AssetDatabase.CreateAsset(material, path);
        }
        else if (material.shader != shader)
            throw new InvalidOperationException("既存の出口用マテリアルのシェーダーが異なります: " + path);
        return material;
    }

    private static GameObject SetVisualCube(Transform parent, string name, Material material, Vector3 position, Vector3 size)
    {
        Transform child = parent.Find(name);
        if (child == null)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            child = cube.transform;
            child.SetParent(parent, false);
            var collider = cube.GetComponent<Collider>();
            if (collider != null) DestroyImmediate(collider);
        }
        var renderer = child.GetComponent<MeshRenderer>();
        if (renderer == null) throw new InvalidOperationException("出口の表示オブジェクトが不正です: " + name);
        child.localPosition = position;
        child.localRotation = Quaternion.identity;
        child.localScale = size;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return child.gameObject;
    }

}
