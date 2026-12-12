using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#163の検証環境作成と、人による本番への一括適用。</summary>
public sealed class GameEndPresentationSetup : EditorWindow
{
    private const string ProductionScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SandboxFolder = "Assets/_Sandbox/GameEndPresentationTest";
    private const string SandboxScene = SandboxFolder + "/GameEndPresentationTest.unity";
    private const string ProductionController = "Assets/_Project/Art/Animations/ChaserAnimator.controller";
    private const string SandboxController = SandboxFolder + "/ChaserAnimator.controller";
    private const string ChaserPrefab = "Assets/_Project/Prefabs/Enemy/Chaser.prefab";
    private const string AttackModel = "Assets/_Project/Art/Models/Enemy_Attack.fbx";
    private const string AlternateName = "Enemy_AttackPresentation";

    // Sandboxで調整した数値のみを本番へ反映する。シーン参照はコピーしない。
    private static readonly string[] FloatSettings =
    {
        "_playerEscapeDistance", "_playerEscapeSeconds", "_chaserVisibleApproachSeconds",
        "_chaserEnteredApproachSeconds", "_chaserOffscreenSpeed",
        "_chaserEscapeSpeedRatio", "_doorCloseApproachDistance",
        "_attackWait", "_fadeAtAttackProgress", "_attackTimeout", "_successDoorGap",
        "_fadeSeconds", "_matteSeconds", "_failureFadeSeconds", "_successFadeSeconds",
        "_successScaleSeconds", "_successStartScale", "_successPeakScale"
    };
    private static readonly string[] VectorSettings = { "_attackLookOffset", "_attackCameraOffset" };
    private static readonly string[] ExitSettings = { "_openingResumeProgress", "_openingPassageMargin" };
    private static AnimationClip _selectedAttackClip;
    private static bool _forceSeparateAttackModel;

