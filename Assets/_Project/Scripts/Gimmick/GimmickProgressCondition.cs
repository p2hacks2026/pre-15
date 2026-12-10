using System;

/// <summary>
/// 進捗を持つ条件の基底。他の条件(言葉・色・先頭・声量)をすべて満たした発話だけを TryAdvance で渡し、
/// 進捗がたまったら満たしたことにする。回数条件(CountCondition)や、複数語の条件(#70)はこれを継承する。
/// 進捗を判定して持つのは判定する端末(通信時はホスト)で、他の端末は ApplyRemote で表示だけ合わせる。
/// 1つのギミックに付けられる進捗付き条件は1つまで。
/// </summary>
public abstract class GimmickProgressCondition : GimmickCondition
{
    /// <summary>進捗が変わったときに呼ばれる(表示の更新用)。</summary>
    public event Action ProgressChanged;

    /// <summary>いまの進捗(たまった回数など)。</summary>
    public abstract int Current { get; }

    /// <summary>満たすのに必要な進捗。</summary>
    public abstract int Required { get; }

    /// <summary>必要な進捗がたまったか。</summary>
    public bool IsComplete => Current >= Required;

    /// <summary>
    /// 他の条件を満たした発話を進捗に加える。now は判定する端末の時刻(秒)。
    /// 必要な進捗がたまったら true。たまっていなければ false で、理由を reason に入れる。
    /// </summary>
    public abstract bool TryAdvance(in GimmickContext context, float now, out string reason);

    /// <summary>時間切れを確認し、進捗を初期化したら true。発話がなくても一定間隔で呼ぶ。</summary>
    public abstract bool Tick(float now);

    /// <summary>進捗を初期化する。</summary>
    public abstract void ResetProgress();

    /// <summary>他の端末から受け取った進捗を表示用に反映する(時刻の判定はしない)。</summary>
    public abstract void ApplyRemote(int current);

    // 進捗付き条件は Gimmick が他の条件のあとに TryAdvance で扱う。ここは完了したかの確認だけ。
    public override bool IsSatisfied(in GimmickContext context, out string reason)
    {
        reason = IsComplete ? null : "あと " + (Required - Current) + " 回必要です";
        return IsComplete;
    }

    protected void NotifyProgressChanged()
    {
        ProgressChanged?.Invoke();
    }
}
