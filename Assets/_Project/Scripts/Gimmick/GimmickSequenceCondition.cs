using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>子条件を先頭から順に成立させる。進捗は実行時のノードが持つ。</summary>
[Serializable]
public sealed class GimmickSequenceCondition : GimmickConditionGroup
{
    [Tooltip("受理した発話から次の発話までの最大間隔（秒）。0は制限なし")]
    [SerializeField, Min(0f)] private float _maxInputIntervalSeconds = 3f;

    public override float MaxInputIntervalSeconds => _maxInputIntervalSeconds;

    public override bool CanAdvanceChild(int index, IReadOnlyList<GimmickConditionRuntime> children)
    {
        if (index < 0 || index >= children.Count || children[index].IsComplete) return false;
        for (int i = 0; i < index; i++)
            if (!children[i].IsComplete) return false;
        return true;
    }

    public override bool Validate(out string error)
    {
        if (!base.Validate(out error)) return false;
        if (Children.Count < 2)
        {
            error = "順序条件には子条件が2個以上必要です";
            return false;
        }
        if (float.IsNaN(_maxInputIntervalSeconds) || float.IsInfinity(_maxInputIntervalSeconds) ||
            _maxInputIntervalSeconds < 0f)
        {
            error = "最大発話間隔が不正です";
            return false;
        }
        error = null;
        return true;
    }
}
