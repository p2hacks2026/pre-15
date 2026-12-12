using System;
using System.Collections.Generic;

/// <summary>条件ツリーを評価する。1発話は1つの末端にだけ割り当てる。</summary>
public sealed class GimmickConditionEvaluator
{
    private readonly List<GimmickConditionRuntime> _nodes = new();
    private readonly List<GimmickNodeProgress> _remote = new();
    private float _maxInterval;
    private bool _isRemote;
    private float _timingStart = -1f;

    /// <summary>ギミックで停止した時刻を起点とする。進捗の初期化では周期をずらさない。</summary>
    public bool BeginTiming(float now)
    {
        if (!IsValid || _isRemote) return false;
        _timingStart = now;
        return RefreshTiming(now);
    }

    private bool RefreshTiming(float now)
    {
        if (_timingStart < 0f) return false;
        bool changed = false;
        float elapsed = Math.Max(0f, now - _timingStart);
        foreach (var node in _nodes)
        {
            if (!(node.Definition is GimmickTimingCondition timing)) continue;
            changed |= IsComplete || node.IsComplete ? node.ClearTiming() : node.UpdateTiming(timing, elapsed);
        }
        return changed;
    }
    public GimmickConditionRuntime Root { get; }
    public GimmickEvaluationContext Shared { get; }
    public bool IsValid => Root != null;
    public bool IsComplete => Root != null && Root.IsComplete;
    public bool DidExpireDuringTick { get; private set; }

    // 今回の発話で実際に評価した声量条件。受理された末端を優先する。
    internal GimmickSpeechCondition LastEvaluatedVolumeCondition { get; private set; }

    public GimmickConditionEvaluator(GimmickConditionNode root, float maxInterval, Gimmick gimmick)
    {
        SetMaxInterval(maxInterval);
        Shared = new GimmickEvaluationContext(gimmick);
        if (TryFlatten(root, out var definitions, out _))
        {
            int index = 0;
            Root = Build(root, ref index);
        }
    }

    public void SetMaxInterval(float seconds)
    {
        _maxInterval = float.IsNaN(seconds) || float.IsInfinity(seconds)
            ? VoiceSettings.DefaultMaxGimmickIntervalSeconds : Math.Max(0f, seconds);
    }

