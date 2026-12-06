using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// マウスで一人称視点を回す。左右は体ごと、上下はカメラだけを回す。
/// プレイ中はカーソルを固定し、Escで解除、左クリックで再固定する。
/// </summary>
public class PlayerLook : MonoBehaviour
{
    [Header("入力")]
    [SerializeField] private InputActionReference _lookAction;

    [Header("カメラ")]
    [Tooltip("上下に回すカメラ（プレイヤーの子）")]
    [SerializeField] private Transform _cameraRoot;
    [Tooltip("マウス感度（マウス移動量1あたりの角度）")]
    [SerializeField, Min(0f)] private float _sensitivity = 0.1f;
    [Tooltip("上下に向けられる最大角度（度）")]
    [SerializeField, Range(0f, 89f)] private float _pitchLimit = 85f;

    // 現在の上下角度（下向きが正）
    private float _pitch;

    private void OnEnable()
    {
        if (_lookAction != null && _lookAction.action != null)
        {
            _lookAction.action.Enable();
        }

        SetCursorLocked(true);
    }

    private void OnDisable()
    {
        if (_lookAction != null && _lookAction.action != null)
        {
            _lookAction.action.Disable();
        }

        SetCursorLocked(false);
    }

    private void Update()
    {
        // カーソル固定の切り替え
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            SetCursorLocked(false);
        }
        else if (Cursor.lockState != CursorLockMode.Locked
                 && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            SetCursorLocked(true);
        }

        // カーソル固定中だけ視点を回す
        if (Cursor.lockState != CursorLockMode.Locked || _lookAction == null || _lookAction.action == null)
        {
            return;
        }

        // マウスの移動量は1フレーム分の値なので Time.deltaTime は掛けない
        Vector2 look = _lookAction.action.ReadValue<Vector2>() * _sensitivity;

        // 左右: 体ごと回す
        transform.Rotate(0f, look.x, 0f);

        // 上下: カメラだけ回し、上限で止める
        if (_cameraRoot != null)
        {
            _pitch = Mathf.Clamp(_pitch - look.y, -_pitchLimit, _pitchLimit);
            _cameraRoot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
        }
    }

    private void SetCursorLocked(bool isLocked)
    {
        Cursor.lockState = isLocked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !isLocked;
    }
}
