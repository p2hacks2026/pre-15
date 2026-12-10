using System;
using UnityEngine;

/// <summary>有効な発話で進捗を増やし、発話が途切れると進捗を減らす。</summary>
[Serializable]
public sealed class GimmickDecayCondition : GimmickSpeechCondition
{
    [SerializeField, Range(1, GimmickNodeProgress.MaxCount)] private int _targetProgress = 100;
    [SerializeField, Range(1, GimmickNodeProgress.MaxCount)] private int _increaseAmount = 20;
    [SerializeField, Min(0f)] private float _decayPerSecond = 10f;
    [SerializeField, Min(0f)] private float _delaySeconds = 2f;
    [SerializeField] private bool _requiresMaintenance;

    public override int RequiredCount => _targetProgress;
    public int IncreaseAmount => _increaseAmount;
    public float DecayPerSecond => _decayPerSecond;
    public float DelaySeconds => _delaySeconds;
    public override bool RequiresMaintenance => _requiresMaintenance;

    public void ConfigureTargetProgress(int targetProgress) => _targetProgress = targetProgress;

    public void ConfigureDecay(int increaseAmount, float decayPerSecond, float delaySeconds, bool requiresMaintenance)
    {
        _increaseAmount = increaseAmount;
        _decayPerSecond = decayPerSecond;
        _delaySeconds = delaySeconds;
        _requiresMaintenance = requiresMaintenance;
    }

    /// <summary>同期済みの整数進捗から達成率を求める。</summary>
    public float GetProgressRatio(int current) =>
        RequiredCount > 0 ? Mathf.Clamp01((float)current / RequiredCount) : 0f;

    public override void OnAccepted(in GimmickContext context, GimmickConditionRuntime runtime,
        GimmickEvaluationContext shared, float now)
    {
        // 評価器の Record で既に1加算されている。
        runtime.SetCurrent(Mathf.Min(RequiredCount, runtime.Current + IncreaseAmount - 1));
        runtime.RestartDecayClock(now, runtime.Current >= RequiredCount);
    }

    public override void UpdateState(GimmickConditionRuntime runtime, GimmickEvaluationContext shared, float now)
    {
        runtime.ApplyDecay(now, DelaySeconds, DecayPerSecond);
    }

    public override bool IsGoalComplete(GimmickConditionRuntime runtime) => base.IsGoalComplete(runtime);

    public override bool Validate(out string error)
    {
        if (!base.Validate(out error)) return false;
        if (RequiredCount < 1 || RequiredCount > GimmickNodeProgress.MaxCount ||
            IncreaseAmount < 1 || IncreaseAmount > GimmickNodeProgress.MaxCount ||
            float.IsNaN(DecayPerSecond) || float.IsInfinity(DecayPerSecond) || DecayPerSecond <= 0f ||
            float.IsNaN(DelaySeconds) || float.IsInfinity(DelaySeconds) || DelaySeconds < 0f)
        {
            error = "進捗の必要値・増加量・減少速度・猶予時間が不正です";
            return false;
        }
        error = null;
        return true;
    }
}
