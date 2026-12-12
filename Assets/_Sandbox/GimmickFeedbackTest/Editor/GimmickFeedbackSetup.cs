using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>#156 専用。人がUnityで実行する一時ツール。本番シーン・HUDは保存しない。</summary>
public static class GimmickFeedbackSetup
{
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string Sandbox = "Assets/_Sandbox/GimmickFeedbackTest";
    private const string SandboxScene = Sandbox + "/GimmickFeedbackTest.unity";
    private const string ProductionVfx = "Assets/_Project/Art/VFX";
    private const string SandboxVfx = Sandbox + "/VFX";
    private const string StagePrefabs = "Assets/_Project/Prefabs/Stage/";
    private const string Menu = "Tools/Gimmick Feedback/";
    private const string MaterialName = "M_GimmickParticle.mat";
    private static readonly string[] EffectNames =
    {
        "VFX_GimmickProgress.prefab", "VFX_GimmickProgressLost.prefab",
        "VFX_GimmickConditionComplete.prefab", "VFX_GimmickComplete.prefab"
    };
    private static readonly string[] CueNames = { "_onProgressChanged", "_onConditionCompleted", "_onResolved" };
    private static readonly int[] CueEffects = { 0, 2, 3 };

    [MenuItem(Menu + "1 Prepare Sandbox")]
    private static void PrepareSandbox() => Run(() =>
    {
        EnsureFolder(Sandbox);
        EnsureFolder(Sandbox + "/Prefabs");
        EnsureFolder(SandboxVfx);
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null)
        {
            Scene source = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
            Require(EditorSceneManager.SaveScene(source, SandboxScene, true), "検証シーンの複製に失敗しました");
        }
        Scene scene = EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
        var spawners = Components<GimmickSpawner>(scene);
        Require(spawners.Length > 0, "ギミック生成設定が見つかりません");
        foreach (GimmickSpawner spawner in spawners) IsolateSettings(spawner);

        // 固定配置は複製シーン内でのみPrefabの接続を解除し、既存の個別設定を維持する。
        var fixedRoots = new HashSet<GameObject>();
        foreach (Gimmick gimmick in Components<Gimmick>(scene))
        {
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(gimmick.gameObject);
            if (root != null) fixedRoots.Add(root);
        }
        foreach (GameObject root in fixedRoots)
            if (root != null && PrefabUtility.IsPartOfPrefabInstance(root))
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.UserAction);

        var networks = Components<RunnerNetworkSync>(scene);
        Require(networks.Length == 1, "通信管理が一意に見つかりません");
        var network = new SerializedObject(networks[0]);
        Property(network, "_soloMode").boolValue = true;
        network.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(networks[0]);

