using System;
using UnityEngine;

/// <summary>
/// 納品数を持つ。シーンに1つ置く。ゲームの流れ・UI はここから納品数を読む。
/// </summary>
public class DeliveryCounter : MonoBehaviour
{
    /// <summary>今の納品数。</summary>
    public int Count { get; private set; }

    /// <summary>納品数が増えたときに、新しい納品数を知らせる。</summary>
    public event Action<int> CountChanged;

    /// <summary>
    /// 納品数を増やし、Console に出して知らせる。
    /// </summary>
    public void Add(int amount = 1)
    {
        if (amount <= 0)
        {
            return;
        }

        Count += amount;
        Debug.Log($"[納品] 納品数: {Count}");
        CountChanged?.Invoke(Count);
    }
}
