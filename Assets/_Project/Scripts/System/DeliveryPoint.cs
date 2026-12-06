using UnityEngine;

/// <summary>
/// 納品地点。アイテムを持ったプレイヤーが範囲（BoxCollider）の中にいると納品し、納品数を1増やす。
/// 置いただけのアイテムでは納品しない。
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class DeliveryPoint : MonoBehaviour
{
    // 一度に調べる Collider の最大数
    private const int MaxOverlaps = 16;

    [Tooltip("納品数を持つ DeliveryCounter（空ならシーンから自動で探す）")]
    [SerializeField] private DeliveryCounter _counter;

    private BoxCollider _area;
    private readonly Collider[] _overlaps = new Collider[MaxOverlaps];

    private void Awake()
    {
        _area = GetComponent<BoxCollider>();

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

    // CharacterController は Trigger の知らせが届かないことがあるので、範囲内を毎フレーム調べる
    private void Update()
    {
        if (_counter == null)
        {
            return;
        }

        Vector3 center = transform.TransformPoint(_area.center);
        Vector3 halfExtents = Vector3.Scale(_area.size, transform.lossyScale) * 0.5f;
        int count = Physics.OverlapBoxNonAlloc(center, halfExtents, _overlaps, transform.rotation,
            ~0, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            ItemCarrier carrier = _overlaps[i].GetComponentInParent<ItemCarrier>();
            if (carrier == null || !carrier.IsHolding)
            {
                continue;
            }

            CarryableItem item = carrier.ReleaseHeldItem();
            item.Deliver();
            _counter.Add();
        }
    }
}
