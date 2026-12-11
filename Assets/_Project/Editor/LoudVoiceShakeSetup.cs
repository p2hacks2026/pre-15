using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>Issue #200の一時設定ツール。設定が済んだらUnity上で削除する。</summary>
public static class LoudVoiceShakeSetup
{
    private const string ShaderPath = "Assets/_Project/Art/Shaders/LoudVoiceGhost.shader";
    private const string MaterialPath = "Assets/_Project/Art/Materials/LoudVoiceGhost.mat";
    private const string FeatureName = "LoudVoiceGhost";

    private static readonly string[] RendererPaths =
    {
        "Assets/Settings/PC_Renderer.asset",
        "Assets/Settings/Mobile_Renderer.asset",
    };

    [MenuItem("Tools/Loud Voice Shake/Apply")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[大声演出] Playモードを終了してから実行してください。");
            return;
        }

        try
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (shader == null || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("輪郭ぼかしのシェーダーがないか、コンパイルエラーがあります。");

            // 先に両方の設定を確認し、既存の機能や他の素材を上書きしない。
            var renderers = RendererPaths.Select(LoadRenderer).ToArray();
            var existingFeatures = renderers.Select(renderer => FindFeature(renderer, shader)).ToArray();

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null && AssetDatabase.LoadMainAssetAtPath(MaterialPath) != null)
                throw new InvalidOperationException("同名の別のアセットが存在します: " + MaterialPath);
            if (material != null && material.shader != shader)
                throw new InvalidOperationException("同名の別のマテリアルが存在します: " + MaterialPath);

            if (material == null)
            {
                material = new Material(shader) { name = FeatureName };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            for (int i = 0; i < renderers.Length; i++)
                ConfigureRenderer(renderers[i], existingFeatures[i], material);

            AssetDatabase.SaveAssetIfDirty(material);
            Debug.Log("[大声演出] Apply完了: PC_Renderer / Mobile_Renderer / LoudVoiceGhost.mat");
            EditorUtility.DisplayDialog("大声演出", "PC・Mobileレンダラーの設定が完了しました。\nUnityで動作確認してください。", "OK");
        }
        catch (Exception exception)
        {
            Debug.LogError("[大声演出] 設定失敗: " + exception);
            EditorUtility.DisplayDialog("大声演出", "設定に失敗しました。Consoleを確認してください。", "OK");
        }
    }

    private static ScriptableRendererData LoadRenderer(string path)
    {
        var renderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(path);
        if (renderer == null) throw new InvalidOperationException("レンダラーが見つかりません: " + path);
        if (renderer.rendererFeatures.Any(feature => feature == null))
            throw new InvalidOperationException("参照切れのRenderer Featureがあります: " + path);

        var serialized = new SerializedObject(renderer);
        var features = serialized.FindProperty("m_RendererFeatures");
        var map = serialized.FindProperty("m_RendererFeatureMap");
        if (features == null || map == null || !features.isArray || !map.isArray)
            throw new InvalidOperationException("Renderer Featureの保存形式が確認できません: " + path);

        foreach (var feature in renderer.rendererFeatures)
        {
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId) || localId == 0)
                throw new InvalidOperationException("既存Renderer FeatureのIDが取得できません: " + feature.name);
        }
        return renderer;
    }

    private static FullScreenPassRendererFeature FindFeature(ScriptableRendererData renderer, Shader shader)
    {
        string path = AssetDatabase.GetAssetPath(renderer);
        // 途中で停止した場合も、同じレンダラー内の未登録サブアセットを再利用する。
        var candidates = AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<ScriptableRendererFeature>()
            .Concat(renderer.rendererFeatures)
            .Distinct()
            .Where(feature => feature.name == FeatureName ||
                (feature is FullScreenPassRendererFeature fullScreen &&
                 fullScreen.passMaterial != null && fullScreen.passMaterial.shader == shader))
            .ToArray();

        if (candidates.Length == 0) return null;
        if (candidates.Length != 1 || !(candidates[0] is FullScreenPassRendererFeature existing) ||
            AssetDatabase.GetAssetPath(existing) != path ||
            (existing.passMaterial != null && existing.passMaterial.shader != shader))
            throw new InvalidOperationException("同名または重複したRenderer Featureがあります: " + path);

        return existing;
    }

    private static void ConfigureRenderer(ScriptableRendererData renderer,
        FullScreenPassRendererFeature feature, Material material)
    {
        bool isNew = feature == null;
        if (isNew)
        {
            feature = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
            feature.name = FeatureName;
            feature.hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(feature, renderer);
        }

        feature.name = FeatureName;
        feature.passMaterial = material;
        feature.passIndex = 0;
        feature.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingTransparents;
        // Fetch Color Bufferで現在のカメラ色を読む。Opaque Textureの追加生成は不要。
        feature.requirements = ScriptableRenderPassInput.None;
        feature.fetchColorBuffer = true;
        feature.bindDepthStencilAttachment = false;
        feature.SetActive(true);
        EditorUtility.SetDirty(feature);
        if (isNew) AssetDatabase.SaveAssetIfDirty(renderer);

        // URPは参照リストとサブアセットのlocal IDを対応させて保存する。
        // 既存の機能の順番を保持し、同じ演出を二重に登録しない。
        var ordered = renderer.rendererFeatures.ToList();
        if (!ordered.Contains(feature)) ordered.Add(feature);
        if (ordered.Count(item => item == feature) != 1)
            throw new InvalidOperationException("Renderer Featureが重複しています: " + renderer.name);

        var localIds = new long[ordered.Count];
        for (int i = 0; i < ordered.Count; i++)
        {
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(ordered[i], out string _, out localIds[i]) ||
                localIds[i] == 0)
                throw new InvalidOperationException("Renderer FeatureのIDが取得できません: " + ordered[i].name);
        }

        var serialized = new SerializedObject(renderer);
        var features = serialized.FindProperty("m_RendererFeatures");
        var map = serialized.FindProperty("m_RendererFeatureMap");
        features.arraySize = ordered.Count;
        map.arraySize = ordered.Count;
        for (int i = 0; i < ordered.Count; i++)
        {
            features.GetArrayElementAtIndex(i).objectReferenceValue = ordered[i];
            map.GetArrayElementAtIndex(i).longValue = localIds[i];
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        renderer.SetDirty();
        EditorUtility.SetDirty(renderer);
        AssetDatabase.SaveAssetIfDirty(renderer);

        Debug.Log("[大声演出] 設定済み: " + AssetDatabase.GetAssetPath(renderer), renderer);
    }
}
