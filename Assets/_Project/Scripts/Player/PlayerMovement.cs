using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 一人称プレイヤーの歩く・走る・ジャンプを行う（CharacterController を使用）。
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : MonoBehaviour
{
    // 接地中に地面へ押しつけておく下向きの速さ（接地判定を安定させるため）
    private const float GroundedVerticalSpeed = -2f;

    [Header("入力")]
    [SerializeField] private InputActionReference _moveAction;
    [SerializeField] private InputActionReference _jumpAction;
    [SerializeField] private InputActionReference _sprintAction;

    [Header("移動")]
    [Tooltip("歩く速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _walkSpeed = 4f;
    [Tooltip("走る速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _sprintSpeed = 7f;
    [Tooltip("ジャンプの高さ（m）")]
    [SerializeField, Min(0f)] private float _jumpHeight = 1.2f;
    [Tooltip("重力加速度（m/秒²、下向きなので負の値）")]
    [SerializeField] private float _gravity = -20f;

    private CharacterController _characterController;
    private float _verticalSpeed;

    /// <summary>移動の速さに掛ける倍率。能力などで変更する（通常は1）。</summary>
    public float SpeedMultiplier { get; set; } = 1f;

    /// <summary>地面に接しているか。</summary>
    public bool IsGrounded => _characterController != null && _characterController.isGrounded;

    /// <summary>移動・ジャンプの入力を受け付けるか。false でも重力はかかる（死亡時などに使う）。</summary>
    public bool IsControlEnabled { get; set; } = true;

    private void Awake()
    {
        _characterController = GetComponent<CharacterController>();
    }

    private void OnEnable()
    {
        SetActionEnabled(_moveAction, true);
        SetActionEnabled(_jumpAction, true);
        SetActionEnabled(_sprintAction, true);
    }

    private void OnDisable()
    {
        SetActionEnabled(_moveAction, false);
        SetActionEnabled(_jumpAction, false);
        SetActionEnabled(_sprintAction, false);
    }

    private void Update()
    {
        bool isGrounded = _characterController.isGrounded;

        // 着地したら下向きの速さをリセットする
        if (isGrounded && _verticalSpeed < 0f)
        {
            _verticalSpeed = GroundedVerticalSpeed;
        }

        // 水平移動（左Shift中は走る）
        // 操作を止めている間は水平移動・ジャンプをしない
        Vector3 horizontalVelocity = Vector3.zero;
        if (IsControlEnabled)
        {
            bool isSprinting = _sprintAction != null && _sprintAction.action.IsPressed();
            float speed = (isSprinting ? _sprintSpeed : _walkSpeed) * SpeedMultiplier;
            horizontalVelocity = GetMoveDirection() * speed;
        }

        // ジャンプ（接地中に押した瞬間だけ）
        if (IsControlEnabled && isGrounded && _jumpAction != null && _jumpAction.action.WasPressedThisFrame())
        {
            // 高さ h に届く初速 v = √(2gh)
            _verticalSpeed = Mathf.Sqrt(Mathf.Max(0f, -2f * _gravity * _jumpHeight));
        }

        // 重力
        _verticalSpeed += _gravity * Time.deltaTime;

        Vector3 velocity = horizontalVelocity + Vector3.up * _verticalSpeed;
        CollisionFlags flags = _characterController.Move(velocity * Time.deltaTime);

        // 天井に頭をぶつけたら上昇をやめる
        if ((flags & CollisionFlags.Above) != 0 && _verticalSpeed > 0f)
        {
            _verticalSpeed = 0f;
        }
    }

    /// <summary>
    /// Move の入力を、体の向きを基準にした水平方向（長さ1以下）に変換する。
    /// </summary>
    private Vector3 GetMoveDirection()
    {
        if (_moveAction == null)
        {
            return Vector3.zero;
        }

        Vector2 input = _moveAction.action.ReadValue<Vector2>();
        Vector3 direction = transform.right * input.x + transform.forward * input.y;
        return Vector3.ClampMagnitude(direction, 1f);
    }

    private static void SetActionEnabled(InputActionReference actionReference, bool isEnabled)
    {
        if (actionReference == null || actionReference.action == null)
        {
            return;
        }

        if (isEnabled)
        {
            actionReference.action.Enable();
        }
        else
        {
            actionReference.action.Disable();
        }
    }
}
