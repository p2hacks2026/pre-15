using System;
using System.Collections.Generic;
using UnityEngine;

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

    public int RequiredCount => _requiredCount;
    public bool RequiresContinuousInput => _requiresContinuousInput || _requiredCount == 0;
    public float TimeLimitSeconds => _timeLimitSeconds;
    public virtual IReadOnlyList<GimmickConditionNode> Children => Array.Empty<GimmickConditionNode>();

    public void ConfigureProgress(int requiredCount, bool requiresContinuousInput, float timeLimitSeconds)
    {
        _requiredCount = requiredCount;
        _requiresContinuousInput = requiresContinuousInput;
        _timeLimitSeconds = timeLimitSeconds;
    }

    /// <summary>個別の発話を受理できるか。継続系条件の入口もここに追加できる。</summary>
    public abstract bool Matches(in GimmickContext context, GimmickEvaluationContext shared, out string reason);

    /// <summary>発話を受理した直後の拡張点。役割の登録などを行える。</summary>
    public virtual void OnAccepted(in GimmickContext context, GimmickConditionRuntime runtime,
        GimmickEvaluationContext shared, float now) { }

    /// <summary>後続条件はここで回数以外の完了判定も追加できる。</summary>
    public virtual bool IsGoalComplete(GimmickConditionRuntime runtime) =>
        RequiredCount > 0 && runtime.Current >= RequiredCount;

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
        error = null;
        return true;
    }
}