    /// <summary>循環・参照の再利用・過大なツリーを拒否する。番号はすべての端末で同じ。</summary>
    public static bool TryFlatten(GimmickConditionNode root, out List<GimmickConditionNode> nodes, out string error)
    {
        nodes = new List<GimmickConditionNode>();
        if (!Flatten(root, nodes, new HashSet<GimmickConditionNode>(), out error)) return false;
        var roles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes)
            if (node is GimmickRoleCondition role && !roles.Add(role.Role))
            { error = "役割の募集条件が重複しています: " + role.Role; return false; }
        return true;
    }

    private static bool Flatten(GimmickConditionNode node, List<GimmickConditionNode> nodes,
        HashSet<GimmickConditionNode> seen, out string error)
    {
        if (node == null || !seen.Add(node) || nodes.Count >= GimmickNodeProgress.MaxNodes)
        { error = "条件が空、重複、循環、または32個を超えています"; return false; }
        if (!node.Validate(out error)) return false;
        nodes.Add(node);
        if (node.Children == null) { error = "子条件が空です"; return false; }
        foreach (var child in node.Children)
            if (!Flatten(child, nodes, seen, out error)) return false;
        error = null;
        return true;
    }

    private GimmickConditionRuntime Build(GimmickConditionNode node, ref int index)
    {
        var runtime = new GimmickConditionRuntime(index++, node) { Shared = Shared };
        _nodes.Add(runtime);
        if (node is GimmickRoleCondition role) Shared.BindRole(role, runtime);
        foreach (var child in node.Children) runtime.AddChild(Build(child, ref index));
        return runtime;
    }

    public bool Advance(in GimmickContext context, float now) => Advance(context, now, out _);

    public bool Advance(in GimmickContext context, float now, out string reason)
    {
        LastEvaluatedVolumeCondition = null;
        reason = "一致する未完了条件がありません";
        if (!IsValid || _isRemote || IsComplete) return false;
        Tick(now);
        if (IsComplete) return false;
        if (!AdvanceNode(Root, context, now, out reason)) return false;
        Shared.Record(context, now);
        RefreshTiming(now);
        return true;
    }

    private bool AdvanceNode(GimmickConditionRuntime node, in GimmickContext context, float now, out string reason)
    {
        reason = "一致する未完了条件がありません";
        if (node.IsComplete) return false;
        bool cycle = false;
        if (node.Children.Count == 0)
        {
            if (node.Definition is GimmickTimingCondition timing &&
                (_timingStart < 0f || !timing.IsAccepting(Math.Max(0f, now - _timingStart))))
            {
                // 言葉・担当・声量も一致する場合だけ時間外と断定する。
                reason = timing.Matches(context, Shared, out _) ? "発話受付時間外です" : null;
                return false;
            }
            if (!node.Definition.Matches(context, Shared, out reason))
            {
                RememberVolumeMismatch(node, context, reason);
                return false;
            }
            if (node.Definition is GimmickSimultaneousCondition &&
                node.SpeakerCounts.ContainsKey(context.Speaker))
            { reason = "この受付では発話済みです"; return false; }
            RememberAcceptedVolume(node);
            node.Record(context.Speaker, now, true);
        }
        else
        {
            bool accepted = false;
            bool hasFailure = false;
            string commonReason = null;
            for (int i = 0; i < node.Children.Count; i++)
            {
                if (!node.Definition.CanAdvanceChild(i, node.Children)) continue;
                if (!AdvanceNode(node.Children[i], context, now, out reason))
                {
                    // 複数の受付可能な枝で理由が異なる場合は断定しない。
                    if (!hasFailure) commonReason = reason;
                    else if (commonReason != reason) commonReason = null;
                    hasFailure = true;
                    continue;
                }
                accepted = true;
                break;
            }
            if (!accepted)
            {
                // 次に進める未成立条件を優先し、一致しない場合は成立済みの維持条件を更新する。
                foreach (var child in node.Children)
                {
                    if (!RefreshCompletedNode(child, context, now)) continue;
                    node.Record(context.Speaker, now, false);
                    if (node.Definition is GimmickParallelCondition) UpdateParallelNode(node, now);
                    reason = null;
                    return true;
                }
                // 後段の未成立の発話条件に一致した場合だけ順序違いと伝える。
                if (commonReason == "言葉が違います" && node.Definition is GimmickSequenceCondition)
                {
                    for (int i = 0; i < node.Children.Count; i++)
                    {
                        var child = node.Children[i];
                        if (child.IsComplete || node.Definition.CanAdvanceChild(i, node.Children) ||
                            !(child.Definition is GimmickSpeechCondition speech) ||
                            GimmickText.Normalize(speech.Word).Length == 0 ||
                            !speech.Matches(context, Shared, out _)) continue;
                        commonReason = "発話順序が違います";
                        break;
                    }
                }
                reason = commonReason;
                return false;
            }
            if (node.Definition is GimmickParallelCondition)
            {
                node.Record(context.Speaker, now, false);
                UpdateParallelNode(node, now);
                reason = null;
                return true;
            }
            cycle = node.Definition.IsCycleComplete(node.Children);
            node.Record(context.Speaker, now, cycle);
        }
        node.Definition.OnAccepted(context, node, Shared, now);
        if (IsGoalComplete(node)) node.Complete(now);
        else if (cycle)
            foreach (var child in node.Children) child.Reset();
        if (node.Definition is GimmickSimultaneousCondition) node.UpdateSimultaneous(now);
        reason = null;
        return true;
    }

    private void RememberAcceptedVolume(GimmickConditionRuntime node)
    {
        // 他の枝の声量不一致を、実際に受理された条件の成功表示にしない。
        LastEvaluatedVolumeCondition = node.Definition is GimmickSpeechCondition speech &&
            speech.Volume != VolumeRequirement.Any ? speech : null;
    }

    private void RememberVolumeMismatch(GimmickConditionRuntime node, in GimmickContext context, string reason)
    {
        // Matches は言葉・話者・位置を確認してから声量を判定する。
        if (LastEvaluatedVolumeCondition != null || reason != GimmickSpeechCondition.VolumeMismatchReason ||
            !(node.Definition is GimmickSpeechCondition speech)) return;
        if (speech is GimmickRoleCondition role && !Shared.CanAssignRole(role.Role, context.Speaker, role.MaxMembers)) return;
        if (speech is GimmickSimultaneousCondition && node.SpeakerCounts.ContainsKey(context.Speaker)) return;
        LastEvaluatedVolumeCondition = speech;
    }

    // 並行条件は子を消費せず、成立状態が崩れたときだけ同時成立時間を初期化する。
    private static bool UpdateParallelNode(GimmickConditionRuntime node, float now)
    {
        bool changed = node.UpdateParallelHold(node.Definition.IsCycleComplete(node.Children), now);
        bool isComplete = IsGoalComplete(node);
        if (node.IsComplete != isComplete)
        {
            node.SetCurrent(isComplete ? 1 : 0);
            if (isComplete) node.Complete(now);
            else node.ClearCompletion(now);
            changed = true;
        }
        return changed;
    }

    // 維持条件を含むグループは、最後のサイクルの成立を現在も満たす必要がある。
    private static bool IsGoalComplete(GimmickConditionRuntime node) =>
        node.Definition.IsGoalComplete(node) &&
        (!node.HasMaintenance || node.Children.Count == 0 || node.Definition.IsCycleComplete(node.Children));

    private bool RefreshCompletedNode(GimmickConditionRuntime node, in GimmickContext context, float now)
    {
        if (!node.IsComplete || !node.HasMaintenance) return false;
        if (node.Children.Count == 0)
        {
            if (!node.Definition.RequiresMaintenance) return false;
            if (!node.Definition.Matches(context, Shared, out string reason))
            {
                RememberVolumeMismatch(node, context, reason);
                return false;
            }
            RememberAcceptedVolume(node);
            node.Record(context.Speaker, now, true);
            node.Definition.OnAccepted(context, node, Shared, now);
            node.Complete(now);
            return true;
        }
        foreach (var child in node.Children)
            if (RefreshCompletedNode(child, context, now)) return true;
        return false;
    }

    /// <summary>期限切れは対象の部分木だけを初期化。ルートの期限切れは共有状態も消す。</summary>
    public bool Tick(float now)
    {
        DidExpireDuringTick = false;
        if (!IsValid || _isRemote || IsComplete) return false;
        if (Root.IsExpired(now, _maxInterval))
        {
            float timingStart = _timingStart;
            Reset();
            _timingStart = timingStart;
            RefreshTiming(now);
            DidExpireDuringTick = true;
            return true;
        }
        bool changed = TickNode(Root, now);
        return RefreshTiming(now) || changed;
    }

    private bool TickNode(GimmickConditionRuntime node, float now)
    {
        bool wasComplete = node.IsComplete;
        if (wasComplete && !node.HasMaintenance) return false;
        if (node.IsExpired(now, _maxInterval))
        {
            node.Reset();
            DidExpireDuringTick = true;
            return true;
        }
        bool changed = false;
        foreach (var child in node.Children) changed |= TickNode(child, now);
        if (node.Definition is GimmickParallelCondition)
        {
            node.UpdateClock(now);
            return UpdateParallelNode(node, now) || changed;
        }
        var before = node.Snapshot();
        node.UpdateClock(now);
        node.Definition.UpdateState(node, Shared, now);
        bool cycleComplete = node.Children.Count > 0 && node.Definition.IsCycleComplete(node.Children);
        if (wasComplete)
        {
            // 最後のサイクルだけ取り消し、過去に消化したサイクルは保持する。
            if (node.Children.Count > 0 && !cycleComplete)
                node.SetCurrent(node.Current - 1);
            if (!IsGoalComplete(node)) node.ClearCompletion(now);
        }
        else
        {
            // 時間条件などがTickで完了した場合も親に反映する。
            if (cycleComplete)
            {
                node.Record(null, now, true);
                if (!IsGoalComplete(node))
                    foreach (var child in node.Children) child.Reset();
            }
            if (IsGoalComplete(node)) node.Complete(now);
        }
        if (node.Definition is GimmickSimultaneousCondition)
            changed |= node.UpdateSimultaneous(now);
        var after = node.Snapshot();
        return changed || before.Current != after.Current || before.IsActive != after.IsActive ||
            before.IsComplete != after.IsComplete || before.SpeakerCount != after.SpeakerCount ||
            before.SpokenMask != after.SpokenMask;
    }

    public void Reset()
    {
        _timingStart = -1f;
        LastEvaluatedVolumeCondition = null;
        Root?.Reset();
        _remote.Clear();
        _isRemote = false;
        Shared.Reset();
    }

    public IReadOnlyList<GimmickNodeProgress> GetProgress()
    {
        if (_isRemote) return _remote.ToArray();
        var result = new List<GimmickNodeProgress>(_nodes.Count);
        foreach (var node in _nodes) result.Add(node.Snapshot());
        return result;
    }

    public bool ApplyRemoteProgress(IReadOnlyList<GimmickNodeProgress> progress)
    {
        bool changed = !_isRemote || _remote.Count != _nodes.Count;
        _isRemote = true;
        var values = new List<GimmickNodeProgress>(_nodes.Count);
        foreach (var node in _nodes)
        {
            var value = new GimmickNodeProgress(node.NodeId, 0, false, false, 0f, 0);
            foreach (var item in progress)
                if (item.NodeId == node.NodeId) { value = item; break; }
            if (!changed && !value.Equals(_remote[node.NodeId])) changed = true;
            values.Add(value);
        }
        if (changed)
        {
            _remote.Clear();
            _remote.AddRange(values);
        }
        return changed;
    }
}
