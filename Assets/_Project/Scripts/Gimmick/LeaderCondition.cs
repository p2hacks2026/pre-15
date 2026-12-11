using UnityEngine;

/// <summary>先頭制限の条件。言った人が今の先頭のときだけ満たす。</summary>
public class LeaderCondition : GimmickCondition
{
    public override bool IsSatisfied(in GimmickContext context, out string reason)
    {
        RunnerMember leader = context.LeaderSwitch != null ? context.LeaderSwitch.Leader : null;
        if (context.Speaker == null || context.Speaker != leader)
        {
            reason = "言ったのが先頭の人ではありません";
            return false;
        }

        reason = null;
        return true;
    }
}
