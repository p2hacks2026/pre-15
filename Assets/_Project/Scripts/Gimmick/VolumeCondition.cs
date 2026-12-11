using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>ギミックが求める声量。</summary>
public enum VolumeRequirement
{
    /// <summary>普通でも大声でもよい。</summary>
    Any,

    /// <summary>普通の声のみ(境目の声量%未満)。</summary>
    Normal,

    /// <summary>大声のみ(境目の声量%以上)。</summary>
    Loud
}

/// <summary>声量の判定結果。</summary>
public enum VolumeJudge
{
    /// <summary>大声が必要だが、声が足りない。</summary>
    TooQuiet,

    /// <summary>条件を満たす。</summary>
    Ok,

    /// <summary>普通の声が必要だが、声が大きすぎる。</summary>
    TooLoud
}

/// <summary>
/// 声量の条件。「両方可」「普通のみ」「大声のみ」から選ぶ。
/// 普通と大声の境目(声量%、既定75)は全体の設定(VoiceSettings)で決まり、ここでは持たない。
/// 声量(%)は、話者本人がロビーで設定した最小(0%)〜最大(100%)で換算した値で、マイク感度とは別。
/// WordCondition と一緒に付ければ「言葉＋声量」、これだけ付ければ言葉を問わない声量条件になる。
/// </summary>
public class VolumeCondition : GimmickCondition
{
    [Tooltip("求める声量。両方可 / 普通のみ / 大声のみ。境目は VoiceSettings の「Loud Threshold Percent」")]
    [SerializeField] private VolumeRequirement _requirement = VolumeRequirement.Loud;

    /// <summary>求める声量。</summary>
    public VolumeRequirement Requirement => _requirement;

    /// <summary>最後に判定した声量(%)。まだなら null。</summary>
    public float? LastPercent { get; private set; }

    /// <summary>最後の判定に使った、普通と大声の境目(%)。まだなら null。</summary>
    public float? LastThresholdPercent { get; private set; }

    /// <summary>最後の判定結果。まだなら null。</summary>
    public VolumeJudge? LastJudge { get; private set; }

    /// <summary>判定のたびに、声量(%)と結果を知らせる(判定する端末だけ。通信時はホスト)。</summary>
    public event Action<float, VolumeJudge> Judged;

    /// <summary>声量(%)が条件に合うか判定する。状態は変えない。</summary>
    public VolumeJudge Evaluate(float percent, float loudThresholdPercent)
    {
        bool isLoud = percent >= loudThresholdPercent;
        switch (_requirement)
        {
            case VolumeRequirement.Loud: return isLoud ? VolumeJudge.Ok : VolumeJudge.TooQuiet;
            case VolumeRequirement.Normal: return isLoud ? VolumeJudge.TooLoud : VolumeJudge.Ok;
            default: return VolumeJudge.Ok;
        }
    }

    public override bool IsSatisfied(in GimmickContext context, out string reason)
    {
        float percent = context.Passion * 100f;
        float threshold = context.LoudThresholdPercent;
        VolumeJudge judge = Evaluate(percent, threshold);
        LastPercent = percent;
        LastThresholdPercent = threshold;
        LastJudge = judge;
        Judged?.Invoke(percent, judge);

        switch (judge)
        {
            case VolumeJudge.TooQuiet:
                reason = "大声が必要です(" + percent.ToString("F0") + "%、境目 " + threshold.ToString("F0") + "%以上)";
                return false;
            case VolumeJudge.TooLoud:
                reason = "声が大きすぎます。普通の声が必要です(" + percent.ToString("F0") + "%、境目 " + threshold.ToString("F0") + "%未満)";
                return false;
            default:
                reason = null;
                return true;
        }
    }
}
