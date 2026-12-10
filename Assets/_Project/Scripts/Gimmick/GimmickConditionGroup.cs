using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>子の条件を組み合わせる設定。子にはさらにグループを設定できる。</summary>
[Serializable]
public class GimmickConditionGroup : GimmickConditionNode
{
    [SerializeReference] private List<GimmickConditionNode> _children = new List<GimmickConditionNode>();
    public override IReadOnlyList<GimmickConditionNode> Children => _children;

    public void SetChildren(IEnumerable<GimmickConditionNode> children)
    {
        _children = new List<GimmickConditionNode>(children);
    }

    public override bool Matches(in GimmickContext context, GimmickEvaluationContext shared, out string reason)
    {
        reason = "グループは子の条件を評価します";
        return false;
    }

    public override bool Validate(out string error)
    {
        if (!base.Validate(out error)) return false;
        if (_children == null || _children.Count == 0)
        { error = "空の条件グループです"; return false; }
        return true;
    }
}
