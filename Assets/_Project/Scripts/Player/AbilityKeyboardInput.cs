using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// キーボードで能力を発動する代用の入力。押していた時間からパッションを決めて、仕組みの入口を呼ぶ。
/// </summary>
public class AbilityKeyboardInput : MonoBehaviour
{
    [Header("呼ぶ相手")]
    [Tooltip("空なら同じオブジェクトから探す")]
    [SerializeField] private AbilityActivator _abilityActivator;

    [Header("1つ目（初期設定: Player/Previous = 1キー）")]
    [SerializeField] private InputActionReference _firstAction;
    [SerializeField] private string _firstKeyword = "来るなー";

    [Header("2つ目（初期設定: Player/Next = 2キー）")]
    [SerializeField] private InputActionReference _secondAction;
    [SerializeField] private string _secondKeyword = "死にたくない";

    [Header("パッション")]
    [Tooltip("この秒数以上押すとパッション100%")]
    [SerializeField, Min(0.01f)] private float _fullPassionHoldSeconds = 1.5f;

    private float _firstPressedTime;
    private float _secondPressedTime;

    private void Awake()
    {
        if (_abilityActivator == null)
        {
            _abilityActivator = GetComponent<AbilityActivator>();
        }
    }

    private void OnEnable()
    {
        SetActionEnabled(_firstAction, true);
        SetActionEnabled(_secondAction, true);
    }

    private void OnDisable()
    {
        SetActionEnabled(_firstAction, false);
        SetActionEnabled(_secondAction, false);
    }

    private void Update()
    {
        HandleKey(_firstAction, _firstKeyword, ref _firstPressedTime);
        HandleKey(_secondAction, _secondKeyword, ref _secondPressedTime);
    }

    /// <summary>
    /// 押した時刻を覚え、離したときに押していた時間からパッションを出して入口を呼ぶ。
    /// </summary>
    private void HandleKey(InputActionReference actionReference, string keyword, ref float pressedTime)
    {
        if (actionReference == null || actionReference.action == null)
        {
            return;
        }

        InputAction action = actionReference.action;

        if (action.WasPressedThisFrame())
        {
            pressedTime = Time.time;
        }

        if (action.WasReleasedThisFrame() && _abilityActivator != null)
        {
            float heldSeconds = Time.time - pressedTime;
            float passion = Mathf.Clamp01(heldSeconds / _fullPassionHoldSeconds);
            _abilityActivator.TryActivate(keyword, passion);
        }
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
