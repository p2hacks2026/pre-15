using System.Collections.Generic;

/// <summary>ギミック内で共有する、ホストの発話履歴・役割。設定には書き込まない。</summary>
public sealed class GimmickEvaluationContext
{
    private const int MaxHistory = 256;
    private readonly List<(GimmickContext context, float time)> _history = new();
    private readonly Dictionary<string, RunnerMember> _roles = new();

    private readonly Dictionary<string, GimmickConditionRuntime> _roleNodes = new();

    public Gimmick Gimmick { get; }

    internal void BindRole(GimmickRoleCondition role, GimmickConditionRuntime runtime)
    {
        if (!_roleNodes.ContainsKey(role.Role)) _roleNodes.Add(role.Role, runtime);
    }

    public int GetRoleCount(string role) =>
        _roleNodes.TryGetValue((role ?? "").Trim(), out var node) ? node.SpeakerCount :
        TryGetRole(role, out _) ? 1 : 0;

    public int GetRoleMask(string role) =>
        _roleNodes.TryGetValue((role ?? "").Trim(), out var node) ? node.SpokenMask : 0;

    public bool CanAssignRole(string role, RunnerMember member, int maxMembers) =>
        member != null && _roleNodes.TryGetValue((role ?? "").Trim(), out var node) &&
        !node.IsComplete && node.SpeakerCount < maxMembers && !node.SpeakerCounts.ContainsKey(member);

    public bool IsRoleReady(string role) =>
        _roleNodes.TryGetValue((role ?? "").Trim(), out var node) ? node.IsComplete : TryGetRole(role, out _);

    public bool HasRole(string role, RunnerMember member)
    {
        if (member == null) return false;
        if (_roleNodes.TryGetValue((role ?? "").Trim(), out var node))
            return node.SpeakerCounts.ContainsKey(member);
        return TryGetRole(role, out var assigned) && assigned == member;
    }
    public IReadOnlyList<(GimmickContext context, float time)> History => _history;
    public GimmickEvaluationContext(Gimmick gimmick) { Gimmick = gimmick; }

    public void Record(in GimmickContext context, float now)
    {
        if (_history.Count >= MaxHistory) _history.RemoveAt(0);
        _history.Add((context, now));
    }

    public void SetRole(string role, RunnerMember member)
    {
        if (string.IsNullOrWhiteSpace(role)) return;
        if (member == null) _roles.Remove(role);
        else _roles[role] = member;
    }

    public bool TryGetRole(string role, out RunnerMember member)
    {
        member = null;
        if (string.IsNullOrWhiteSpace(role)) return false;
        if (_roleNodes.TryGetValue(role.Trim(), out var node))
        {
            foreach (var speaker in node.SpeakerCounts.Keys)
                if (speaker != null) { member = speaker; return true; }
            return false;
        }
        return _roles.TryGetValue(role, out member) && member != null;
    }

    public void Reset()
    {
        _history.Clear();
        _roles.Clear();
    }
}
