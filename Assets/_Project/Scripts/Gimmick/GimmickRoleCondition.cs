using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>条件に合う異なる話者を、指定人数まで役割に募集する。</summary>
[Serializable]
public sealed class GimmickRoleCondition : GimmickSpeechCondition
{
    [SerializeField] private string _role = "";
    [SerializeField, Range(1, MaxPeople)] private int _maxMembers = 1;

    public string Role => (_role ?? "").Trim();
    public int MaxMembers => _maxMembers;

    public void ConfigureRole(string role, int maxMembers)
    {
        _role = role ?? "";
        _maxMembers = maxMembers;
    }

    public override bool Matches(in GimmickContext context, GimmickEvaluationContext shared, out string reason)
    {
        if (!base.Matches(context, shared, out reason)) return false;
        if (!shared.CanAssignRole(Role, context.Speaker, MaxMembers))
        {
            reason = "登録済み、または役割の募集が終了しています";
            return false;
        }
        return true;
    }

    // 受理された話者は、このノードの進捗にそのまま登録される。
    public override bool IsGoalComplete(GimmickConditionRuntime runtime) =>
        runtime.SpeakerCount >= MaxMembers;

    public override bool Validate(out string error)
    {
        if (!base.Validate(out error)) return false;
        if (Role.Length == 0 || MaxMembers < 1 || MaxMembers > MaxPeople ||
            RequiredCount != 1 || HasPeopleCondition)
        {
            error = "役割名・募集人数、または募集条件の回数設定が不正です";
            return false;
        }
        return true;
    }

    /// <summary>順序上確定した役割と、募集・発話に必要な人数の上限を確認する。</summary>
    public static bool ValidateRoles(GimmickConditionNode root, int participants, out string error)
    {
        var known = new Dictionary<string, int>(StringComparer.Ordinal);
        var declared = new HashSet<string>(StringComparer.Ordinal);
        return Check(root, participants, known, declared, out error);
    }

    private static bool Check(GimmickConditionNode node, int participants,
        Dictionary<string, int> known, HashSet<string> declared, out string error)
    {
        error = null;
        if (node is GimmickSpeechCondition speech)
        {
            int available = participants;
            if (speech.Speaker == SpeakerMode.Color || speech.Speaker == SpeakerMode.CallWord)
                available = Mathf.Min(available, 1);
            if (speech.Speaker == SpeakerMode.Role || speech.Speaker == SpeakerMode.ExceptRole)
            {
                if (!known.TryGetValue(speech.SpeakerKey.Trim(), out int assigned))
                {
                    error = "先に確定する役割がありません: " + speech.SpeakerKey;
                    return false;
                }
                available = speech.Speaker == SpeakerMode.Role ? assigned : participants - assigned;
                if (available < speech.RequiredPeople(participants))
                {
                    error = "役割「" + speech.SpeakerKey + "」の発話可能人数が不足しています";
                    return false;
                }
            }
            if (node is GimmickRoleCondition role)
            {
                if (!declared.Add(role.Role))
                {
                    error = "役割の募集条件が重複しています: " + role.Role;
                    return false;
                }
                if (role.MaxMembers > available)
                {
                    error = "役割「" + role.Role + "」の募集人数を満たせません";
                    return false;
                }
                known.Add(role.Role, role.MaxMembers);
            }
            return true;
        }

        // 順序条件では前段の役割を利用できる。AND/ORでは兄弟の成立順を仮定しない。
        if (node is GimmickSequenceCondition)
        {
            foreach (var child in node.Children)
                if (!Check(child, participants, known, declared, out error)) return false;
        }
        else
        {
            var after = new Dictionary<string, int>(known, StringComparer.Ordinal);
            foreach (var child in node.Children)
            {
                var childKnown = new Dictionary<string, int>(known, StringComparer.Ordinal);
                if (!Check(child, participants, childKnown, declared, out error)) return false;
                // ANDの終了後は全ての役割が確定する。ORの分岐内の役割は保証されない。
                if (!(node is GimmickOrCondition))
                    foreach (var pair in childKnown) after[pair.Key] = pair.Value;
            }
            foreach (var pair in after) known[pair.Key] = pair.Value;
        }
        return true;
    }
}
