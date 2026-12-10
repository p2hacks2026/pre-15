using System.Collections.Generic;

/// <summary>ギミック内で共有する、ホストの発話履歴・役割。設定には書き込まない。</summary>
public sealed class GimmickEvaluationContext
{
    private const int MaxHistory = 256;
    private readonly List<(GimmickContext context, float time)> _history = new();
    private readonly Dictionary<string, RunnerMember> _roles = new();

    public Gimmick Gimmick { get; }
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
        return !string.IsNullOrWhiteSpace(role) && _roles.TryGetValue(role, out member) && member != null;
    }

    public void Reset()
    {
        _history.Clear();
        _roles.Clear();
    }
}
