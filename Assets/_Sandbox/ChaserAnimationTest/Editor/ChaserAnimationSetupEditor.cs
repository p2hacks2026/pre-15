using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>#134の検証と本番Prefabへの反映に使用する一時ツール。</summary>
public static class ChaserAnimationSetupEditor
{
    private const string ModelPath = "Assets/_Project/Art/Models/Enemy_01.fbx";
    private const string PrefabPath = "Assets/_Project/Prefabs/Enemy/Chaser.prefab";
    private const string ControllerPath = "Assets/_Project/Art/Animations/ChaserAnimator.controller";
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SandboxFolder = "Assets/_Sandbox/ChaserAnimationTest";
    private const string SandboxScene = SandboxFolder + "/ChaserAnimationTest.unity";

    [MenuItem("Tools/Chaser/Setup Animation")]
    public static void SetupAnimation()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        try
        {
            var (controller, avatar) = PrepareAnimation();
            EnsureFolder(SandboxFolder);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null &&
                !AssetDatabase.CopyAsset(SourceScene, SandboxScene))
                throw new InvalidOperationException("検証シーンを複製できませんでした。");

            var scene = EditorSceneManager.OpenScene(SandboxScene);
            var chasers = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ChaserMonster>(true)).ToArray();
            if (chasers.Length != 1)
                throw new InvalidOperationException("検証シーン内のChaserが一意に見つかりません。");

            // シーンインスタンスのOverrideのみを変更し、本番Prefabは検証後まで触らない。
            Configure(chasers[0], controller, avatar, true);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("検証シーンを保存できませんでした。");
            AssetDatabase.SaveAssets();
            Selection.activeGameObject = chasers[0].gameObject;
            Debug.Log("[Chaserアニメーション] Sandboxの準備が完了しました。");
        }
        catch (Exception ex)
        {
            Debug.LogError("[Chaserアニメーション] " + ex.Message);
        }
    }

    [MenuItem("Tools/Chaser/Apply Animation To Prefab")]
    public static void ApplyAnimationToPrefab()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null)
        {
            Debug.LogError("[Chaserアニメーション] 先にSetup Animationを実行してください。");
            return;
        }

        if (!EditorUtility.DisplayDialog("Chaserアニメーション",
                "Sandboxでの確認が完了しましたか？ 本番Chaser Prefabに反映します。", "反映", "中止"))
            return;

        GameObject root = null;
        try
        {
            var (controller, avatar) = PrepareAnimation();
            root = PrefabUtility.LoadPrefabContents(PrefabPath);
            var chaser = root.GetComponent<ChaserMonster>();
            if (chaser == null)
                throw new InvalidOperationException("本番PrefabにChaserMonsterがありません。");
            Configure(chaser, controller, avatar, false);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool success);
            if (!success) throw new InvalidOperationException("本番Prefabを保存できませんでした。");
            AssetDatabase.SaveAssets();
            Debug.Log("[Chaserアニメーション] 本番Prefabへの反映が完了しました。");
        }
        catch (Exception ex)
        {
            Debug.LogError("[Chaserアニメーション] " + ex.Message);
        }
        finally
        {
            if (root != null) PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static (AnimatorController, Avatar) PrepareAnimation()
    {
        var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null) throw new InvalidOperationException("Enemy_01.fbxがありません。");

        var clips = importer.clipAnimations;
        if (clips.Length == 0) clips = importer.defaultClipAnimations;
        var candidates = clips.Where(clip => IsWalk(clip.name) || IsWalk(clip.takeName)).ToArray();
        if (candidates.Length != 1)
            throw new InvalidOperationException("Vesper Rigの歩行クリップを一意に特定できません。Animationタブを確認してください。");

        var walk = candidates[0];
        string clipName = walk.name;
        string rootNode = importer.motionNodeName;
        if (string.IsNullOrEmpty(rootNode))
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (model == null) throw new InvalidOperationException("モデルを読み込めません。");
            var rigs = model.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name == "Vesper Rig").ToArray();
            if (rigs.Length != 1)
                throw new InvalidOperationException("RigタブでRoot NodeをVesper Rigに設定してください。");
            rootNode = AnimationUtility.CalculateTransformPath(rigs[0], model.transform);
        }

        bool needsImport = importer.animationType != ModelImporterAnimationType.Generic ||
            importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel ||
            !importer.importAnimation || importer.motionNodeName != rootNode ||
            !walk.loopTime || !walk.loopPose || walk.lockRootPositionXZ;
        if (needsImport)
        {
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = true;
            importer.motionNodeName = rootNode;
            walk.loopTime = true;
            walk.loopPose = true;
            // 水平移動は骨格に焼き込まず、Root Motionとして分離する。
            walk.lockRootPositionXZ = false;
            importer.clipAnimations = clips;
            importer.SaveAndReimport();
        }

        var assets = AssetDatabase.LoadAllAssetsAtPath(ModelPath);
        var animation = assets.OfType<AnimationClip>().SingleOrDefault(clip => clip.name == clipName);
        var avatar = assets.OfType<Avatar>().FirstOrDefault(a => a.isValid && !a.isHuman);
        if (animation == null || avatar == null)
            throw new InvalidOperationException("歩行クリップまたは有効なGeneric Avatarを取得できません。");

        EnsureFolder("Assets/_Project/Art/Animations");
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            if (AssetDatabase.LoadMainAssetAtPath(ControllerPath) != null)
                throw new InvalidOperationException("Controllerの生成先に別のアセットがあります。");
            controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var machine = controller.layers[0].stateMachine;
            var state = machine.AddState("Walk");
            state.motion = animation;
            machine.defaultState = state;
            EditorUtility.SetDirty(controller);
        }
        else
        {
            // 既存のControllerを無断で上書きしない。
            var layers = controller.layers;
            if (layers.Length != 1 || layers[0].stateMachine.states.Length != 1 ||
                layers[0].stateMachine.defaultState == null ||
                layers[0].stateMachine.defaultState.motion != animation)
                throw new InvalidOperationException("既存のChaserAnimatorの構成が異なります。内容を確認してください。");
        }

        return (controller, avatar);
    }

    private static bool IsWalk(string name)
    {
        return !string.IsNullOrEmpty(name) &&
            name.StartsWith("Vesper Rig|", StringComparison.OrdinalIgnoreCase) &&
            name.TrimEnd().EndsWith("forward mud walk", StringComparison.OrdinalIgnoreCase);
    }

    private static void Configure(ChaserMonster chaser, AnimatorController controller, Avatar avatar, bool useUndo)
    {
        var model = chaser.transform.Find("Enemy_01");
        if (model == null) throw new InvalidOperationException("Chaserの子Enemy_01がありません。");

        var animator = model.GetComponent<Animator>();
        if (animator == null)
            animator = useUndo ? Undo.AddComponent<Animator>(model.gameObject) : model.gameObject.AddComponent<Animator>();

        if (useUndo) Undo.RecordObject(animator, "Chaser Animatorの設定");
        animator.runtimeAnimatorController = controller;
        animator.avatar = avatar;
        animator.applyRootMotion = false;
        animator.updateMode = AnimatorUpdateMode.Normal;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        EditorUtility.SetDirty(animator);

        var playback = chaser.GetComponent<ChaserAnimation>();
        if (playback == null)
            playback = useUndo ? Undo.AddComponent<ChaserAnimation>(chaser.gameObject) : chaser.gameObject.AddComponent<ChaserAnimation>();

        var serialized = new SerializedObject(playback);
        serialized.FindProperty("_animator").objectReferenceValue = animator;
        serialized.ApplyModifiedProperties();
        EditorUtility.SetDirty(playback);
        if (useUndo)
        {
            PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
            PrefabUtility.RecordPrefabInstancePropertyModifications(playback);
        }
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int separator = path.LastIndexOf('/');
        string parent = path.Substring(0, separator);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(separator + 1));
        if (!AssetDatabase.IsValidFolder(path))
            throw new InvalidOperationException("フォルダを作成できません: " + path);
    }
}
