using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#204 の一時設定ツール。人の操作で検証環境を作り、確認後に本番へ適用する。</summary>
public sealed class RunnerAnimationSetup : EditorWindow
{
    private const string ModelPath = "Assets/_Project/Art/Models/Player_01.fbx";
    private const string ProductionPrefabPath = "Assets/_Project/Prefabs/Player/Runner_Mvp.prefab";
    private const string ProductionControllerPath = "Assets/_Project/Art/Animations/RunnerAnimator.controller";
    private const string ProductionScenePath = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string TestFolder = "Assets/_Sandbox/PlayerAnimationTest";
    private const string TestPrefabPath = TestFolder + "/Runner_Mvp.prefab";
    private const string TestControllerPath = TestFolder + "/RunnerAnimator.controller";
    private const string TestScenePath = TestFolder + "/PlayerAnimationTest.unity";
    private const string VisualName = "Player_01";
    private const string MarkerName = "ColorMarker";
    private const string ParameterName = "IsRunning";

    [SerializeField] private AnimationClip _idle;
    [SerializeField] private AnimationClip _run;
    [SerializeField] private float _height = 2f;
    [SerializeField] private float _rotationY = 90f;
    [SerializeField] private float _transition = 0.15f;
    [SerializeField] private Material[] _colorMaterials = Array.Empty<Material>();
    private Vector2 _scroll;

    [MenuItem("Tools/Player Animation Setup")]
    public static void Open() => GetWindow<RunnerAnimationSetup>("Player Animation Setup");

    private void OnEnable()
    {
        AnimationClip[] clips = GetClips();
        if (_idle == null) _idle = FindUniqueClip(clips, "idle");
        if (_run == null) _run = FindUniqueClip(clips, "run");
    }

    private static AnimationClip[] GetClips() => AssetDatabase.LoadAllAssetsAtPath(ModelPath)
        .OfType<AnimationClip>().Where(clip => !clip.legacy && !clip.name.StartsWith("__preview__"))
        .OrderBy(clip => clip.name).ToArray();

    private static AnimationClip FindUniqueClip(AnimationClip[] clips, string word)
    {
        AnimationClip[] matches = clips.Where(clip =>
            clip.name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static AnimationClip SelectClip(string label, AnimationClip current, AnimationClip[] clips)
    {
        string[] names = new[] { "未選択" }.Concat(clips.Select(clip => clip.name)).ToArray();
        int index = EditorGUILayout.Popup(label, Array.IndexOf(clips, current) + 1, names);
        return index > 0 ? clips[index - 1] : null;
    }

    private static Renderer[] GetModelRenderers(GameObject model) =>
        model.GetComponentsInChildren<Renderer>(true)
            .Where(renderer => renderer is MeshRenderer || renderer is SkinnedMeshRenderer).ToArray();

    private static Material[] GetModelMaterials(GameObject model) =>
        GetModelRenderers(model).SelectMany(renderer => renderer.sharedMaterials)
            .Where(material => material != null).Distinct()
            .OrderBy(material => material.name, StringComparer.Ordinal).ToArray();

    private static bool TryGetMaterialColor(Material material, out Color color)
    {
        color = Color.white;
        if (material == null) return false;
        if (material.HasProperty("_BaseColor")) color = material.GetColor("_BaseColor");
        else if (material.HasProperty("_Color")) color = material.GetColor("_Color");
        else return false;
        return true;
    }

    private static bool IsRedMaterial(Material material)
    {
        if (!TryGetMaterialColor(material, out Color color)) return false;
        return color.r > 0.15f && color.r > color.g * 1.4f && color.r > color.b * 1.4f;
    }

    private void DrawColorMaterials(GameObject model)
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("担当色に変更するマテリアル", EditorStyles.boldLabel);
        if (model == null) return;
        Material[] materials = GetModelMaterials(model);
        _colorMaterials = (_colorMaterials ?? Array.Empty<Material>())
            .Where(material => materials.Contains(material) && TryGetMaterialColor(material, out _)).Distinct().ToArray();

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("赤系を選択")) _colorMaterials = materials.Where(IsRedMaterial).ToArray();
            if (GUILayout.Button("選択解除")) _colorMaterials = Array.Empty<Material>();
        }

