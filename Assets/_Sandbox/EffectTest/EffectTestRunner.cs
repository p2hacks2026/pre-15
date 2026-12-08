using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// #59 確認用。キー操作で EffectPlayer の各呼び出しを試す（本番からは参照しない）。
/// 1=位置指定 / 2=追従 / 3=既存Animatorの再生 / 4=誤指定（警告だけが出て止まらない）
/// </summary>
public class EffectTestRunner : MonoBehaviour
{
    [SerializeField] private GameObject _particlePrefab;
    [SerializeField] private GameObject _animatedPrefab;
    [Tooltip("追従の確認用。左右に往復する")]
    [SerializeField] private Transform _followTarget;
    [Tooltip("既存Animatorの再生の確認用")]
    [SerializeField] private Animator _existingAnimator;
    [SerializeField] private float _moveRange = 3f;

    private Vector3 _followStart;

    private void Start()
    {
        if (_followTarget != null)
        {
            _followStart = _followTarget.position;
        }
    }

    private void Update()
    {
        if (_followTarget != null)
        {
            _followTarget.position = _followStart + Vector3.right * Mathf.Sin(Time.time) * _moveRange;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            return;
        }

        if (keyboard.digit1Key.wasPressedThisFrame)
        {
            // 位置指定（種類の違うプレハブを同じ呼び方で出す）
            EffectPlayer.Play(_particlePrefab, new Vector3(-2f, 1f, 0f));
            EffectPlayer.Play(_animatedPrefab, new Vector3(2f, 1f, 0f));
        }

        if (keyboard.digit2Key.wasPressedThisFrame)
        {
            EffectPlayer.Play(_particlePrefab, _followTarget);
        }

        if (keyboard.digit3Key.wasPressedThisFrame)
        {
            EffectPlayer.PlayAnimation(_existingAnimator, "Play");
        }

        if (keyboard.digit4Key.wasPressedThisFrame)
        {
            EffectPlayer.Play(null, Vector3.zero);
            EffectPlayer.Play(_particlePrefab, (Transform)null);
            EffectPlayer.PlayAnimation(null, "Play");
            EffectPlayer.PlayAnimation(_existingAnimator, "");
        }
    }
}