        EditorSceneManager.MarkSceneDirty(scene);
        Require(EditorSceneManager.SaveScene(scene), "検証シーンを保存できません");
        Debug.Log("[#156] Sandboxの準備が完了しました。次に Apply to Sandbox を実行してください。");
    });

    [MenuItem(Menu + "2 Apply to Sandbox")]
    private static void ApplyToSandbox() => Run(() =>
    {
        Scene scene = OpenSandbox();
        if (!scene.IsValid()) return;
        var paths = CollectSpawnPrefabs(scene, Sandbox + "/Prefabs/");
        Gimmick[] fixedGimmicks = Components<Gimmick>(scene);
        foreach (Gimmick gimmick in fixedGimmicks)
            Require(!PrefabUtility.IsPartOfPrefabInstance(gimmick),
                "固定配置が独立していません。Prepare Sandboxを実行してください: " + gimmick.name);

        GameObject[] effects = CreateSandboxVfx();
        int changed = ApplyPrefabSet(paths, effects);
        foreach (Gimmick gimmick in fixedGimmicks)
            if (ApplyEffects(gimmick, effects)) changed++;
        ApplySandboxTuning(scene);
        EditorSceneManager.MarkSceneDirty(scene);
        Require(EditorSceneManager.SaveScene(scene), "検証シーンを保存できません");
        Debug.Log("[#156] Sandbox適用完了: 対象Prefab " + paths.Count + "、固定配置 " +
            fixedGimmicks.Length + "、変更 " + changed);
    });

    [MenuItem(Menu + "3 Apply to Production")]
    private static void ApplyToProduction() => Run(() =>
    {
        // #234との競合を防ぐため、EscapeStageは参照先の取得にのみ使う。
        Scene scene = SceneManager.GetSceneByPath(SourceScene);
        bool openedHere = !scene.IsValid() || !scene.isLoaded;
        if (!openedHere)
            Require(!scene.isDirty, "本番シーンに未保存の変更があります。別担当の作業を保存・上書きしないでください");
        if (openedHere) scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Additive);
        HashSet<string> paths;
        try
        {
            paths = CollectSpawnPrefabs(scene, StagePrefabs);
            foreach (Gimmick gimmick in Components<Gimmick>(scene))
            {
                Gimmick source = PrefabUtility.GetCorrespondingObjectFromSource(gimmick);
                Require(source != null, "固定配置の元Prefabを特定できません: " + gimmick.name);
                string path = AssetDatabase.GetAssetPath(source);
                ValidatePrefab(path, StagePrefabs);
                paths.Add(path);
            }
        }
        finally
        {
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }

        if (!EditorUtility.DisplayDialog("#156 本番適用",
            "検証済みのVFXと対象ギミックPrefab " + paths.Count +
            " 件に演出を設定します。EscapeStage.unityとHUD.prefabは保存しません。担当者との編集順を確認してください。",
            "適用する", "キャンセル")) return;

        GameObject[] effects = CopyVerifiedVfx();
        int changed = ApplyPrefabSet(paths, effects);
        Debug.Log("[#156] 本番適用完了: 対象Prefab " + paths.Count + "、変更 " + changed +
            "。本番シーン・HUDは未保存です。再生して確認してください。");
    });

    private static void ApplySandboxTuning(Scene scene)
    {
        // 本番のシーン・HUDは変更せず、検証シーン内のインスタンスだけに設定する。
        var cameras = Components<SideViewCamera>(scene);
        Require(cameras.Length == 1, "横視点カメラが一意に見つかりません");
        var camera = cameras[0].GetComponent<Camera>();
        Require(camera != null, "横視点カメラにCameraがありません");
        camera.fieldOfView = 50f;
        PrefabUtility.RecordPrefabInstancePropertyModifications(camera);
        var cameraSetting = new SerializedObject(cameras[0]);
        Property(cameraSetting, "_horizontalPosition").floatValue = 0.48f;
        cameraSetting.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(cameras[0]);

        foreach (var view in Components<GimmickPanelView>(scene))
        {
            var setting = new SerializedObject(view);
            Property(setting, "_reactionScale").floatValue = 1.6f;
            Property(setting, "_reactionAngle").floatValue = 30f;
            Property(setting, "_reactionSeconds").floatValue = 0.7f;
            Property(setting, "_completeReactionScale").floatValue = 1.9f;
            Property(setting, "_completeReactionAngle").floatValue = 35f;
            Property(setting, "_completeReactionSeconds").floatValue = 0.8f;
            setting.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(view);
        }
    }

    private static void Run(Action action)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[#156] Playモードを終了してから実行してください");
            return;
        }
        try { action(); }
        catch (Exception exception) { Debug.LogError("[#156] 処理を中止しました: " + exception); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static T[] Components<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

    private static SerializedProperty Property(SerializedObject source, string name)
    {
        SerializedProperty property = source.FindProperty(name);
        Require(property != null, "設定項目が見つかりません: " + name);
        return property;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        Require(slash > 0, "無効なフォルダ: " + path);
        EnsureFolder(path.Substring(0, slash));
        Require(!string.IsNullOrEmpty(AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1))),
            "フォルダを作成できません: " + path);
    }

    private static void CopyIfMissing(string source, string destination)
    {
        if (AssetDatabase.LoadMainAssetAtPath(destination) != null) return;
        Require(AssetDatabase.CopyAsset(source, destination), "複製できません: " + source);
    }

    private static string IsolatedPath(string source)
    {
        string guid = AssetDatabase.AssetPathToGUID(source);
        Require(!string.IsNullOrEmpty(guid), "元アセットのGUIDがありません: " + source);
        return Sandbox + "/Prefabs/" + Path.GetFileNameWithoutExtension(source) +
            "_" + guid.Substring(0, 8) + Path.GetExtension(source);
    }

    private static void IsolateSettings(GimmickSpawner spawner)
    {
        var serialized = new SerializedObject(spawner);
        var settingField = Property(serialized, "_settings");
        var settings = settingField.objectReferenceValue as GimmickPlacementSettings;
        Require(settings != null, "配置設定がありません: " + spawner.name);
        string source = AssetDatabase.GetAssetPath(settings);
        if (!source.StartsWith(Sandbox + "/", StringComparison.Ordinal))
        {
            string destination = IsolatedPath(source);
            CopyIfMissing(source, destination);
            settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(destination);
            Require(settings != null, "配置設定の複製に失敗しました");
            settingField.objectReferenceValue = settings;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(spawner);
        }
        var copy = new SerializedObject(settings);
        var entries = Property(copy, "_entries");
        for (int i = 0; i < entries.arraySize; i++)
        {
            var prefabField = entries.GetArrayElementAtIndex(i).FindPropertyRelative("_prefab");
            var gimmick = prefabField.objectReferenceValue as Gimmick;
            Require(gimmick != null, "出現候補がありません: " + i);
            string path = AssetDatabase.GetAssetPath(gimmick);
            if (path.StartsWith(Sandbox + "/Prefabs/", StringComparison.Ordinal)) continue;
            ValidatePrefab(path, StagePrefabs);
            string destination = IsolatedPath(path);
            CopyIfMissing(path, destination);
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(destination);
            Require(root != null && root.GetComponent<Gimmick>() != null, "複製したPrefabが無効です: " + destination);
            prefabField.objectReferenceValue = root.GetComponent<Gimmick>();
        }
        copy.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssetIfDirty(settings);
    }

    private static Scene OpenSandbox()
    {
        Require(AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) != null, "Prepare Sandboxを先に実行してください");
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return default;
        return EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
    }

    private static void ValidatePrefab(string path, string allowedRoot)
    {
        Require(!string.IsNullOrEmpty(path) && path.StartsWith(allowedRoot, StringComparison.Ordinal),
            "対象外のPrefab参照: " + path);
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Require(root != null && root.GetComponent<Gimmick>() != null, "元PrefabのルートにGimmickがありません: " + path);
    }

    private static HashSet<string> CollectSpawnPrefabs(Scene scene, string allowedRoot)
    {
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var spawners = Components<GimmickSpawner>(scene);
        Require(spawners.Length > 0, "ギミック生成管理が見つかりません");
        foreach (GimmickSpawner spawner in spawners)
        {
            var settings = Property(new SerializedObject(spawner), "_settings").objectReferenceValue as GimmickPlacementSettings;
            Require(settings != null, "配置設定が見つかりません");
            foreach (var entry in settings.Entries)
            {
                Require(entry != null && entry.Prefab != null, "出現候補が未設定です");
                string path = AssetDatabase.GetAssetPath(entry.Prefab);
                ValidatePrefab(path, allowedRoot);
                paths.Add(path);
            }
        }
        Require(paths.Count > 0, "対象Prefabがありません");
        return paths;
    }

    private static GameObject[] CreateSandboxVfx()
    {
        EnsureFolder(SandboxVfx);
        string path = SandboxVfx + "/" + MaterialName;
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            Require(shader != null, "URPのParticle Unlitシェーダーが見つかりません");
            material = new Material(shader) { name = "M_GimmickParticle" };
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.SetOverrideTag("RenderType", "Transparent");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
            AssetDatabase.CreateAsset(material, path);
        }
        var cyan = new Color(0.35f, 0.92f, 1f, 1f);
        var white = new Color(0.90f, 1f, 1f, 1f);
        var orange = new Color(1f, 0.48f, 0.18f, 1f);
        return new[]
        {
            CreateVfx(0, material, cyan, 0.30f, 12, 0.11f, 0.288f, 2.88f),
            CreateVfx(1, material, orange, 0.30f, 12, 0.11f, 0.288f, 2.88f),
            CreateVfx(2, material, cyan, 0.50f, 24, 0.15f, 0.45f, 4.32f),
            CreateVfx(3, material, white, 0.80f, 44, 0.20f, 0.684f, 5.76f)
        };
    }

    private static GameObject CreateVfx(int index, Material material, Color color, float seconds,
        int count, float size, float radius, float speed)
    {
        string path = SandboxVfx + "/" + EffectNames[index];
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null)
        {
            // #156で生成済みのVFXを再制作せず、承認された大きさ・拡散だけを更新する。
            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var emitter = contents.transform.Find("Particles");
                var particle = emitter != null ? emitter.GetComponent<ParticleSystem>() : null;
                Require(particle != null, "生成済みVFXの粒子が見つかりません: " + path);
                var main = particle.main;
                main.startSize = new ParticleSystem.MinMaxCurve(size * 0.55f, size);
                main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.35f, speed);
                var shape = particle.shape;
                shape.radius = radius;
                Require(PrefabUtility.SaveAsPrefabAsset(contents, path) != null, "VFXを更新できません: " + path);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }
        var root = new GameObject(Path.GetFileNameWithoutExtension(path));
        try
        {
            var lifetime = new SerializedObject(root.AddComponent<EffectLifetime>());
            Property(lifetime, "_lifetime").floatValue = seconds + 0.05f;
            lifetime.ApplyModifiedPropertiesWithoutUndo();
            var emitter = new GameObject("Particles");
            emitter.transform.SetParent(root.transform, false);
            emitter.transform.localPosition = new Vector3(0f, 1.1f, 0f);
            ParticleSystem particle = emitter.AddComponent<ParticleSystem>();
            particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particle.main;
            main.loop = false;
            main.playOnAwake = true;
            main.duration = seconds;
            main.startLifetime = new ParticleSystem.MinMaxCurve(seconds * 0.55f, seconds);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.35f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.55f, size);
            main.startColor = color;
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.maxParticles = count;
            var emission = particle.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var shape = particle.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = radius;
            var fade = particle.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            var renderer = emitter.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.alignment = ParticleSystemRenderSpace.View;
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Require(prefab != null, "VFXを保存できません: " + path);
            return prefab;
        }
        finally { Object.DestroyImmediate(root); }
    }

    private static void CheckSandboxDependencies(string path, params string[] allowed)
    {
        foreach (string dependency in AssetDatabase.GetDependencies(path, true))
            if (dependency.StartsWith("Assets/_Sandbox/", StringComparison.Ordinal) &&
                dependency != path && !allowed.Contains(dependency))
                throw new InvalidOperationException("本番へ持ち込めない検証素材への参照: " + dependency);
    }

    private static GameObject[] CopyVerifiedVfx()
    {
        string sourceMaterial = SandboxVfx + "/" + MaterialName;
        Require(AssetDatabase.LoadAssetAtPath<Material>(sourceMaterial) != null, "先にSandboxでVFXを作成してください");
        CheckSandboxDependencies(sourceMaterial);
        foreach (string name in EffectNames)
        {
            string source = SandboxVfx + "/" + name;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(source);
            Require(asset != null && asset.GetComponent<EffectLifetime>() != null, "検証VFXが無効です: " + name);
            CheckSandboxDependencies(source, sourceMaterial);
        }
        EnsureFolder(ProductionVfx);
        string destMaterial = ProductionVfx + "/" + MaterialName;
        CopyIfMissing(sourceMaterial, destMaterial);
        Material material = AssetDatabase.LoadAssetAtPath<Material>(destMaterial);
        Require(material != null, "本番用マテリアルが無効です");
        CheckSandboxDependencies(destMaterial);

        var result = new GameObject[EffectNames.Length];
        for (int i = 0; i < EffectNames.Length; i++)
        {
            string source = SandboxVfx + "/" + EffectNames[i];
            string destination = ProductionVfx + "/" + EffectNames[i];
            CopyIfMissing(source, destination);
            var root = PrefabUtility.LoadPrefabContents(destination);
            try
            {
                bool changed = false;
                foreach (var renderer in root.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    if (AssetDatabase.GetAssetPath(renderer.sharedMaterial) != sourceMaterial) continue;
                    renderer.sharedMaterial = material;
                    changed = true;
                }
                if (changed) Require(PrefabUtility.SaveAsPrefabAsset(root, destination) != null,
                    "本番VFXを保存できません: " + destination);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            CheckSandboxDependencies(destination);
            result[i] = AssetDatabase.LoadAssetAtPath<GameObject>(destination);
            Require(result[i] != null && result[i].GetComponent<EffectLifetime>() != null,
                "本番VFXが無効です: " + destination);
        }
        return result;
    }

    private static int ApplyPrefabSet(HashSet<string> paths, GameObject[] effects)
    {
        // 参照される元Prefabから先に処理し、派生Prefabで演出が二重にならないようにする。
        var ordered = new List<string>();
        var visited = new HashSet<string>();
        foreach (string path in paths.OrderBy(p => p, StringComparer.Ordinal))
            Visit(path, paths, visited, ordered);
        int changed = 0;
        foreach (string path in ordered)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var gimmick = root.GetComponent<Gimmick>();
                Require(gimmick != null, "Gimmickがありません: " + path);
                if (!ApplyEffects(gimmick, effects)) continue;
                Require(PrefabUtility.SaveAsPrefabAsset(root, path) != null, "Prefabを保存できません: " + path);
                changed++;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        return changed;
    }

    private static void Visit(string path, HashSet<string> paths, HashSet<string> visited, List<string> ordered)
    {
        if (!visited.Add(path)) return;
        foreach (string dependency in AssetDatabase.GetDependencies(path, false))
            if (dependency != path && paths.Contains(dependency)) Visit(dependency, paths, visited, ordered);
        ordered.Add(path);
    }

    private static bool ApplyEffects(Gimmick gimmick, GameObject[] effects)
    {
        // 既存の演出・音声・Animatorは上書きしない。既に同じVFXがあれば重ねない。
        var existing = gimmick.GetComponents<GimmickPresentationEffect>();
        GimmickPresentationEffect added = null;
        for (int i = 0; i < CueNames.Length; i++)
        {
            GameObject effect = effects[CueEffects[i]];
            bool configured = false;
            foreach (GimmickPresentationEffect component in existing)
            {
                if (!component.enabled) continue;
                var serialized = new SerializedObject(component);
                if (i == 1 && Property(serialized, "_conditionNodeId").intValue != -1) continue;
                if (Property(serialized, CueNames[i]).FindPropertyRelative("_effectPrefab").objectReferenceValue == effect)
                {
                    configured = true;
                    break;
                }
            }
            if (configured) continue;
            if (added == null) added = gimmick.gameObject.AddComponent<GimmickPresentationEffect>();
            var setting = new SerializedObject(added);
            Property(setting, CueNames[i]).FindPropertyRelative("_effectPrefab").objectReferenceValue = effect;
            setting.ApplyModifiedPropertiesWithoutUndo();
        }
        return added != null;
    }
}
