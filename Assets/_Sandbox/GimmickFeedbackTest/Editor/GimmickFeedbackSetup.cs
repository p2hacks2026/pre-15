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

/// <summary>#156 専用。人がUnityで実行する一時ツール。承認された本番カメラとギミック演出だけを適用する。</summary>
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
    private const string FlashTextureName = "T_GimmickFlash.png";
    private const string PanelFlashTextureName = "T_GimmickPanelFlash.png";
    private const float CameraFov = 50f;
    private const float CameraHorizontalPosition = 0.68f;
    private const float CameraLookHeightOffset = 3.4f;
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
        // 本番シーンを開くが、他のシーン・HUDのPrefabアセットは保存しない。
        Scene scene = SceneManager.GetSceneByPath(SourceScene);
        bool openedHere = !scene.IsValid() || !scene.isLoaded;
        if (!openedHere)
            Require(!scene.isDirty, "本番シーンに未保存の変更があります。保存または取り消してから再実行してください");
        if (openedHere) scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Additive);
        try
        {
            Require(scene.path == SourceScene && !scene.isDirty, "本番シーンが変更済みです。適用を中止しました");
            var paths = CollectSpawnPrefabs(scene, StagePrefabs);
            foreach (Gimmick gimmick in Components<Gimmick>(scene))
            {
                Gimmick source = PrefabUtility.GetCorrespondingObjectFromSource(gimmick);
                Require(source != null, "固定配置の元Prefabを特定できません: " + gimmick.name);
                string path = AssetDatabase.GetAssetPath(source);
                ValidatePrefab(path, StagePrefabs);
                paths.Add(path);
            }

            // 素材作成の前に対象と設定を検証する。
            SideViewCamera sideView = GetSideViewCamera(scene);
            var cameraSetting = new SerializedObject(sideView);
            Property(cameraSetting, "_horizontalPosition");
            Property(cameraSetting, "_lookHeightOffset");
            CheckSandboxDependencies(SourceScene);
            foreach (string path in paths) CheckSandboxDependencies(path);

            if (!EditorUtility.DisplayDialog("#156 本番適用",
                "検証済みのVFXと対象ギミックPrefab " + paths.Count +
                " 件に演出を設定します。\nEscapeStage.unityのカメラのみ調整します。" +
                "\nFOV: 50 / Look Height Offset: 3.4 / Horizontal Position: 0.68" +
                "\nHUD.prefab・開始演出・通信設定は変更しません。#234より先に適用することを確認してください。",
                "適用する", "キャンセル")) return;

            GameObject[] effects = CopyVerifiedVfx();
            int changed = ApplyPrefabSet(paths, effects);
            foreach (string path in paths) CheckSandboxDependencies(path);
            Require(!scene.isDirty, "カメラ適用前に本番シーンの別の変更を検出しました。保存せず確認してください");

            ApplyCameraTuning(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene), "本番シーンの保存に失敗しました");
            VerifyCameraTuning(sideView);
            CheckSandboxDependencies(SourceScene);
            Debug.Log("[#156] 本番適用完了: 対象Prefab " + paths.Count + "、変更 " + changed +
                "、FOV=" + CameraFov + "、Look Height Offset=" + CameraLookHeightOffset +
                "、Horizontal Position=" + CameraHorizontalPosition +
                "。本番シーンのカメラ設定を保存しました。HUD.prefabは変更していません。");
        }
        finally
        {
            if (openedHere && scene.IsValid() && scene.isLoaded)
                EditorSceneManager.CloseScene(scene, true);
        }
    });

    private static SideViewCamera GetSideViewCamera(Scene scene)
    {
        var cameras = Components<SideViewCamera>(scene);
        Require(cameras.Length == 1, "横視点カメラが一意に見つかりません");
        Require(cameras[0].GetComponent<Camera>() != null, "横視点カメラにCameraがありません");
        return cameras[0];
    }

    private static void ApplyCameraTuning(Scene scene)
    {
        SideViewCamera sideView = GetSideViewCamera(scene);
        Camera camera = sideView.GetComponent<Camera>();
        camera.fieldOfView = CameraFov;
        PrefabUtility.RecordPrefabInstancePropertyModifications(camera);

        var setting = new SerializedObject(sideView);
        Property(setting, "_horizontalPosition").floatValue = CameraHorizontalPosition;
        Property(setting, "_lookHeightOffset").floatValue = CameraLookHeightOffset;
        setting.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(sideView);
        VerifyCameraTuning(sideView);
    }

    private static void VerifyCameraTuning(SideViewCamera sideView)
    {
        var setting = new SerializedObject(sideView);
        Require(Mathf.Approximately(sideView.GetComponent<Camera>().fieldOfView, CameraFov) &&
            Mathf.Approximately(Property(setting, "_horizontalPosition").floatValue, CameraHorizontalPosition) &&
            Mathf.Approximately(Property(setting, "_lookHeightOffset").floatValue, CameraLookHeightOffset),
            "カメラ設定が一致しません");
    }

    private static void ApplySandboxTuning(Scene scene)
    {
        // Sandboxと本番のカメラ設定を同じ値にする。
        ApplyCameraTuning(scene);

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

    // 柔らかい円形フラッシュのアルファを生成する。既存の画像素材は変更しない。
    private static Texture2D GetOrCreateFlashTexture(string name, bool broad)
    {
        string path = SandboxVfx + "/" + name;
        if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) == null)
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x + 0.5f) / size * 2f - 1f;
                        float dy = (y + 0.5f) / size * 2f - 1f;
                        float radius = Mathf.Sqrt(dx * dx + dy * dy);
                        float halo = Mathf.Clamp01(1f - radius);
                        float core = Mathf.Clamp01(1f - radius / 0.38f);
                        // 背面用は中心から外側まで広がる柔らかい分布にする。
                        float alpha = broad ? Mathf.Pow(Mathf.Clamp01(1f - radius * radius), 2f) :
                            Mathf.Clamp01(0.68f * halo * halo + 0.42f * core);
                        pixels[y * size + x] = new Color32(255, 255, 255,
                            (byte)Mathf.RoundToInt(alpha * 255f));
                    }
                texture.SetPixels32(pixels);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(texture); }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Require(importer != null, "フラッシュ画像をインポートできません");
            importer.textureType = TextureImporterType.Default;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
        var result = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        Require(result != null, "フラッシュ画像が見つかりません");
        return result;
    }

    private static GameObject[] CreateSandboxVfx()
    {
        EnsureFolder(SandboxVfx);
        Texture2D texture = GetOrCreateFlashTexture(FlashTextureName, false);
        Texture2D panelTexture = GetOrCreateFlashTexture(PanelFlashTextureName, true);
        string path = SandboxVfx + "/" + MaterialName;
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        Require(shader != null, "URPのParticle Unlitシェーダーが見つかりません");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = "M_GimmickParticle" };
            AssetDatabase.CreateAsset(material, path);
        }
        // 同名の#156素材を再利用し、粒子の色とアルファを加算フラッシュに変える。
        material.shader = shader;
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", new Color(2.7f, 2.7f, 2.7f, 1f));
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 2f);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.One);
        material.SetFloat("_ZWrite", 0f);
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.DisableKeyword("_ALPHAMODULATE_ON");
        material.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssetIfDirty(material);

        // SciFiLaserDeviceのセーフランプ (0.03, 2.7, 0.46) の色相をそのまま使う。
        var green = new Color(0.03f / 2.7f, 1f, 0.46f / 2.7f, 1f);
        var orange = new Color(1f, 0.48f, 0.18f, 1f);
        return new[]
        {
            CreateVfx(0, material, green, 0.30f, 1.65f, 0.12f, panelTexture),
            CreateVfx(1, material, orange, 0.30f, 1.7f, 0.70f),
            CreateVfx(2, material, green, 0.50f, 1.8f, 0.25f, panelTexture),
            CreateVfx(3, material, green, 0.80f, 1.95f, 0.40f, panelTexture)
        };
    }

    private static GameObject CreateVfx(int index, Material material, Color color, float seconds,
        float size, float strength, Texture2D panelTexture = null)
    {
        string path = SandboxVfx + "/" + EffectNames[index];
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        bool isNew = existing == null;
        var root = isNew ? new GameObject(Path.GetFileNameWithoutExtension(path)) :
            PrefabUtility.LoadPrefabContents(path);
        try
        {
            var lifetime = root.GetComponent<EffectLifetime>();
            if (lifetime == null) lifetime = root.AddComponent<EffectLifetime>();
            var lifeSetting = new SerializedObject(lifetime);
            Property(lifeSetting, "_lifetime").floatValue = seconds + 0.05f;
            lifeSetting.ApplyModifiedPropertiesWithoutUndo();

            Transform emitter = root.transform.Find("Particles");
            if (panelTexture != null)
            {
                // 既存の演出PrefabのGUIDと参照を保ったまま、旧3D発光を無効化する。
                if (emitter != null) emitter.gameObject.SetActive(false);
                var flash = root.GetComponent<GimmickPanelFlash>();
                if (flash == null) flash = root.AddComponent<GimmickPanelFlash>();
                var settings = new SerializedObject(flash);
                Property(settings, "_texture").objectReferenceValue = panelTexture;
                Property(settings, "_color").colorValue = color;
                Property(settings, "_coverage").vector2Value = new Vector2(size, size);
                Property(settings, "_duration").floatValue = seconds;
                Property(settings, "_opacity").floatValue = strength;
                settings.ApplyModifiedPropertiesWithoutUndo();
                flash.enabled = true;
            }
            else
            {
                // 未適用の進捗減少用素材は従来の警告フラッシュを維持する。
                if (emitter == null)
                {
                    emitter = new GameObject("Particles").transform;
                    emitter.SetParent(root.transform, false);
                }
                emitter.gameObject.SetActive(true);
                emitter.localPosition = new Vector3(0f, 1.4f, -0.20f);
                emitter.localRotation = Quaternion.identity;
                emitter.localScale = Vector3.one;
                var particle = emitter.GetComponent<ParticleSystem>();
                if (particle == null) particle = emitter.gameObject.AddComponent<ParticleSystem>();
                ConfigureFlash(particle, material, color, seconds, size, strength);
            }
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Require(prefab != null, "VFXを保存できません: " + path);
        }
        finally
        {
            if (isNew) Object.DestroyImmediate(root);
            else PrefabUtility.UnloadPrefabContents(root);
        }
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var saved = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Require(saved != null, "VFXを再読み込みできません: " + path);
        if (panelTexture != null)
        {
            var flash = saved.GetComponent<GimmickPanelFlash>();
            var old = saved.transform.Find("Particles");
            Require(flash != null && flash.enabled && (old == null || !old.gameObject.activeSelf),
                "背面フラッシュへの切り替えが保存されていません: " + path);
            var settings = new SerializedObject(flash);
            Require(Property(settings, "_texture").objectReferenceValue == panelTexture &&
                Mathf.Approximately(Property(settings, "_opacity").floatValue, strength) &&
                Property(settings, "_coverage").vector2Value == new Vector2(size, size),
                "背面フラッシュの設定が保存されていません: " + path);
            Debug.Log("[#156] 背面フラッシュ更新: " + EffectNames[index] +
                " 範囲=" + size + "倍、アルファ=" + strength);
        }
        return saved;
    }

    private static void ConfigureFlash(ParticleSystem particle, Material material, Color color,
        float seconds, float size, float strength)
    {
        // 発光板は1枚のみ、速度ゼロ。飛散する粒子ではなく単発の面発光を描く。
        particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = particle.main;
        main.loop = false;
        main.playOnAwake = true;
        main.duration = seconds;
        main.startDelay = 0f;
        main.startLifetime = seconds;
        main.startSpeed = 0f;
        main.startSize3D = false;
        main.startSize = size;
        main.startColor = color;
        main.startRotation3D = false;
        main.startRotation = 0f;
        main.gravityModifier = 0f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.maxParticles = 1;
        var emission = particle.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)1) });
        var shape = particle.shape;
        shape.enabled = false;
        var fade = particle.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(strength, 0f),
                new GradientAlphaKey(strength * 0.85f, 0.10f),
                new GradientAlphaKey(strength * 0.32f, 0.36f),
                new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;
        var spread = particle.sizeOverLifetime;
        spread.enabled = true;
        spread.separateAxes = false;
        spread.size = new ParticleSystem.MinMaxCurve(1f,
            new AnimationCurve(new Keyframe(0f, 0.72f), new Keyframe(0.18f, 1f), new Keyframe(1f, 1.10f)));
        var renderer = particle.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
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
        string sourceTexture = SandboxVfx + "/" + FlashTextureName;
        string sourcePanelTexture = SandboxVfx + "/" + PanelFlashTextureName;
        var verifiedMaterial = AssetDatabase.LoadAssetAtPath<Material>(sourceMaterial);
        Require(verifiedMaterial != null && AssetDatabase.LoadAssetAtPath<Texture2D>(sourceTexture) != null &&
            AssetDatabase.LoadAssetAtPath<Texture2D>(sourcePanelTexture) != null,
            "先にSandboxで背面フラッシュVFXを作成してください");
        CheckSandboxDependencies(sourceTexture);
        CheckSandboxDependencies(sourcePanelTexture);
        CheckSandboxDependencies(sourceMaterial, sourceTexture);
        foreach (string name in EffectNames)
        {
            string source = SandboxVfx + "/" + name;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(source);
            Require(asset != null && asset.GetComponent<EffectLifetime>() != null, "検証VFXが無効です: " + name);
            CheckSandboxDependencies(source, sourceMaterial, sourceTexture, sourcePanelTexture);
            if (name != EffectNames[1])
            {
                var flash = asset.GetComponent<GimmickPanelFlash>();
                Require(flash != null && flash.enabled, "背面フラッシュを先に適用してください: " + name);
                var old = asset.transform.Find("Particles");
                Require(old == null || !old.gameObject.activeSelf, "旧フラッシュが有効です: " + name);
                Require(Property(new SerializedObject(flash), "_texture").objectReferenceValue ==
                    AssetDatabase.LoadAssetAtPath<Texture2D>(sourcePanelTexture),
                    "背面フラッシュの画像参照が異なります: " + name);
            }
            var destination = AssetDatabase.LoadAssetAtPath<GameObject>(ProductionVfx + "/" + name);
            if (destination != null)
                Require(destination.GetComponent<EffectLifetime>() != null &&
                    (destination.transform.Find("Particles") != null ||
                     destination.GetComponent<GimmickPanelFlash>() != null),
                    "既存の本番VFXが#156の生成構成と異なります: " + name);
        }
        EnsureFolder(ProductionVfx);
        string destTexture = ProductionVfx + "/" + FlashTextureName;
        string destPanelTexture = ProductionVfx + "/" + PanelFlashTextureName;
        string destMaterial = ProductionVfx + "/" + MaterialName;
        CopyIfMissing(sourceTexture, destTexture);
        CopyIfMissing(sourcePanelTexture, destPanelTexture);
        CopyIfMissing(sourceMaterial, destMaterial);
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(destTexture);
        var panelTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(destPanelTexture);
        Material material = AssetDatabase.LoadAssetAtPath<Material>(destMaterial);
        Require(material != null && texture != null && panelTexture != null, "本番用フラッシュ素材が無効です");
        EditorUtility.CopySerialized(verifiedMaterial, material);
        material.SetTexture("_BaseMap", texture);
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssetIfDirty(material);
        CheckSandboxDependencies(destMaterial);

        var result = new GameObject[EffectNames.Length];
        for (int i = 0; i < EffectNames.Length; i++)
        {
            string source = SandboxVfx + "/" + EffectNames[i];
            string destination = ProductionVfx + "/" + EffectNames[i];
            // 検証済みPrefabをそのまま採用し、参照先だけ本番用マテリアルに置換する。
            var root = PrefabUtility.LoadPrefabContents(source);
            try
            {
                foreach (var renderer in root.GetComponentsInChildren<ParticleSystemRenderer>(true))
                    if (AssetDatabase.GetAssetPath(renderer.sharedMaterial) == sourceMaterial)
                        renderer.sharedMaterial = material;
                var flash = root.GetComponent<GimmickPanelFlash>();
                if (flash != null)
                {
                    var settings = new SerializedObject(flash);
                    Property(settings, "_texture").objectReferenceValue = panelTexture;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                Require(PrefabUtility.SaveAsPrefabAsset(root, destination) != null,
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