        foreach (Material material in materials)
        {
            bool supported = TryGetMaterialColor(material, out Color color);
            bool selected = _colorMaterials.Contains(material);
            using (new EditorGUILayout.HorizontalScope())
            {
                Rect swatch = GUILayoutUtility.GetRect(18f, 18f, GUILayout.Width(18f));
                EditorGUI.DrawRect(swatch, color);
                using (new EditorGUI.DisabledScope(!supported))
                {
                    bool next = EditorGUILayout.ToggleLeft(material.name, selected, GUILayout.MinWidth(100f));
                    if (next != selected)
                        _colorMaterials = next ? _colorMaterials.Append(material).ToArray() :
                            _colorMaterials.Where(item => item != material).ToArray();
                }
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField(material, typeof(Material), false, GUILayout.Width(90f));
            }
        }
        EditorGUILayout.LabelField("選択数: " + _colorMaterials.Length);
        EditorGUILayout.HelpBox("赤い部分に使われているマテリアルだけを選んでください。色見本はマテリアルのベース色です。テクスチャによる赤色は自動判定できません。", MessageType.Info);
    }

    private void OnGUI()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        try { DrawSetupGUI(); }
        finally { EditorGUILayout.EndScrollView(); }
    }

    private void DrawSetupGUI()
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        AnimationClip[] clips = GetClips();
        EditorGUILayout.LabelField("主人公モデル", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("FBX", model, typeof(GameObject), false);
        _idle = SelectClip("Idle", _idle, clips);
        _run = SelectClip("Run", _run, clips);

        if (clips.Length < 2)
            EditorGUILayout.HelpBox("FBX 内の有効なクリップが2個未満です。FBX の Animation / Rig 設定を確認してください。", MessageType.Warning);
        _height = Mathf.Max(0.1f, EditorGUILayout.FloatField("Height (m)", _height));
        _rotationY = EditorGUILayout.FloatField("Rotation Y", _rotationY);
        _transition = Mathf.Clamp(EditorGUILayout.FloatField("Transition (s)", _transition), 0f, 1f);

        DrawColorMaterials(model);

        bool valid = model != null && _idle != null && _run != null && _idle != _run &&
            _colorMaterials != null && _colorMaterials.Length > 0;
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !valid))
        {
            if (GUILayout.Button("検証環境を生成 / 更新")) RunSafely(CreateTestEnvironment);
        }

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox("検証シーンでソロプレイしてください。Apply はウィンドウの未検証設定ではなく、保存された検証用PrefabとControllerを参照します。", MessageType.Info);
        bool hasTest = AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefabPath) != null &&
            AssetDatabase.LoadAssetAtPath<AnimatorController>(TestControllerPath) != null &&
            AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScenePath) != null;
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !hasTest))
        {
            if (GUILayout.Button("本番環境に適用 (Apply)")) RunSafely(ApplyToProduction);
        }
    }

    private static void RunSafely(Action action)
    {
        try { action(); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    private void CreateTestEnvironment()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ProductionScenePath) == null ||
            AssetDatabase.LoadAssetAtPath<GameObject>(ProductionPrefabPath) == null)
            throw new InvalidOperationException("本番シーンまたはPrefabが見つかりません。");
        if (AssetDatabase.IsValidFolder(TestFolder) &&
            !EditorUtility.DisplayDialog("検証環境の更新", "検証用シーン・モデル設定を作り直します。検証側の個別編集は失われます。本番は変更しません。", "更新", "キャンセル")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!AssetDatabase.IsValidFolder(TestFolder))
            AssetDatabase.CreateFolder("Assets/_Sandbox", "PlayerAnimationTest");

        if (AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefabPath) == null &&
            !AssetDatabase.CopyAsset(ProductionPrefabPath, TestPrefabPath))
            throw new InvalidOperationException("検証用Prefabを複製できません。");

        AnimatorController controller = SetupAnimatorController(TestControllerPath, _idle, _run, _transition);
        SetupPlayerPrefab(TestPrefabPath, controller, _colorMaterials, null);

        Scene source = EditorSceneManager.OpenScene(ProductionScenePath, OpenSceneMode.Single);
        if (!EditorSceneManager.SaveScene(source, TestScenePath, true))
            throw new InvalidOperationException("検証シーンを複製できません。");
        Scene scene = EditorSceneManager.OpenScene(TestScenePath, OpenSceneMode.Single);
        RunnerNetworkSync[] networks = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RunnerNetworkSync>(true)).ToArray();
        if (networks.Length != 1) throw new InvalidOperationException("検証シーンの通信管理を特定できません。");
        var serialized = new SerializedObject(networks[0]);
        SerializedProperty prefab = serialized.FindProperty("_runnerPrefab");
        SerializedProperty mode = serialized.FindProperty("_soloMode");
        if (prefab == null || mode == null) throw new InvalidOperationException("通信管理の検証設定が見つかりません。");
        RunnerMember testMember = AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefabPath).GetComponent<RunnerMember>();
        if (testMember == null) throw new InvalidOperationException("検証用RunnerMemberがありません。");
        prefab.objectReferenceValue = testMember;
        mode.boolValue = true;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(networks[0]);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("検証シーンを保存できません。");
        AssetDatabase.SaveAssets();
        Debug.Log("[主人公] 検証環境を生成しました: " + TestScenePath);
        EditorApplication.ExecuteMenuItem("Tools/Solo Play Test/Debug Window");
    }

    private static AnimatorController SetupAnimatorController(string path, AnimationClip idle, AnimationClip run, float transition)
    {
        if (idle == null || run == null || idle == run || idle.legacy || run.legacy)
            throw new InvalidOperationException("異なる有効な Idle / Run クリップを選んでください。");
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        bool created = controller == null;
        if (created)
        {
            controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            if (controller == null) throw new InvalidOperationException("Controllerを生成できません: " + path);
            controller.AddParameter(ParameterName, AnimatorControllerParameterType.Bool);
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState idleState = machine.AddState("Idle", new Vector3(240f, 100f, 0f));
            AnimatorState runState = machine.AddState("Run", new Vector3(480f, 100f, 0f));
            machine.defaultState = idleState;
            idleState.AddTransition(runState).AddCondition(AnimatorConditionMode.If, 0f, ParameterName);
            runState.AddTransition(idleState).AddCondition(AnimatorConditionMode.IfNot, 0f, ParameterName);
        }

        AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
        AnimatorState idleTarget = stateMachine.states.Select(state => state.state).Single(state => state.name == "Idle");
        AnimatorState runTarget = stateMachine.states.Select(state => state.state).Single(state => state.name == "Run");
        if (idleTarget.transitions.Length != 1 || runTarget.transitions.Length != 1 ||
            idleTarget.transitions[0].destinationState != runTarget || runTarget.transitions[0].destinationState != idleTarget ||
            !controller.parameters.Any(parameter => parameter.name == ParameterName && parameter.type == AnimatorControllerParameterType.Bool))
            throw new InvalidOperationException("既存Controllerの構成が想定と異なります: " + path);

        // 共有FBXの設定を変えず、Controller内の独立したクリップだけをループさせる。
        SetLoopingMotion(controller, idleTarget, idle, "IdleClip");
        SetLoopingMotion(controller, runTarget, run, "RunClip");
        foreach (AnimatorStateTransition item in new[] { idleTarget.transitions[0], runTarget.transitions[0] })
        {
            item.hasExitTime = false;
            item.hasFixedDuration = true;
            item.duration = Mathf.Max(0f, transition);
            EditorUtility.SetDirty(item);
        }
        stateMachine.defaultState = idleTarget;
        EditorUtility.SetDirty(stateMachine);
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        return controller;
    }

    private static void SetLoopingMotion(AnimatorController controller, AnimatorState state, AnimationClip source, string name)
    {
        string path = AssetDatabase.GetAssetPath(controller);
        AnimationClip clip = state.motion as AnimationClip;
        if (clip == null || AssetDatabase.GetAssetPath(clip) != path)
        {
            clip = Instantiate(source);
            clip.name = name;
            AssetDatabase.AddObjectToAsset(clip, controller);
        }
        else if (clip != source) EditorUtility.CopySerialized(source, clip);
        clip.name = name;
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        state.motion = clip;
        EditorUtility.SetDirty(clip);
        EditorUtility.SetDirty(state);
    }

    private void SetupPlayerPrefab(string prefabPath, AnimatorController controller, Material[] colorMaterials,
        Transform savedPose)
    {
        GameObject sourceModel = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (sourceModel == null) throw new InvalidOperationException("主人公FBXが見つかりません。");
        Material[] availableMaterials = GetModelMaterials(sourceModel);
        if (colorMaterials == null || colorMaterials.Length == 0 ||
            colorMaterials.Any(material => material == null || !availableMaterials.Contains(material) ||
                !TryGetMaterialColor(material, out _)))
            throw new InvalidOperationException("有効な担当色マテリアルを選択してください。");
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            Transform wrapper = root.transform.Find("Model");
            RunnerIdentity identity = root.GetComponent<RunnerIdentity>();
            if (wrapper == null || identity == null || root.GetComponent<RunnerMember>() == null)
                throw new InvalidOperationException("既存のModel / RunnerIdentity / RunnerMemberが見つかりません。");
            foreach (Transform child in wrapper)
            {
                if (child.name != VisualName && child.name != MarkerName)
                    throw new InvalidOperationException("Modelに予期しない子があります。Prefabを確認してください: " + child.name);
            }
            // 既存ルートとModelのTransformは残し、仮表示だけを取り除く。
            MeshRenderer oldRenderer = wrapper.GetComponent<MeshRenderer>();
            if (oldRenderer != null) DestroyImmediate(oldRenderer);
            MeshFilter oldFilter = wrapper.GetComponent<MeshFilter>();
            if (oldFilter != null) DestroyImmediate(oldFilter);
            Transform previousVisual = wrapper.Find(VisualName);
            Transform previousMarker = wrapper.Find(MarkerName);
            if (previousVisual != null) DestroyImmediate(previousVisual.gameObject);
            if (previousMarker != null) DestroyImmediate(previousMarker.gameObject);

            wrapper.localPosition = Vector3.zero;
            wrapper.localRotation = Quaternion.identity;
            wrapper.localScale = Vector3.one;
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(sourceModel, wrapper);
            if (visual == null) throw new InvalidOperationException("主人公モデルの生成に失敗しました。");
            visual.name = VisualName;
            Transform pose = visual.transform;
            pose.localPosition = Vector3.zero;
            pose.localRotation = Quaternion.Euler(0f, _rotationY, 0f);
            pose.localScale = Vector3.one;

            Renderer[] renderers = GetModelRenderers(visual);
            if (renderers.Length == 0)
                throw new InvalidOperationException("モデルのRendererを確認してください。");
            if (savedPose != null) CopyLocalPose(savedPose, pose);
            else
            {
                Bounds bounds = GetBounds(renderers);
                if (bounds.size.y <= 0.0001f) throw new InvalidOperationException("モデルの高さを取得できません。");
                pose.localScale = Vector3.one * (_height / bounds.size.y);
                bounds = GetBounds(renderers);
                Vector3 feet = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                pose.position += wrapper.position - feet;
            }

            Animator[] animators = visual.GetComponentsInChildren<Animator>(true);
            if (animators.Length > 1) throw new InvalidOperationException("モデルに複数のAnimatorがあります。");
            Animator animator = animators.Length == 1 ? animators[0] : visual.AddComponent<Animator>();
            if (animator.avatar == null)
                animator.avatar = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Avatar>().FirstOrDefault(avatar => avatar.isValid);
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
            PrefabUtility.RecordPrefabInstancePropertyModifications(pose);

            // 選択したマテリアルを使う全Rendererを対象にする。着色は実行時にスロット単位で行う。
            Renderer[] colorTargets = renderers.Where(renderer =>
                renderer.sharedMaterials.Any(material => material != null && colorMaterials.Contains(material))).ToArray();
            if (colorTargets.Length == 0 || colorMaterials.Any(material =>
                !colorTargets.Any(renderer => renderer.sharedMaterials.Contains(material))))
                throw new InvalidOperationException("モデルに選択した担当色マテリアルが見つかりません。");

            var identityData = new SerializedObject(identity);
            SerializedProperty targets = identityData.FindProperty("_renderers");
            SerializedProperty materialsProperty = identityData.FindProperty("_colorMaterials");
            if (targets == null || materialsProperty == null)
                throw new InvalidOperationException("担当色の設定が見つかりません。");
            targets.arraySize = colorTargets.Length;
            for (int i = 0; i < colorTargets.Length; i++)
                targets.GetArrayElementAtIndex(i).objectReferenceValue = colorTargets[i];
            materialsProperty.arraySize = colorMaterials.Length;
            for (int i = 0; i < colorMaterials.Length; i++)
                materialsProperty.GetArrayElementAtIndex(i).objectReferenceValue = colorMaterials[i];
            identityData.ApplyModifiedPropertiesWithoutUndo();

            RunnerAnimation animation = root.GetComponent<RunnerAnimation>();
            if (animation == null) animation = root.AddComponent<RunnerAnimation>();
            var animationData = new SerializedObject(animation);
            animationData.FindProperty("_animator").objectReferenceValue = animator;
            animationData.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool success);
            if (!success) throw new InvalidOperationException("Prefabを保存できません: " + prefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static Bounds GetBounds(Renderer[] renderers)
    {
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
        return bounds;
    }

    private static void CopyLocalPose(Transform source, Transform target)
    {
        target.localPosition = source.localPosition;
        target.localRotation = source.localRotation;
        target.localScale = source.localScale;
    }

    private void ApplyToProduction()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        GameObject test = AssetDatabase.LoadAssetAtPath<GameObject>(TestPrefabPath);
        AnimatorController testController = AssetDatabase.LoadAssetAtPath<AnimatorController>(TestControllerPath);
        if (test == null || testController == null) throw new InvalidOperationException("先に検証環境を生成してください。");
        Transform pose = test.transform.Find("Model/" + VisualName);
        if (pose == null) throw new InvalidOperationException("検証用モデルがありません。");
        AnimatorState[] states = testController.layers[0].stateMachine.states.Select(item => item.state).ToArray();
        AnimatorState idle = states.Single(state => state.name == "Idle");
        AnimatorState run = states.Single(state => state.name == "Run");
        RunnerIdentity identity = test.GetComponent<RunnerIdentity>();
        if (identity == null) throw new InvalidOperationException("検証用RunnerIdentityがありません。");
        var identityData = new SerializedObject(identity);
        SerializedProperty materialsProperty = identityData.FindProperty("_colorMaterials");
        if (materialsProperty == null || materialsProperty.arraySize == 0)
            throw new InvalidOperationException("先に担当色マテリアルを選択して検証環境を再生成してください。");
        var materials = new Material[materialsProperty.arraySize];
        for (int i = 0; i < materials.Length; i++)
            materials[i] = materialsProperty.GetArrayElementAtIndex(i).objectReferenceValue as Material;
        Material[] availableMaterials = GetModelMaterials(pose.gameObject);
        if (materials.Any(material => material == null || !availableMaterials.Contains(material) ||
            !TryGetMaterialColor(material, out _)))
            throw new InvalidOperationException("検証用担当色マテリアルを確認してください。");
        if (!EditorUtility.DisplayDialog("本番に適用", "保存された検証用のモデル位置・担当色・アニメーションを本番Prefabへ反映します。本番シーンは変更しません。", "適用", "キャンセル")) return;

        AnimatorController controller = SetupAnimatorController(ProductionControllerPath,
            idle.motion as AnimationClip, run.motion as AnimationClip, idle.transitions[0].duration);
        SetupPlayerPrefab(ProductionPrefabPath, controller, materials, pose);
        AssetDatabase.SaveAssets();
        Debug.Log("[主人公] 本番に適用しました: " + ProductionPrefabPath);
    }
}
