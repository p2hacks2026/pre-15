using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>声量の判定結果。</summary>
public enum VolumeJudge
{
    /// <summary>小さすぎる。</summary>
    TooQuiet,

    /// <summary>範囲内。</summary>
    Ok,

    /// <summary>大きすぎる。</summary>
    TooLoud
}

/// <summary>
/// 声量の条件。発話の声量(%)が範囲内のときだけ満たす。
/// 声量(%)は、話者本人がロビーで設定した最小(0%)〜最大(100%)で換算した値で、マイク感度(声が出ているとみなす音量)とは別。
/// WordCondition と一緒に付ければ「言葉＋声量」、これだけ付ければ言葉を問わない声量条件になる。
/// </summary>
public class VolumeCondition : GimmickCondition
{
    [Tooltip("この声量(%)以上で満たす。0〜100")]
    [SerializeField, Range(0f, 100f)] private float _minPercent = 70f;

    [Tooltip("この声量(%)以下で満たす。100なら上限なし(大声条件)。範囲指定にするときは最小より大きくする")]
    [SerializeField, Range(0f, 100f)] private float _maxPercent = 100f;

    /// <summary>満たす声量の下限(%)。</summary>
    public float MinPercent => _minPercent;

    /// <summary>満たす声量の上限(%)。100は上限なし。</summary>
    public float MaxPercent => _maxPercent;

    /// <summary>最後に判定した声量(%)。まだなら null。</summary>
    public float? LastPercent { get; private set; }

    /// <summary>最後の判定結果。まだなら null。</summary>
    public VolumeJudge? LastJudge { get; private set; }

    /// <summary>判定のたびに、声量(%)と結果を知らせる(判定する端末だけ。通信時はホスト)。</summary>
    public event Action<float, VolumeJudge> Judged;

    /// <summary>声量(%)が範囲内か判定する。状態は変えない。</summary>
    public VolumeJudge Evaluate(float percent)
    {
        if (percent < _minPercent) return VolumeJudge.TooQuiet;
        if (percent > _maxPercent) return VolumeJudge.TooLoud;
        return VolumeJudge.Ok;
    }

    public override bool IsSatisfied(in GimmickContext context, out string reason)
    {
        float percent = context.Passion * 100f;
        VolumeJudge judge = Evaluate(percent);
        LastPercent = percent;
        LastJudge = judge;
        Judged?.Invoke(percent, judge);

        switch (judge)
        {
            case VolumeJudge.TooQuiet:
                reason = "声が小さいです(" + percent.ToString("F0") + "%、必要 " + _minPercent.ToString("F0") + "%以上)";
                return false;
            case VolumeJudge.TooLoud:
                reason = "声が大きすぎます(" + percent.ToString("F0") + "%、必要 " + _maxPercent.ToString("F0") + "%以下)";
                return false;
            default:
                reason = null;
                return true;
        }
    }

    public override bool Validate(IReadOnlyList<Color> colors, out string error)
    {
        bool isValid = !float.IsNaN(_minPercent) && !float.IsNaN(_maxPercent) &&
                       _minPercent >= 0f && _maxPercent <= 100f && _minPercent < _maxPercent;
        error = isValid ? null : "声量の範囲が不正です(0〜100で、最小が最大より小さい必要があります)";
        return isValid;
    }
}
