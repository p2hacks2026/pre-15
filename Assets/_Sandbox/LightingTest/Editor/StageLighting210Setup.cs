using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

internal static class StageLighting210Setup
{
    private const string Sandbox = "Assets/_Sandbox/LightingTest/";
    private const string Panel = "Assets/_Project/Prefabs/Stage/Panel_Mvp_0.prefab";
    private const string Chaser = "Assets/_Project/Prefabs/Enemy/Chaser.prefab";
    private const string Production = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string Solo = "Assets/_Sandbox/SoloPlayTest/SoloPlayTest.unity";
    private const string SettingsSource = Sandbox + "LightingTest_LightingSettings.lighting";
    private const string SettingsTarget = "Assets/_Project/Scenes/EscapeStage_LightingSettings.lighting";
    private const string PanelLightName = "StageLighting_210";
    private const string RimLightName = "ChaserRimLight_210";

    [MenuItem("Tools/Stage Lighting (#210)/Apply to Production and Solo")]
    private static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("[#210] Play Modeを終了してください。");
            return;
        }
        if (PrefabStageUtility.GetCurrentPrefabStage() != null)
        {
            Debug.LogError("[#210] Prefab Modeを終了してください。");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;
        if (!EditorUtility.DisplayDialog("#210 Stage Lighting",
            "本番・ソロのシーンと共有Prefabへ検証済みの照明を適用します。作業前にGitの変更がないことを確認してください。既存の#210照明は再作成されます。",
            "Apply", "Cancel"))
            return;

        var originalSetup = EditorSceneManager.GetSceneManagerSetup();
        GameObject panel = null;
        GameObject chaser = null;
        bool success = false;
        try
        {
            // Use the variant actually referenced by LightingTest, not the base variant.
            var panelSource = RequireAsset<GameObject>(Sandbox + "Panel_LightingTest_Spill.prefab");
            var chaserSource = RequireAsset<GameObject>(Sandbox + "Chaser_LightingTest_Rim.prefab");
            var groupSource = RequireChild(panelSource.transform, "StageLighting");
            var rimSource = RequireChild(chaserSource.transform, "ChaserRimLight");
            ValidateLightGroup(groupSource, 6);
            ValidateLightGroup(rimSource, 1);
            RequireAsset<LightingSettings>(SettingsSource);
            RequireAsset<GameObject>(Panel);
            RequireAsset<GameObject>(Chaser);
            RequireAsset<SceneAsset>(Production);
            RequireAsset<SceneAsset>(Solo);

            panel = PrefabUtility.LoadPrefabContents(Panel);
            chaser = PrefabUtility.LoadPrefabContents(Chaser);
            var model = RequireChild(chaser.transform, "Enemy_01");
            var renderers = model.GetComponentsInChildren<Renderer>(true)
                .Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToArray();
            if (renderers.Length == 0)
                throw new InvalidOperationException("化け物のモデルRendererが見つかりません。");

            // Validate both current scenes before writing any assets.
            CheckScene(Production);
            CheckScene(Solo);

            ReplaceLightGroup(groupSource, panel.transform, PanelLightName);
            ReplaceLightGroup(rimSource, chaser.transform, RimLightName);
            foreach (var renderer in renderers)
            {
                // Keep existing layers and add the rim light's exclusive bit.
                renderer.renderingLayerMask |= 2u;
            }

            // Do not reference a Sandbox asset from production.
            var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(SettingsTarget);
            if (settings == null)
            {
                if (!AssetDatabase.CopyAsset(SettingsSource, SettingsTarget))
                    throw new InvalidOperationException("LightingSettingsのコピーに失敗しました。");
                settings = RequireAsset<LightingSettings>(SettingsTarget);
            }
            else
            {
                EditorUtility.CopySerialized(RequireAsset<LightingSettings>(SettingsSource), settings);
                settings.name = "EscapeStage_LightingSettings";
                EditorUtility.SetDirty(settings);
            }

            PrefabUtility.SaveAsPrefabAsset(panel, Panel, out bool panelSaved);
            if (!panelSaved) throw new InvalidOperationException("パネルの保存に失敗しました。");
            PrefabUtility.SaveAsPrefabAsset(chaser, Chaser, out bool chaserSaved);
            if (!chaserSaved) throw new InvalidOperationException("化け物の保存に失敗しました。");
            PrefabUtility.UnloadPrefabContents(panel);
            panel = null;
            PrefabUtility.UnloadPrefabContents(chaser);
            chaser = null;

            ApplyScene(Production, settings);
            ApplyScene(Solo, settings);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(Production, OpenSceneMode.Single);
            success = true;
            Debug.Log("[#210] 適用完了: 天井2灯・培養槽4灯・化け物リムライト1灯 / 本番・ソロ。ソロプレイで明暗・継ぎ目・負荷を確認してください。");
        }
        catch (Exception e)
        {
            Debug.LogError("[#210] 適用を中止しました。途中保存されたファイルがある場合はGit差分を確認してください。");
            Debug.LogException(e);
        }
        finally
        {
            if (panel != null) PrefabUtility.UnloadPrefabContents(panel);
            if (chaser != null) PrefabUtility.UnloadPrefabContents(chaser);
            if (!success && originalSetup.Length > 0)
                EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
        }
    }

    private static T RequireAsset<T>(string path) where T : UnityEngine.Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset == null) throw new InvalidOperationException("アセットが見つかりません: " + path);
        return asset;
    }

    private static Transform RequireChild(Transform parent, string name)
    {
        var matches = parent.Cast<Transform>().Where(t => t.name == name).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException(parent.name + "/" + name + " が一意に見つかりません。");
        return matches[0];
    }

    private static void ValidateLightGroup(Transform source, int expected)
    {
        var lights = source.GetComponentsInChildren<Light>(true);
        if (lights.Length != expected || lights.Any(l => l.type != LightType.Spot ||
            l.GetComponent<UniversalAdditionalLightData>() == null))
            throw new InvalidOperationException("照明の構成が想定と異なります: " + source.name);
        foreach (var component in source.GetComponentsInChildren<Component>(true))
            if (!(component is Transform) && !(component is Light) &&
                !(component is UniversalAdditionalLightData))
                throw new InvalidOperationException("照明以外のComponentが含まれています: " + source.name);
    }

    private static void ReplaceLightGroup(Transform source, Transform destination, string name)
    {
        var existing = destination.Cast<Transform>().Where(t => t.name == name).ToArray();
        if (existing.Length > 1)
            throw new InvalidOperationException("重複する照明があります: " + name);
        if (existing.Length == 1)
        {
            ValidateLightGroup(existing[0], source.GetComponentsInChildren<Light>(true).Length);
            UnityEngine.Object.DestroyImmediate(existing[0].gameObject);
        }
        CopyLightTree(source, destination, name);
    }

    // Copy only transforms, Light and URP data, not prefab links or other components.
    private static void CopyLightTree(Transform source, Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = source.localPosition;
        go.transform.localRotation = source.localRotation;
        go.transform.localScale = source.localScale;
        go.layer = source.gameObject.layer;
        go.SetActive(source.gameObject.activeSelf);
        var sourceLight = source.GetComponent<Light>();
        if (sourceLight != null)
        {
            var light = go.AddComponent<Light>();
            EditorUtility.CopySerialized(sourceLight, light);
            var sourceData = source.GetComponent<UniversalAdditionalLightData>();
            var data = go.GetComponent<UniversalAdditionalLightData>();
            if (data == null) data = go.AddComponent<UniversalAdditionalLightData>();
            EditorUtility.CopySerialized(sourceData, data);
        }
        foreach (Transform child in source)
            CopyLightTree(child, go.transform, child.name);
    }

    private static Light FindLegacyDirectional(Scene scene)
    {
        var matches = scene.GetRootGameObjects().Where(g => g.name == "Directional Light").ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException(scene.path + ": 旧Directional Lightが一意に見つかりません。");
        var light = matches[0].GetComponent<Light>();
        if (light == null || light.type != LightType.Directional)
            throw new InvalidOperationException(scene.path + ": Directional Lightの構成が異なります。");
        return light;
    }

    private static void CheckScene(string path)
    {
        var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        FindLegacyDirectional(scene);
        var generators = scene.GetRootGameObjects()
            .SelectMany(g => g.GetComponentsInChildren<StageGenerator>(true)).ToArray();
        if (generators.Length != 1)
            throw new InvalidOperationException(path + ": StageGeneratorが一意に見つかりません。");
        var sequence = new SerializedObject(generators[0]).FindProperty("_sequence");
        if (sequence == null || !sequence.isArray || sequence.arraySize == 0)
            throw new InvalidOperationException(path + ": パネル生成設定が見つかりません。");
        for (int i = 0; i < sequence.arraySize; ++i)
        {
            var prefab = sequence.GetArrayElementAtIndex(i).objectReferenceValue;
            if (AssetDatabase.GetAssetPath(prefab) != Panel)
                throw new InvalidOperationException(path + ": 未対応の生成パネルがあります。");
        }
    }

    private static void ApplyScene(string path, LightingSettings settings)
    {
        var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        SceneManager.SetActiveScene(scene);
        // LightingTest uses Trilight (serialized ambient mode 1).
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.34509805f, 0.40784314f, 0.47058824f, 1f);
        RenderSettings.ambientEquatorColor = new Color(0.114f, 0.125f, 0.133f, 1f);
        RenderSettings.ambientGroundColor = new Color(0.047f, 0.043f, 0.035f, 1f);
        RenderSettings.ambientIntensity = 1f;
        // LightingTest has no scene-level directional light.
        FindLegacyDirectional(scene).enabled = false;
        Lightmapping.lightingSettings = settings;
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("シーンの保存に失敗しました: " + path);
    }
}
