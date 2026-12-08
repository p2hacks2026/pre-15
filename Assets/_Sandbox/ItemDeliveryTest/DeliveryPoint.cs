using UnityEngine;

/// <summary>
/// 納品地点。アイテムを持ったプレイヤーが範囲（Trigger）に入ると納品し、納品数を1増やす。
/// 置いただけのアイテムでは納品しない。
/// </summary>
public class DeliveryPoint : MonoBehaviour
{
    [Tooltip("納品数を持つ DeliveryCounter（空ならシーンから自動で探す）")]
    [SerializeField] private DeliveryCounter _counter;

    private void Awake()
    {
        // プレハブからシーンの物は参照できないので、未設定ならシーンから探す
        if (_counter == null)
        {
            _counter = FindAnyObjectByType<DeliveryCounter>();
        }

        if (_counter == null)
        {
            Debug.LogWarning("[納品] シーンに DeliveryCounter がありません。", this);
        }
    }

    // 範囲内で拾い直した場合も納品できるよう、Enter ではなく Stay で見る
    private void OnTriggerStay(Collider other)
    {
        ItemCarrier carrier = other.GetComponentInParent<ItemCarrier>();
        if (carrier == null || !carrier.IsHolding || _counter == null)
        {
            return;
        }

        CarryableItem item = carrier.ReleaseHeldItem();
        item.Deliver();
        _counter.Add();
    }
}
