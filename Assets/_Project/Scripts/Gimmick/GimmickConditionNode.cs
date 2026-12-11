using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>必要な発話者の人数の決め方。</summary>
public enum PeopleRequirement
{
    /// <summary>指定した人数(1人なら人数の制限なし)。</summary>
    Specified,

    /// <summary>判定時の参加者全員。</summary>
    All
}

/// <summary>条件ツリーの設定。実行中の状態は持たない。</summary>
[Serializable]
public abstract class GimmickConditionNode
{
    [Tooltip("必要回数。0は上限なし（連続入力を有効にする）")]
    [SerializeField, Range(0, 99)] private int _requiredCount = 1;
    [Tooltip("ゲーム共通の最大発話間隔を適用する")]
    [SerializeField] private bool _requiresContinuousInput;
    [Tooltip("最初の成立からの制限時間（秒）。0は制限なし")]
    [SerializeField, Min(0f)] private float _timeLimitSeconds;
    [Tooltip("必要な発話者の決め方。指定人数(1人は制限なし)か、参加者全員")]
    [SerializeField] private PeopleRequirement _peopleMode = PeopleRequirement.Specified;
    [Tooltip("必要な発話者の人数(1〜4)。この条件以下で受理された発話の、異なる発話者の数")]
    [SerializeField, Range(1, MaxPeople)] private int _requiredPeople = 1;

    public const int MaxPeople = 4;

    public PeopleRequirement PeopleMode => _peopleMode;
    public int ConfiguredPeople => _requiredPeople;

    public virtual int RequiredCount => _requiredCount;
    /// <summary>成立後もギミック突破までは条件を更新するか。</summary>
    public virtual bool RequiresMaintenance => false;
    public bool RequiresContinuousInput => _requiresContinuousInput || _requiredCount == 0;
    public float TimeLimitSeconds => _timeLimitSeconds;
    /// <summary>個別の発話間隔。0は個別の制限なし。</summary>
    public virtual float MaxInputIntervalSeconds => 0f;
    public virtual IReadOnlyList<GimmickConditionNode> Children => Array.Empty<GimmickConditionNode>();

    public void ConfigureProgress(int requiredCount, bool requiresContinuousInput, float timeLimitSeconds)
    {
        _requiredCount = requiredCount;
        _requiresContinuousInput = requiresContinuousInput;
        _timeLimitSeconds = timeLimitSeconds;
    }

    public void ConfigurePeople(PeopleRequirement mode, int requiredPeople)
    {
        _peopleMode = mode;
        _requiredPeople = requiredPeople;
    }

    /// <summary>必要な発話者の人数。participants は判定時の参加人数。</summary>
    public int RequiredPeople(int participants) =>
        _peopleMode == PeopleRequirement.All ? Math.Min(MaxPeople, Math.Max(1, participants)) : _requiredPeople;

    /// <summary>人数の条件が1人より多いか(2人以上、または全員)。</summary>
    public bool HasPeopleCondition => _peopleMode == PeopleRequirement.All || _requiredPeople > 1;

    /// <summary>個別の発話を受理できるか。継続系条件の入口もここに追加できる。</summary>
    public abstract bool Matches(in GimmickContext context, GimmickEvaluationContext shared, out string reason);

    /// <summary>発話を受理した直後の拡張点。役割の登録などを行える。</summary>
    public virtual void OnAccepted(in GimmickContext context, GimmickConditionRuntime runtime,
        GimmickEvaluationContext shared, float now) { }

    /// <summary>後続条件はここで回数以外の完了判定も追加できる。</summary>
    public virtual bool IsGoalComplete(GimmickConditionRuntime runtime) =>
        RequiredCount > 0 && runtime.Current >= RequiredCount &&
        runtime.SpeakerCount >= RequiredPeople(runtime.ParticipantCount);

    /// <summary>後続の継続時間・無音などの条件は状態更新を拡張できる。</summary>
    public virtual void UpdateState(GimmickConditionRuntime runtime, GimmickEvaluationContext shared, float now) { }

    /// <summary>子の評価を許可するか。順序判定の拡張点。</summary>
    public virtual bool CanAdvanceChild(int index, IReadOnlyList<GimmickConditionRuntime> children) => true;

    /// <summary>グループ1回分の成立判定。既定はAND。</summary>
    public virtual bool IsCycleComplete(IReadOnlyList<GimmickConditionRuntime> children)
    {
        if (children.Count == 0) return false;
        foreach (var child in children)
            if (!child.IsComplete) return false;
        return true;
    }

    public virtual void CollectRecognitionWords(List<string> words) { }

    public virtual bool Validate(out string error)
    {
        if (_requiredCount < 0 || _requiredCount > 99 || float.IsNaN(_timeLimitSeconds) ||
            float.IsInfinity(_timeLimitSeconds) || _timeLimitSeconds < 0f)
        {
            error = "回数または制限時間が不正です";
            return false;
        }
        if (!Enum.IsDefined(typeof(PeopleRequirement), _peopleMode) || _requiredPeople < 1 || _requiredPeople > MaxPeople)
        {
            error = "必要人数が不正です";
            return false;
        }
        error = null;
        return true;
    }
}
