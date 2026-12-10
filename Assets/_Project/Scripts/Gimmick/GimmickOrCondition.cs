using System;
using System.Collections.Generic;

/// <summary>いずれかの子条件が成立すれば、グループ1回分が成立する。</summary>
[Serializable]
public sealed class GimmickOrCondition : GimmickConditionGroup
{
    public override bool IsCycleComplete(IReadOnlyList<GimmickConditionRuntime> children)
    {
        foreach (var child in children)
            if (child.IsComplete) return true;
        return false;
    }

    public override bool Validate(out string error)
    {
        if (!base.Validate(out error)) return false;
        if (Children.Count < 2)
        {
            error = "OR条件には子条件が2個以上必要です";
            return false;
        }
        return true;
    }
}
