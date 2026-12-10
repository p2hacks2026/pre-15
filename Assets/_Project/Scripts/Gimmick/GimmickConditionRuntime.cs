using System.Collections.Generic;
using UnityEngine;

/// <summary>1ノード・1個体の進捗。設定の参照だけを保持し、設定自体は変更しない。</summary>
public sealed class GimmickConditionRuntime
{
    private readonly Dictionary<RunnerMember, int> _speakerCounts = new();
    private readonly List<GimmickConditionRuntime> _children = new();

    public int NodeId { get; }

    /// <summary>評価コンテキスト。参加人数・担当色の番号を取るために使う(評価器が設定する)。</summary>
    public GimmickEvaluationContext Shared { get; internal set; }

    /// <summary>判定時の参加人数。取れないときは 0。</summary>
    public int ParticipantCount => Shared != null && Shared.Gimmick != null ? Shared.Gimmick.ParticipantCount : 0;
    public GimmickConditionNode Definition { get; }
    public IReadOnlyList<GimmickConditionRuntime> Children => _children;
    public IReadOnlyDictionary<RunnerMember, int> SpeakerCounts => _speakerCounts;
    public int Current { get; private set; }
    public int SpeakerCount => _speakerCounts.Count;
    public bool IsActive { get; private set; }
    public bool IsComplete { get; private set; }
    public float Elapsed { get; private set; }
    public float FirstTime { get; private set; } = -1f;
    public float LastTime { get; private set; } = -1f;
    private float _lastTick = -1f;

    public GimmickConditionRuntime(int nodeId, GimmickConditionNode definition)
    { NodeId = nodeId; Definition = definition; }

    internal void AddChild(GimmickConditionRuntime child) => _children.Add(child);

    public void Record(RunnerMember speaker, float now, bool count)
    {
        UpdateClock(now);
        if (FirstTime < 0f) FirstTime = now;
        LastTime = now;
        IsActive = true;
        if (count && Current < GimmickNodeProgress.MaxCount) Current++;
        if (speaker != null)
        {
            _speakerCounts.TryGetValue(speaker, out int n);
            _speakerCounts[speaker] = Mathf.Min(n + 1, GimmickNodeProgress.MaxCount);
        }
    }

    public void SetActive(bool active, float now)
    {
        UpdateClock(now);
        IsActive = active;
        if (active && FirstTime < 0f) FirstTime = now;
    }

    public void UpdateClock(float now)
    {
        if (IsActive && !IsComplete && _lastTick >= 0f)
            Elapsed += Mathf.Max(0f, now - _lastTick);
        _lastTick = now;
    }

    /// <summary>後続の減少・累積型条件で進捗値を調整するための入口。</summary>
    public void SetCurrent(int current) => Current = Mathf.Clamp(current, 0, GimmickNodeProgress.MaxCount);

    public void SetElapsed(float elapsed)
    {
        if (!float.IsNaN(elapsed) && !float.IsInfinity(elapsed))
            Elapsed = Mathf.Max(0f, elapsed);
    }

    public void Complete(float now)
    {
        UpdateClock(now);
        IsComplete = true;
        IsActive = false;
    }

    public bool IsExpired(float now, float maxInterval) =>
        !IsComplete && FirstTime >= 0f &&
        ((Definition.TimeLimitSeconds > 0f && now - FirstTime > Definition.TimeLimitSeconds) ||
         (Definition.RequiresContinuousInput && maxInterval > 0f && LastTime >= 0f && now - LastTime > maxInterval) ||
         (Definition.MaxInputIntervalSeconds > 0f && LastTime >= 0f && now - LastTime > Definition.MaxInputIntervalSeconds));

    public void Reset()
    {
        Current = 0;
        IsActive = false;
        IsComplete = false;
        Elapsed = 0f;
        FirstTime = LastTime = _lastTick = -1f;
        _speakerCounts.Clear();
        foreach (var child in _children) child.Reset();
    }

    /// <summary>発話済みの担当色の番号(0〜3)をビットにした値。</summary>
    public int SpokenMask
    {
        get
        {
            Gimmick gimmick = Shared != null ? Shared.Gimmick : null;
            int mask = 0;
            if (gimmick == null) return mask;
            foreach (RunnerMember speaker in _speakerCounts.Keys)
            {
                int index = gimmick.GetColorIndex(speaker);
                if (index >= 0 && index < GimmickConditionNode.MaxPeople) mask |= 1 << index;
            }
            return mask;
        }
    }

    public GimmickNodeProgress Snapshot() =>
        new GimmickNodeProgress(NodeId, Current, IsActive, IsComplete, Elapsed, SpeakerCount, SpokenMask);
}
