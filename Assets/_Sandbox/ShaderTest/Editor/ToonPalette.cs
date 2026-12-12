using UnityEngine;

namespace ShaderTest
{
    /// <summary>
    /// トゥーン検証で全素材に共通してかける色と強さ（#215）。キャラ・敵・ギミック・マップを同じ値でそろえる。
    /// </summary>
    internal sealed class ToonPalette
    {
        /// <summary>従来の検証メニュー用。ToonLit の既定値と同じで、見た目は変わらない。</summary>
        internal static ToonPalette Default { get; } = new(
            shadowColor: new Color(0.68f, 0.74f, 0.86f),
            rimColor: new Color(0.40f, 0.88f, 0.84f),
            outlineColor: new Color(0.086f, 0.125f, 0.208f),
            chaserRimStrength: 0.16f,
            deviceHighlight: 0.10f,
            runnerRimStrength: 0.12f,
            runnerOutlineWidth: 0.8f,
            runnerOutlineStrength: 0.75f,
            runnerShadowStrength: 0.65f,
            includeGimmickBodies: false);

        /// <summary>
        /// B案「冷却区画」。寒色の影・シアンのリム・濃紺の輪郭で統一し、ギミック本体も含める。
        /// キャラは担当色が実行時に上書きされるため、リム・輪郭・影の弱さで背景から浮かせる。
        /// </summary>
        internal static ToonPalette PresetB { get; } = new(
            shadowColor: new Color(0.55f, 0.64f, 0.80f),
            rimColor: new Color(0.40f, 0.88f, 0.84f),
            outlineColor: new Color(0.05f, 0.08f, 0.15f),
            chaserRimStrength: 0.25f,
            deviceHighlight: 0.18f,
            runnerRimStrength: 0.45f,
            runnerOutlineWidth: 1.5f,
            runnerOutlineStrength: 0.9f,
            runnerShadowStrength: 0.30f,
            includeGimmickBodies: true);

        internal Color ShadowColor { get; }
        internal Color RimColor { get; }
        internal Color OutlineColor { get; }
        internal float ChaserRimStrength { get; }
        internal float DeviceHighlight { get; }
        internal float RunnerRimStrength { get; }
        internal float RunnerOutlineWidth { get; }
        internal float RunnerOutlineStrength { get; }
        internal float RunnerShadowStrength { get; }
        internal bool IncludeGimmickBodies { get; }

        private ToonPalette(Color shadowColor, Color rimColor, Color outlineColor,
            float chaserRimStrength, float deviceHighlight,
            float runnerRimStrength, float runnerOutlineWidth, float runnerOutlineStrength, float runnerShadowStrength,
            bool includeGimmickBodies)
        {
            ShadowColor = shadowColor;
            RimColor = rimColor;
            OutlineColor = outlineColor;
            ChaserRimStrength = chaserRimStrength;
            DeviceHighlight = deviceHighlight;
            RunnerRimStrength = runnerRimStrength;
            RunnerOutlineWidth = runnerOutlineWidth;
            RunnerOutlineStrength = runnerOutlineStrength;
            RunnerShadowStrength = runnerShadowStrength;
            IncludeGimmickBodies = includeGimmickBodies;
        }
    }
}
