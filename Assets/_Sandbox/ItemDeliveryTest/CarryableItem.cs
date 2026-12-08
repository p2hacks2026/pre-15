using UnityEngine;

/// <summary>
/// プレイヤーが拾って運べるアイテム。持たれている間は物理を止め、Collider を切る。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class CarryableItem : MonoBehaviour
{
    private Rigidbody _rigidbody;
    private Collider[] _colliders;
    // 持つ前の補間設定（置いたときに戻す）
    private RigidbodyInterpolation _interpolation;

    /// <summary>持たれているか。</summary>
    public bool IsHeld { get; private set; }

    private void Awake()
    {
        _rigidbody = GetComponent<Rigidbody>();
        _colliders = GetComponentsInChildren<Collider>();
    }

    /// <summary>
    /// 拾われたときに呼ぶ。holdPoint の子にして位置・回転を合わせる。
    /// </summary>
    public void PickUp(Transform holdPoint)
    {
        IsHeld = true;
        _rigidbody.linearVelocity = Vector3.zero;
        _rigidbody.angularVelocity = Vector3.zero;
        _rigidbody.isKinematic = true;
        // 補間が有効だと親を動かしても位置が追従しないので、持つ間は切る
        _interpolation = _rigidbody.interpolation;
        _rigidbody.interpolation = RigidbodyInterpolation.None;
        SetCollidersEnabled(false);

        transform.SetParent(holdPoint, false);
        transform.localPosition = Vector3.zero;
        transform.localRotation = Quaternion.identity;
    }

    /// <summary>
    /// 置かれたときに呼ぶ。親を外し、物理と Collider を戻して重力で落とす。
    /// </summary>
    public void Drop(Vector3 position, Quaternion rotation)
    {
        IsHeld = false;
        transform.SetParent(null, true);
        transform.SetPositionAndRotation(position, rotation);

        SetCollidersEnabled(true);
        _rigidbody.interpolation = _interpolation;
        _rigidbody.isKinematic = false;
        _rigidbody.linearVelocity = Vector3.zero;
        _rigidbody.angularVelocity = Vector3.zero;
    }

    /// <summary>
    /// 納品されたときに呼ぶ。自分を消す。
    /// </summary>
    public void Deliver()
    {
        IsHeld = false;
        Destroy(gameObject);
    }

    private void SetCollidersEnabled(bool isEnabled)
    {
        foreach (Collider itemCollider in _colliders)
        {
            itemCollider.enabled = isEnabled;
        }
    }
}