    [MenuItem("Pre15/163 Game End Presentation Setup")]
    private static void Open()
    {
        GetWindow<GameEndPresentationSetup>("163 Game End");
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("最新の本番シーンを複製し、Attackと終了演出を検証します。本番適用はソロ検証後に実行してください。", MessageType.Info);
        _selectedAttackClip = (AnimationClip)EditorGUILayout.ObjectField(
            "Attack Clip（自動選択可）", _selectedAttackClip, typeof(AnimationClip), false);
        EditorGUILayout.LabelField("未指定の場合はEnemy_Attack.fbxから一意に特定します。", EditorStyles.wordWrappedLabel);
        _forceSeparateAttackModel = EditorGUILayout.ToggleLeft("Attack専用モデルを使用する（見た目が崩れる場合）", _forceSeparateAttackModel);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Create Sandbox")) Run(CreateSandbox);
            if (GUILayout.Button("Apply to Sandbox")) Run(ApplyToSandbox);
            if (GUILayout.Button("Validate")) Run(Validate);
            EditorGUILayout.Space();
            if (GUILayout.Button("Apply to Production") &&
                EditorUtility.DisplayDialog("#163", "Sandboxで成功・失敗・リトライの確認は完了しましたか？ 本番シーンとChaserのPrefab・Controllerを更新します。", "適用する", "中止"))
                Run(ApplyToProduction);
        }
    }

    private static void Run(Action action)
    {
        try
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play Modeを停止してください。");
            action();
        }
        catch (Exception exception)
        {
            Debug.LogError("[#163] 処理を中止しました: " + exception);
        }
    }

    private static void CreateSandbox()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!AssetDatabase.IsValidFolder(SandboxFolder))
            AssetDatabase.CreateFolder("Assets/_Sandbox", "GameEndPresentationTest");
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null &&
            !AssetDatabase.CopyAsset(ProductionScene, SandboxScene))
            throw new InvalidOperationException("本番シーンを複製できません。");
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(SandboxController) == null &&
            !AssetDatabase.CopyAsset(ProductionController, SandboxController))
            throw new InvalidOperationException("AnimatorControllerを複製できません。");
        AssetDatabase.SaveAssets();
        OpenScene(SandboxScene);
        Debug.Log("[#163] Sandboxを開きました。既存の検証シーンは上書きしていません。");
    }

    private static void ApplyToSandbox()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null)
            throw new InvalidOperationException("先にCreate Sandboxを実行してください。");
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Scene scene = OpenScene(SandboxScene);
        AnimationClip clip = FindAttackClip();
        AnimatorController controller = LoadController(SandboxController);
        ChaserMonster chaser = FindOne<ChaserMonster>(scene);
        ValidateSceneReferences(scene);
        ValidateBinding(chaser.gameObject, clip, _forceSeparateAttackModel);
        ConfigureChaserAnimation(chaser.gameObject, clip, controller, _forceSeparateAttackModel);
        ConfigureScene(scene);
        SaveScene(scene);
        ValidateScene(scene);
        Debug.Log("[#163] Sandboxに適用しました。本番Prefab・Controllerは変更していません。");
    }

    private static void ApplyToProduction()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Scene sandbox = SceneManager.GetSceneByPath(SandboxScene);
        bool openedSandbox = !sandbox.IsValid() || !sandbox.isLoaded;
        if (openedSandbox) sandbox = EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Additive);

        var floats = new Dictionary<string, float>();
        var vectors = new Dictionary<string, Vector3>();
        var exitFloats = new Dictionary<string, float>();
        AnimationClip clip;
        float attackSpeed;
        bool useSeparate;
        try
        {
            ValidateScene(sandbox);
            var presentation = new SerializedObject(FindOne<GameEndPresentation>(sandbox));
            foreach (string name in FloatSettings) floats[name] = Property(presentation, name).floatValue;
            foreach (string name in VectorSettings) vectors[name] = Property(presentation, name).vector3Value;
            var exit = new SerializedObject(FindOne<ExitPoint>(sandbox));
            foreach (string name in ExitSettings) exitFloats[name] = Property(exit, name).floatValue;
            var animation = new SerializedObject(FindOne<ChaserAnimation>(sandbox));
            clip = Property(animation, "_attackClip").objectReferenceValue as AnimationClip;
            attackSpeed = Property(animation, "_attackPlaybackSpeed").floatValue;
            useSeparate = Property(animation, "_attackAnimator").objectReferenceValue !=
                Property(animation, "_animator").objectReferenceValue;
        }
        finally
        {
            if (openedSandbox && sandbox.IsValid() && sandbox.isLoaded)
                EditorSceneManager.CloseScene(sandbox, true);
        }
        if (clip == null || AssetDatabase.GetAssetPath(clip) != AttackModel)
            throw new InvalidOperationException("Sandboxに設定されたAttackクリップを確認してください。");

        Scene production = OpenScene(ProductionScene);
        ValidateSceneReferences(production);
        ValidateBinding(FindOne<ChaserMonster>(production).gameObject, clip, useSeparate);
        AnimatorController controller = LoadController(ProductionController);
        // 本番Prefabを開くのはユーザーがこのボタンを実行した場合だけ。
        GameObject root = PrefabUtility.LoadPrefabContents(ChaserPrefab);
        try
        {
            ValidateBinding(root, clip, useSeparate);
            ConfigureChaserAnimation(root, clip, controller, useSeparate);
            SetAttackSpeed(root.GetComponent<ChaserAnimation>(), attackSpeed);
            if (PrefabUtility.SaveAsPrefabAsset(root, ChaserPrefab) == null)
                throw new InvalidOperationException("Chaser.prefabの保存に失敗しました。");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }

        // 保存済みのPrefabを取り込んでシーンを開き直し、古い子の参照や追加の重複を避ける。
        AssetDatabase.SaveAssets();
        production = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
        // 本番シーンには元のPrefab参照を残す。Scene固有の上書きがあれば明示的に整える。
        ChaserMonster chaser = FindOne<ChaserMonster>(production);
        ConfigureChaserAnimation(chaser.gameObject, clip, controller, useSeparate);
        SetAttackSpeed(chaser.GetComponent<ChaserAnimation>(), attackSpeed);
        GameEndPresentation end = ConfigureScene(production);
        var data = new SerializedObject(end);
        foreach (var entry in floats) Property(data, entry.Key).floatValue = entry.Value;
        foreach (var entry in vectors) Property(data, entry.Key).vector3Value = entry.Value;
        data.ApplyModifiedProperties();
        var exitData = new SerializedObject(FindOne<ExitPoint>(production));
        foreach (var entry in exitFloats) Property(exitData, entry.Key).floatValue = entry.Value;
        exitData.ApplyModifiedProperties();
        SaveScene(production);
        ValidateScene(production);
        Debug.Log("[#163] 本番に適用しました。EscapeStageで動作を再確認してください。");
    }

    private static Scene OpenScene(string path)
    {
        Scene current = SceneManager.GetActiveScene();
        if (current.path == path && SceneManager.sceneCount == 1) return current;
        return EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
    }

    private static void SaveScene(Scene scene)
    {
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("シーンを保存できません: " + scene.path);
        AssetDatabase.SaveAssets();
    }

    private static T FindOne<T>(Scene scene) where T : Component
    {
        T[] found = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
        if (found.Length != 1)
            throw new InvalidOperationException(typeof(T).Name + " を一意に特定できません: " + found.Length);
        return found[0];
    }

    private static SerializedProperty Property(SerializedObject data, string name)
    {
        SerializedProperty property = data.FindProperty(name);
        if (property == null) throw new InvalidOperationException("設定項目が見つかりません: " + name);
        return property;
    }

    private static void SetReferences(Component target, params (string name, UnityEngine.Object value)[] values)
    {
        var data = new SerializedObject(target);
        foreach (var value in values) Property(data, value.name).objectReferenceValue = value.value;
        data.ApplyModifiedProperties();
        EditorUtility.SetDirty(target);
        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }

    private static void SetAttackSpeed(ChaserAnimation animation, float speed)
    {
        var data = new SerializedObject(animation);
        Property(data, "_attackPlaybackSpeed").floatValue = speed;
        data.ApplyModifiedProperties();
        EditorUtility.SetDirty(animation);
        PrefabUtility.RecordPrefabInstancePropertyModifications(animation);
    }

    private static AnimationClip FindAttackClip()
    {
        if (_selectedAttackClip != null)
        {
            if (AssetDatabase.GetAssetPath(_selectedAttackClip) != AttackModel)
                throw new InvalidOperationException("Enemy_Attack.fbx内のAnimationClipを指定してください。");
            return _selectedAttackClip;
        }
        AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(AttackModel)
            .OfType<AnimationClip>().Where(x => !x.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)
                && x.length > 0f).ToArray();
        var exact = clips.Where(x => string.Equals(x.name, "Attack", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (exact.Length == 1) return exact[0];
        var named = clips.Where(x => x.name.IndexOf("attack", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        if (named.Length == 1) return named[0];
        if (clips.Length == 1) return clips[0];
        throw new InvalidOperationException("Attackクリップを一意に特定できません。上の欄で指定してください。候補: " +
            string.Join(", ", clips.Select(x => x.name)));
    }

    private static AnimatorController LoadController(string path)
    {
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (controller == null || controller.layers.Length == 0 || controller.layers[0].name != "Base Layer")
            throw new InvalidOperationException("ChaserAnimatorのBase Layerが見つかりません: " + path);
        var states = controller.layers[0].stateMachine.states;
        if (states.Count(x => x.state.name == "Walk") != 1)
            throw new InvalidOperationException("既存のWalkステートを一意に特定できません。");
        if (states.Count(x => x.state.name == "Attack") > 1)
            throw new InvalidOperationException("Attackステートが重複しています。");
        return controller;
    }

    private static Animator GetWalkAnimator(GameObject chaser)
    {
        ChaserAnimation animation = chaser.GetComponent<ChaserAnimation>();
        if (animation == null) throw new InvalidOperationException("ChaserAnimationがありません。");
        Animator walk = Property(new SerializedObject(animation), "_animator").objectReferenceValue as Animator;
        if (walk == null || walk.transform == chaser.transform)
            throw new InvalidOperationException("既存の歩行モデルのAnimatorを特定できません。");
        return walk;
    }

    private static bool CanBind(GameObject model, AnimationClip clip)
    {
        EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
        EditorCurveBinding[] objects = AnimationUtility.GetObjectReferenceCurveBindings(clip);
        if (bindings.Length + objects.Length == 0) return false;
        foreach (EditorCurveBinding binding in bindings.Concat(objects))
        {
            Transform target = string.IsNullOrEmpty(binding.path) ? model.transform : model.transform.Find(binding.path);
            if (target == null) return false;
            if (typeof(Component).IsAssignableFrom(binding.type) &&
                binding.type != typeof(Animator) && target.GetComponent(binding.type) == null) return false;
        }
        return true;
    }

    private static void ValidateBinding(GameObject chaser, AnimationClip clip, bool useSeparate)
    {
        Animator walk = GetWalkAnimator(chaser);
        if (!useSeparate && CanBind(walk.gameObject, clip)) return;
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(AttackModel);
        if (model == null || !CanBind(model, clip))
            throw new InvalidOperationException("Attackクリップの参照パスが歩行モデルにもAttackモデルにも一致しません。UnityのAnimation Previewでクリップを確認してください。");
    }

    private static void ConfigureChaserAnimation(GameObject chaser, AnimationClip attackClip, AnimatorController controller, bool useSeparate)
    {
        ValidateBinding(chaser, attackClip, useSeparate);
        Animator walk = GetWalkAnimator(chaser);
        Animator attack = walk;
        Transform oldAlternate = chaser.transform.Find(AlternateName);
        if (useSeparate || !CanBind(walk.gameObject, attackClip))
        {
            GameObject alternate;
            if (oldAlternate == null)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(AttackModel);
                alternate = (GameObject)PrefabUtility.InstantiatePrefab(model, chaser.transform);
                alternate.name = AlternateName;
                alternate.transform.localPosition = walk.transform.localPosition;
                alternate.transform.localRotation = walk.transform.localRotation;
                alternate.transform.localScale = walk.transform.localScale;
                // 既存の怪物専用ライティングのレイヤーを引き継ぐ。
                Renderer source = walk.GetComponentsInChildren<Renderer>(true).FirstOrDefault();
                if (source != null)
                    foreach (Renderer item in alternate.GetComponentsInChildren<Renderer>(true))
                    {
                        item.renderingLayerMask = source.renderingLayerMask;
                        item.gameObject.layer = source.gameObject.layer;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(item);
                    }
            }
            else alternate = oldAlternate.gameObject;
            attack = alternate.GetComponent<Animator>();
            if (attack == null) attack = alternate.AddComponent<Animator>();
            alternate.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(alternate);
            Debug.Log("[#163] Attack用モデルを終了演出時だけ表示する構成です。");
        }
        else if (oldAlternate != null)
        {
            oldAlternate.gameObject.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(oldAlternate.gameObject);
        }

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        AnimatorState walkState = machine.states.Single(x => x.state.name == "Walk").state;
        AnimatorState attackState = machine.states.FirstOrDefault(x => x.state.name == "Attack").state;
        if (attackState == null) attackState = machine.AddState("Attack", new Vector3(240f, 210f, 0f));
        attackState.motion = attackClip;
        attackState.speed = 1f;
        machine.defaultState = walkState;
        EditorUtility.SetDirty(attackState);
        EditorUtility.SetDirty(machine);
        EditorUtility.SetDirty(controller);

        walk.runtimeAnimatorController = controller;
        walk.applyRootMotion = false;
        attack.runtimeAnimatorController = controller;
        attack.applyRootMotion = false;
        EditorUtility.SetDirty(walk);
        EditorUtility.SetDirty(attack);
        PrefabUtility.RecordPrefabInstancePropertyModifications(walk);
        PrefabUtility.RecordPrefabInstancePropertyModifications(attack);
        SetReferences(chaser.GetComponent<ChaserAnimation>(), ("_attackClip", attackClip), ("_attackAnimator", attack));
    }

    private static void ValidateSceneReferences(Scene scene)
    {
        FindOne<ChaserMonster>(scene);
        FindOne<ChaserAnimation>(scene);
        FindOne<SideViewCamera>(scene);
        ExitPoint exit = FindOne<ExitPoint>(scene);
        if (exit.GoalDoor == null) throw new InvalidOperationException("ゴール扉の参照がありません。#242の適用を確認してください。");
        FindOne<OnlineRoomUI>(scene);
        ResultScreen result = FindOne<ResultScreen>(scene);
        GameObject panel = Property(new SerializedObject(result), "_panel").objectReferenceValue as GameObject;
        if (panel == null || panel.transform.Find("UI206OuterMatte") == null || panel.transform.Find("UI206ResultCard") == null)
            throw new InvalidOperationException("現行のリザルト下地・カードを一意に特定できません。");
    }

    private static GameEndPresentation ConfigureScene(Scene scene)
    {
        ValidateSceneReferences(scene);
        GameEndPresentation[] existing = scene.GetRootGameObjects()
            .SelectMany(x => x.GetComponentsInChildren<GameEndPresentation>(true)).ToArray();
        if (existing.Length > 1) throw new InvalidOperationException("終了演出管理が重複しています。");
        GameEndPresentation end;
        if (existing.Length == 1) end = existing[0];
        else
        {
            GameObject go = new GameObject("GameEndPresentation");
            SceneManager.MoveGameObjectToScene(go, scene);
            end = go.AddComponent<GameEndPresentation>();
        }

        SetReferences(end, ("_chaser", FindOne<ChaserMonster>(scene)),
            ("_chaserAnimation", FindOne<ChaserAnimation>(scene)),
            ("_exitPoint", FindOne<ExitPoint>(scene)), ("_camera", FindOne<SideViewCamera>(scene)),
            ("_result", FindOne<ResultScreen>(scene)));
        SetReferences(FindOne<OnlineRoomUI>(scene), ("_endPresentation", end));
        return end;
    }

    private static void ValidateAttackAnimation(GameObject chaser)
    {
        Animator walk = GetWalkAnimator(chaser);
        var data = new SerializedObject(chaser.GetComponent<ChaserAnimation>());
        var clip = Property(data, "_attackClip").objectReferenceValue as AnimationClip;
        var attack = Property(data, "_attackAnimator").objectReferenceValue as Animator;
        if (clip == null || AssetDatabase.GetAssetPath(clip) != AttackModel || attack == null ||
            !CanBind(attack.gameObject, clip))
            throw new InvalidOperationException("AttackのクリップまたはAnimator参照が不正です。");
        var controller = attack.runtimeAnimatorController as AnimatorController;
        if (controller == null || walk.runtimeAnimatorController != controller || controller.layers.Length == 0 ||
            controller.layers[0].stateMachine.states.Count(x => x.state.name == "Attack" && x.state.motion == clip) != 1 ||
            controller.layers[0].stateMachine.defaultState == null ||
            controller.layers[0].stateMachine.defaultState.name != "Walk")
            throw new InvalidOperationException("Walk/Attackステートの構成が不正です。");
        if (attack != walk && attack.gameObject.activeSelf)
            throw new InvalidOperationException("Attack用モデルは通常時に非表示にしてください。");
    }

    private static void ValidateScene(Scene scene)
    {
        ValidateSceneReferences(scene);
        GameEndPresentation end = FindOne<GameEndPresentation>(scene);
        var data = new SerializedObject(end);
        foreach (string field in new[] { "_chaser", "_chaserAnimation", "_exitPoint", "_camera", "_result" })
            if (Property(data, field).objectReferenceValue == null)
                throw new InvalidOperationException("終了演出の参照切れ: " + field);
        if (Property(new SerializedObject(FindOne<OnlineRoomUI>(scene)), "_endPresentation").objectReferenceValue != end)
            throw new InvalidOperationException("OnlineRoomUIの終了演出参照が不正です。");
        ChaserMonster chaser = FindOne<ChaserMonster>(scene);
        ValidateAttackAnimation(chaser.gameObject);
        Animator walk = GetWalkAnimator(chaser.gameObject);
        string expected = scene.path == SandboxScene ? SandboxController : ProductionController;
        if (AssetDatabase.GetAssetPath(walk.runtimeAnimatorController) != expected)
            throw new InvalidOperationException("本番とSandboxのController参照が混在しています。");
        Debug.Log("[#163] 設定の検証OK: " + scene.path + "。実際の表示・再生はPlay Modeで確認してください。");
    }

    private static void Validate()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != SandboxScene && scene.path != ProductionScene)
            throw new InvalidOperationException("検証または本番シーンを開いてください。");
        ValidateScene(scene);
    }
}
