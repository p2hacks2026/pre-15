using UnityEngine;

/// <summary>ギミックの突破演出の基底。条件判定とは独立して差し替えられる。</summary>
public abstract class GimmickEffect : MonoBehaviour
{
    // 既存の突破処理だけを持つ派生クラスにも互換性を保つ。
    public virtual void OnWaiting() { }
    public virtual void OnProgressChanged() { }
    public virtual void OnConditionCompleted(int nodeId) { }

    /// <summary>突破したときの演出を始める（全端末で呼ばれる）。</summary>
    public abstract void Play();

    /// <summary>通信ルーム終了時などに、演出と見た目を初期状態へ戻す。</summary>
    public abstract void ResetEffect();
}
