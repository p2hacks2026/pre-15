using System.Collections.Generic;
using UnityEngine;

/// <summary>1ノード・1個体の進捗。設定の参照だけを保持し、設定自体は変更しない。</summary>
public sealed class GimmickConditionRuntime
{
    private readonly Dictionary<RunnerMember, int> _speakerCounts = new();
    private uint _countColors;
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
    private float _lastDecayTime = -1f;
    private double _decayRemainder;
    private bool _hasTiming;
    private bool _isAccepting;
    private bool _isInitialWait;
    private float _timingRemaining;
    private float _parallelHoldStart = -1f;
    public float ParallelHoldElapsed { get; private set; }

    /// <summary>全条件が成立している区間だけを測る。表示値とは別に判定する。</summary>
    internal bool UpdateParallelHold(bool allComplete, float now)
    {
        var parallel = (GimmickParallelCondition)Definition;
        float before = ParallelDisplayElapsed;
        if (!allComplete)
        {
            _parallelHoldStart = -1f;
            ParallelHoldElapsed = 0f;
        }
        else
        {
            if (_parallelHoldStart < 0f) _parallelHoldStart = now;
            ParallelHoldElapsed = Mathf.Clamp(now - _parallelHoldStart, 0f, parallel.HoldSeconds);
        }
        return before != ParallelDisplayElapsed;
    }

    // 通信と表示には0.1秒単位の値を使う。成立時は設定値そのものを返す。
    private float ParallelDisplayElapsed => Definition is GimmickParallelCondition parallel
        ? (ParallelHoldElapsed >= parallel.HoldSeconds ? parallel.HoldSeconds :
            (float)(System.Math.Floor((double)ParallelHoldElapsed * 10d) / 10d))
        : Elapsed;

    /// <summary>判定には丸め前の時刻を使い、表示用の残り時間だけ0.1秒単位にする。</summary>
    internal bool UpdateTiming(GimmickTimingCondition timing, float elapsed)
    {
        bool accepting = timing.IsAccepting(elapsed);
        bool initialWait = timing.IsInitialWait(elapsed);
        float remaining = (float)(System.Math.Ceiling((double)timing.GetRemainingSeconds(elapsed) * 10d) / 10d);
        bool changed = !_hasTiming || _isAccepting != accepting || _isInitialWait != initialWait || _timingRemaining != remaining;
        _hasTiming = true;
        _isAccepting = accepting;
        _isInitialWait = initialWait;
        _timingRemaining = remaining;
        return changed;
    }

    /// <summary>同時発話の受付状態。表示値だけを0.1秒単位に丸める。</summary>
    internal bool UpdateSimultaneous(float now)
    {
        if (!(Definition is GimmickSimultaneousCondition simultaneous) || IsComplete || FirstTime < 0f)
            return ClearTiming();
        float remaining = Mathf.Max(0f, simultaneous.WindowSeconds - (now - FirstTime));
        remaining = (float)(System.Math.Ceiling((double)remaining * 10d) / 10d);
        bool changed = !_hasTiming || !_isAccepting || _isInitialWait || _timingRemaining != remaining;
        _hasTiming = _isAccepting = true;
        _isInitialWait = false;
        _timingRemaining = remaining;
        return changed;
    }

    internal bool ClearTiming()
    {
        if (!_hasTiming) return false;
        _hasTiming = _isAccepting = _isInitialWait = false;
        _timingRemaining = 0f;
        return true;
    }

    internal bool HasMaintenance
    {
        get
        {
            if (Definition.RequiresMaintenance) return true;
            foreach (var child in _children)
                if (child.HasMaintenance) return true;
            return false;
        }
    }

    public GimmickConditionRuntime(int nodeId, GimmickConditionNode definition)
    { NodeId = nodeId; Definition = definition; }

    internal void AddChild(GimmickConditionRuntime child) => _children.Add(child);

    public void Record(RunnerMember speaker, float now, bool count)
    {
        UpdateClock(now);
        if (FirstTime < 0f) FirstTime = now;
        LastTime = now;
        IsActive = true;
        int maxCount = Definition.RequiredCount > 0
            ? Definition.RequiredCount
            : GimmickNodeProgress.MaxCount;
        if (count && Current < maxCount)
        {
            // 回数枠を表示する発話条件だけに、実際に受理した発話者を記録する。
            if (Definition is GimmickSpeechCondition && !(Definition is GimmickDecayCondition) &&
                Definition.RequiredCount > 1 && Definition.RequiredCount <= GimmickNodeProgress.MaxCountColorSlots)
            {
                int index = Shared?.Gimmick != null ? Shared.Gimmick.GetColorIndex(speaker) : -1;
                _countColors = GimmickNodeProgress.SetCountColor(_countColors, Current, index);
            }
            Current++;
        }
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
    public void SetCurrent(int current)
    {
        Current = Mathf.Clamp(current, 0, GimmickNodeProgress.MaxCount);
        _countColors = GimmickNodeProgress.TrimCountColors(_countColors, Current);
    }

    /// <summary>発話時点から減少の猶予時間を計り直す。</summary>
    public void RestartDecayClock(float now, bool isAtMaximum)
    {
        _lastDecayTime = now;
        if (isAtMaximum) _decayRemainder = 0d;
    }

    /// <summary>猶予を過ぎた区間だけを積算する。端数は次回に繰り越す。</summary>
    public void ApplyDecay(float now, float delaySeconds, float decayPerSecond)
    {
        if (_lastDecayTime < 0f || now <= _lastDecayTime || LastTime < 0f) return;
        float start = Mathf.Max(_lastDecayTime, LastTime + delaySeconds);
        _lastDecayTime = now;
        if (Current == 0 || now <= start) return;

        double loss = _decayRemainder + (double)(now - start) * decayPerSecond;
        int amount = (int)System.Math.Min(Current, System.Math.Floor(loss));
        _decayRemainder = amount >= Current ? 0d : loss - amount;
        SetCurrent(Current - amount);
        if (Current == 0) IsActive = false;
    }

    /// <summary>維持条件が崩れたとき、進捗を残して成立だけを解除する。</summary>
    public void ClearCompletion(float now)
    {
        UpdateClock(now);
        IsComplete = false;
        IsActive = Current > 0 || (_children.Count > 0 && FirstTime >= 0f);
    }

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
        ((Definition is GimmickSimultaneousCondition simultaneous && now - FirstTime > simultaneous.WindowSeconds) ||
         (Definition.TimeLimitSeconds > 0f && now - FirstTime > Definition.TimeLimitSeconds) ||
         (Definition.RequiresContinuousInput && maxInterval > 0f && LastTime >= 0f && now - LastTime > maxInterval) ||
         (Definition.MaxInputIntervalSeconds > 0f && LastTime >= 0f && now - LastTime > Definition.MaxInputIntervalSeconds));

    public void Reset()
    {
        Current = 0;
        _countColors = 0;
        IsActive = false;
        IsComplete = false;
        Elapsed = 0f;
        FirstTime = LastTime = _lastTick = _lastDecayTime = -1f;
        _decayRemainder = 0d;
        _hasTiming = _isAccepting = _isInitialWait = false;
        _timingRemaining = 0f;
        _parallelHoldStart = -1f;
        ParallelHoldElapsed = 0f;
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
        new GimmickNodeProgress(NodeId, Current, IsActive, IsComplete, ParallelDisplayElapsed, SpeakerCount, SpokenMask,
            _hasTiming, _isAccepting, _isInitialWait, _timingRemaining, _countColors);
}
