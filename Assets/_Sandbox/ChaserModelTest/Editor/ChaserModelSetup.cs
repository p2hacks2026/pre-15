using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#131の敵モデルを検証し、調整したTransformだけを本番に反映する一時ツール。</summary>
internal static class ChaserModelSetup
{
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string TestScene = "Assets/_Sandbox/ChaserModelTest/ChaserModelTest.unity";
    private const string ChaserPrefab = "Assets/_Project/Prefabs/Enemy/Chaser.prefab";
    private const string EnemyModel = "Assets/_Project/Art/Models/Enemy_01.fbx";
    private const string ModelName = "Enemy_01";

    [MenuItem("Tools/Chaser Model/Create Sandbox")]
    private static void CreateSandbox()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) != null)
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var model = LoadModel();
        if (model == null) return;

        if (!AssetDatabase.CopyAsset(SourceScene, TestScene))
        {
            Debug.LogError("[Chaser Model] 本番シーンを複製できませんでした。");
            return;
        }

        var scene = EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
        try
        {
            var chaser = FindChaser(scene);
            if (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(chaser.gameObject) != ChaserPrefab)
                throw new InvalidOperationException("ChaserのPrefab参照が想定と異なります。");

            var body = chaser.transform.Find("Body");
            if (body == null) throw new InvalidOperationException("仮モデルBodyが見つかりません。");
            var targetBounds = GetBounds(body.gameObject);

            // コピー先だけを展開し、シーン内のChaserへの参照を保持する。
            PrefabUtility.UnpackPrefabInstance(chaser.gameObject, PrefabUnpackMode.OutermostRoot,
                InteractionMode.AutomatedAction);
            body = chaser.transform.Find("Body");
            var instance = CreateModel(model, chaser.transform);
            var bounds = GetBounds(instance);
            if (bounds.size.y <= 0.0001f || targetBounds.size.y <= 0.0001f)
                throw new InvalidOperationException("モデルの高さを取得できません。");

            // 仮モデルの高さ・底面・中心を初期値にする。向きなどは人が調整する。
            instance.transform.localScale *= targetBounds.size.y / bounds.size.y;
            bounds = GetBounds(instance);
            var delta = new Vector3(targetBounds.center.x - bounds.center.x,
                targetBounds.min.y - bounds.min.y, targetBounds.center.z - bounds.center.z);
            instance.transform.localPosition += chaser.transform.InverseTransformVector(delta);
            UnityEngine.Object.DestroyImmediate(body.gameObject);

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("検証シーンを保存できませんでした。");
            Selection.activeGameObject = instance;
            Debug.Log("[Chaser Model] Sandbox作成完了。Enemy_01のTransformを調整して保存してください。");
        }
        catch (Exception ex)
        {
            Debug.LogError("[Chaser Model] Sandbox作成失敗。本番Prefabは変更していません。 " + ex.Message);
        }
    }

    [MenuItem("Tools/Chaser Model/Apply to Production")]
    private static void ApplyToProduction()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = SceneManager.GetActiveScene();
        if (scene.path != TestScene || scene.isDirty)
        {
            Debug.LogError("[Chaser Model] Sandboxを開き、調整後のシーンを保存してから実行してください。");
            return;
        }

        GameObject root = null;
        try
        {
            var chaser = FindChaser(scene);
            var source = chaser.transform.Find(ModelName);
            if (source == null || chaser.transform.Find("Body") != null ||
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(source.gameObject) != EnemyModel)
                throw new InvalidOperationException("Sandboxのモデル構成を確認してください。");

            GetBounds(source.gameObject);
            var model = LoadModel();
            if (model == null) return;

            if (!EditorUtility.DisplayDialog("Chaserモデル反映",
                    "調整した位置・回転・スケールを本番Chaser.prefabに反映します。追跡設定は変更しません。",
                    "反映", "キャンセル")) return;

            root = PrefabUtility.LoadPrefabContents(ChaserPrefab);
            if (root.GetComponent<ChaserMonster>() == null)
                throw new InvalidOperationException("本番Chaserの構成が想定と異なります。");

            var body = root.transform.Find("Body");
            var existing = root.transform.Find(ModelName);
            if ((body == null) == (existing == null))
                throw new InvalidOperationException("本番Chaserの子オブジェクト構成が想定と異なります。");

            if (existing != null &&
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(existing.gameObject) != EnemyModel)
                throw new InvalidOperationException("本番モデルの参照先が想定と異なります。");

            var instance = existing != null ? existing.gameObject : CreateModel(model, root.transform);
            instance.transform.localPosition = source.localPosition;
            instance.transform.localRotation = source.localRotation;
            instance.transform.localScale = source.localScale;
            if (body != null) UnityEngine.Object.DestroyImmediate(body.gameObject);

            PrefabUtility.SaveAsPrefabAsset(root, ChaserPrefab, out bool success);
            if (!success) throw new InvalidOperationException("本番Prefabを保存できませんでした。");
            Debug.Log("[Chaser Model] 本番Prefabへの反映完了。EscapeStageで表示と動作を確認してください。");
        }
        catch (Exception ex)
        {
            Debug.LogError("[Chaser Model] 本番反映失敗: " + ex.Message);
        }
        finally
        {
            if (root != null) PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static GameObject LoadModel()
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(EnemyModel);
        if (model == null) Debug.LogError("[Chaser Model] Enemy_01.fbxが見つかりません。");
        return model;
    }

    private static ChaserMonster FindChaser(Scene scene)
    {
        var matches = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<ChaserMonster>(true)).ToArray();
        if (matches.Length != 1) throw new InvalidOperationException("Chaserが1体ではありません。");
        return matches[0];
    }

    private static GameObject CreateModel(GameObject model, Transform parent)
    {
        var instance = PrefabUtility.InstantiatePrefab(model, parent) as GameObject;
        if (instance == null) throw new InvalidOperationException("モデルを生成できません。");
        instance.name = ModelName;
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        return instance;
    }

    private static Bounds GetBounds(GameObject target)
    {
        var renderers = target.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) throw new InvalidOperationException("Rendererが見つかりません。");
        var bounds = renderers[0].bounds;
        foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
        return bounds;
    }
}
