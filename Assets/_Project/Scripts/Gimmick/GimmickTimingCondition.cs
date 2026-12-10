using System;
using UnityEngine;

/// <summary>ギミック到達からの周期で受付時間を制限する発話条件。</summary>
[Serializable]
public sealed class GimmickTimingCondition : GimmickSpeechCondition
{
    [SerializeField, Min(0.01f)] private float _periodSeconds = 4f;
    [SerializeField, Min(0.01f)] private float _windowSeconds = 1.5f;
    [SerializeField, Min(0f)] private float _initialDelaySeconds = 2f;

    public float PeriodSeconds => _periodSeconds;
    public float WindowSeconds => _windowSeconds;
    public float InitialDelaySeconds => _initialDelaySeconds;

    public void ConfigureTiming(float periodSeconds, float windowSeconds, float initialDelaySeconds)
    {
        _periodSeconds = periodSeconds;
        _windowSeconds = windowSeconds;
        _initialDelaySeconds = initialDelaySeconds;
    }

    public bool IsAccepting(float elapsed) =>
        elapsed >= InitialDelaySeconds && Phase(elapsed) < WindowSeconds;

    public bool IsInitialWait(float elapsed) => elapsed < InitialDelaySeconds;

    /// <summary>現在の受付または待機が終了するまでの秒数。</summary>
    public float GetRemainingSeconds(float elapsed)
    {
        if (IsInitialWait(elapsed)) return InitialDelaySeconds - elapsed;
        double phase = Phase(elapsed);
        return (float)(phase < WindowSeconds ? WindowSeconds - phase : PeriodSeconds - phase);
    }

    private double Phase(float elapsed) => ((double)elapsed - InitialDelaySeconds) % PeriodSeconds;

    public override bool Validate(out string error)
    {
        if (!base.Validate(out error)) return false;
        if (!IsFinite(PeriodSeconds) || PeriodSeconds <= 0f ||
            !IsFinite(WindowSeconds) || WindowSeconds <= 0f || WindowSeconds > PeriodSeconds ||
            !IsFinite(InitialDelaySeconds) || InitialDelaySeconds < 0f)
        {
            error = "受付周期・受付時間・初回待機時間が不正です";
            return false;
        }
        error = null;
        return true;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
