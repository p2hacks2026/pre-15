using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// アイテムを拾う・持つ・置く。Interact（E長押し）で、持っていなければ拾い、持っていれば置く。
/// 持てるのは1個だけ。
/// </summary>
public class ItemCarrier : MonoBehaviour
{
    // 置くときに壁から離す距離（壁に埋まらないように）
    private const float WallMargin = 0.3f;
    // 置く位置を壁の手前に寄せるときの判定の太さ
    private const float DropCheckRadius = 0.25f;

    [Header("入力")]
    [SerializeField] private InputActionReference _interactAction;

    [Header("参照")]
    [Tooltip("光線の起点と向きにするカメラ（CameraRoot）")]
    [SerializeField] private Transform _cameraRoot;
    [Tooltip("持っている間アイテムを置く位置（CameraRoot の子）")]
    [SerializeField] private Transform _holdPoint;

    [Header("拾う・置く")]
    [Tooltip("拾える距離（m）")]
    [SerializeField, Min(0f)] private float _pickUpDistance = 2.5f;
    [Tooltip("拾う光線が当たる対象のレイヤー")]
    [SerializeField] private LayerMask _pickUpMask = ~0;
    [Tooltip("置く位置までの水平距離（m）")]
    [SerializeField, Min(0f)] private float _dropDistance = 1f;

    /// <summary>持っているアイテム。持っていなければ null。</summary>
    public CarryableItem HeldItem { get; private set; }

    /// <summary>アイテムを持っているか。</summary>
    public bool IsHolding => HeldItem != null;

    private void OnEnable()
    {
        if (_interactAction != null && _interactAction.action != null)
        {
            _interactAction.action.Enable();
        }
    }

    private void OnDisable()
    {
        if (_interactAction != null && _interactAction.action != null)
        {
            _interactAction.action.Disable();
        }
    }

    private void Update()
    {
        if (_interactAction == null || _interactAction.action == null)
        {
            return;
        }

        // Hold 設定なので、長押しが成立したフレームだけ反応する
        if (!_interactAction.action.WasPerformedThisFrame())
        {
            return;
        }

        if (IsHolding)
        {
            Drop();
        }
        else
        {
            TryPickUp();
        }
    }

    /// <summary>
    /// 持っているアイテムを目の前に置く。持っていなければ何もしない。
    /// </summary>
    public void Drop()
    {
        if (!IsHolding)
        {
            return;
        }

        CarryableItem item = HeldItem;
        HeldItem = null;
        item.Drop(GetDropPosition(), Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
    }

    /// <summary>
    /// 持っているアイテムを手放して返す（納品地点が使う）。持っていなければ null。
    /// </summary>
    public CarryableItem ReleaseHeldItem()
    {
        CarryableItem item = HeldItem;
        HeldItem = null;
        return item;
    }

    /// <summary>
    /// 画面中央の先にあるアイテムを拾う。拾えたら true。
    /// </summary>
    private bool TryPickUp()
    {
        if (_cameraRoot == null || _holdPoint == null)
        {
            return false;
        }

        // 最初に当たった物がアイテムのときだけ拾う（壁の向こうは拾えない）
        Ray ray = new Ray(_cameraRoot.position, _cameraRoot.forward);
        if (!Physics.Raycast(ray, out RaycastHit hit, _pickUpDistance, _pickUpMask, QueryTriggerInteraction.Ignore))
        {
            return false;
        }

        CarryableItem item = hit.collider.GetComponentInParent<CarryableItem>();
        if (item == null || item.IsHeld)
        {
            return false;
        }

        item.PickUp(_holdPoint);
        HeldItem = item;
        return true;
    }

    /// <summary>
    /// 置く位置を求める。カメラの水平な前方 _dropDistance の地点で、間に壁があれば壁の手前にする。
    /// </summary>
    private Vector3 GetDropPosition()
    {
        Vector3 origin = _cameraRoot != null ? _cameraRoot.position : transform.position + Vector3.up;
        Vector3 forward = transform.forward;
        float distance = _dropDistance;

        if (Physics.SphereCast(origin, DropCheckRadius, forward, out RaycastHit hit, _dropDistance,
                _pickUpMask, QueryTriggerInteraction.Ignore))
        {
            distance = Mathf.Max(0f, hit.distance - WallMargin);
        }

        // 高さは持つ位置に合わせ、そこから重力で落とす
        float height = _holdPoint != null ? _holdPoint.position.y : origin.y;
        Vector3 position = origin + forward * distance;
        position.y = height;
        return position;
    }
}
