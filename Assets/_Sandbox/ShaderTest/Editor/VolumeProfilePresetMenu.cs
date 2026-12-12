using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ShaderTest
{
    /// <summary>
    /// 推奨値を設定したポストプロセス用VolumeProfileを検証フォルダに作成する一時ツール（#215）。
    /// </summary>
    internal static class VolumeProfilePresetMenu
    {
        private const string MenuPath = "Assets/ShaderTest/推奨ポストプロセスのVolumeProfileを作成";
        private const string ProfilePath = "Assets/_Sandbox/ShaderTest/VP_ShaderTest.asset";

        [MenuItem(MenuPath)]
        private static void CreateRecommendedProfile()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("VolumeProfileは再生を停止してから作成してください。");
                return;
            }

            bool exists = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath) != null;
            if (exists && !EditorUtility.DisplayDialog(
                    "VolumeProfileの上書き",
                    $"{ProfilePath} はすでにあります。推奨値で上書きしますか？",
                    "上書き", "キャンセル"))
            {
                return;
            }

            VolumeProfile profile = LoadOrCreateProfile(ProfilePath);
            ApplyRecommendedValues(profile);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            Selection.activeObject = profile;
            EditorGUIUtility.PingObject(profile);
            Debug.Log($"推奨ポストプロセスのVolumeProfileを作成しました。{ProfilePath}");
        }

        // 指定パスのProfileを読み込み、なければ新規作成して保存する。
        private static VolumeProfile LoadOrCreateProfile(string path)
        {
            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile != null) return profile;

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            return profile;
        }

        // SF研究施設向けに寒色・やや低彩度へ寄せ、発光部だけにブルームが乗る値を設定する。
        private static void ApplyRecommendedValues(VolumeProfile profile)
        {
            Tonemapping tonemapping = GetOrAddComponent<Tonemapping>(profile);
            tonemapping.mode.Override(TonemappingMode.Neutral);

            ColorAdjustments colorAdjustments = GetOrAddComponent<ColorAdjustments>(profile);
            colorAdjustments.postExposure.Override(0.1f);
            colorAdjustments.contrast.Override(12f);
            colorAdjustments.saturation.Override(-12f);
            colorAdjustments.colorFilter.Override(new Color(0.92f, 0.98f, 1f));

            WhiteBalance whiteBalance = GetOrAddComponent<WhiteBalance>(profile);
            whiteBalance.temperature.Override(-12f);

            ShadowsMidtonesHighlights smh = GetOrAddComponent<ShadowsMidtonesHighlights>(profile);
            smh.shadows.Override(new Vector4(0.94f, 1f, 1.06f, 0f));
            smh.highlights.Override(new Vector4(1f, 1f, 1f, 0f));

            Bloom bloom = GetOrAddComponent<Bloom>(profile);
            bloom.threshold.Override(1.1f);
            bloom.intensity.Override(0.35f);
            bloom.scatter.Override(0.6f);
            bloom.tint.Override(new Color(0.85f, 0.97f, 1f));

            Vignette vignette = GetOrAddComponent<Vignette>(profile);
            vignette.color.Override(new Color(0.02f, 0.04f, 0.08f));
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.4f);
        }

        // コンポーネントを取得し、なければ追加してProfileのサブアセットとして保存する。
        private static T GetOrAddComponent<T>(VolumeProfile profile) where T : VolumeComponent
        {
            if (profile.TryGet(out T component)) return component;

            component = profile.Add<T>();
            component.name = typeof(T).Name;
            component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(component, profile);
            return component;
        }
    }
}
