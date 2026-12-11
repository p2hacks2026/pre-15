using System;
using UnityEngine;

/// <summary>子条件を独立して進め、全条件が成立した状態を指定時間維持する。</summary>
[Serializable]
public sealed class GimmickParallelCondition : GimmickConditionGroup
{
    [SerializeField, Min(0f)] private float _holdSeconds = 3f;

    public float HoldSeconds => _holdSeconds;

    public void ConfigureHold(float seconds) => _holdSeconds = seconds;

    public override bool IsGoalComplete(GimmickConditionRuntime runtime) =>
        IsCycleComplete(runtime.Children) && runtime.ParallelHoldElapsed >= HoldSeconds;

    public override bool Validate(out string error)
    {
        if (!base.Validate(out error)) return false;
        if (RequiredCount != 1 || HasPeopleCondition)
        {
            error = "並行条件グループの必要回数は1、必要人数は1人にしてください。子条件ごとに設定できます";
            return false;
        }
        if (float.IsNaN(HoldSeconds) || float.IsInfinity(HoldSeconds) || HoldSeconds < 0f)
        {
            error = "同時成立の維持時間が不正です";
            return false;
        }
        error = null;
        return true;
    }
}
