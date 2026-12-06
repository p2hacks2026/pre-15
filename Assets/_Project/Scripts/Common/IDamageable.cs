/// <summary>
/// ダメージを受けられるものの共通の窓口。敵の攻撃などから呼ばれる。
/// </summary>
public interface IDamageable
{
    /// <summary>ダメージを受ける。</summary>
    /// <param name="amount">ダメージ量（1以上）</param>
    void TakeDamage(int amount);
}
