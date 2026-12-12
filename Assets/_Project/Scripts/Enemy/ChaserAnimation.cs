using UnityEngine;

/// <summary>追跡の状態と速度を見た目の歩行アニメーションに反映する。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ChaserMonster))]
public class ChaserAnimation : MonoBehaviour
{
    [SerializeField] private Animator _animator;
    [Tooltip("通常の再生速度に対応する追跡速度（m/秒）")]
    [SerializeField, Min(0.01f)] private float _referenceSpeed = 3f;
    [Tooltip("歩行中の最低アニメーション再生倍率")]
    [SerializeField, Min(0f)] private float _minWalkPlaybackSpeed = 0.5f;
    [Tooltip("歩行アニメーションの再生速度を滑らかに変える時間（秒）")]
    [SerializeField, Min(0f)] private float _speedBlendTime = 0.2f;

    [Header("終了演出")]
    [Tooltip("Attack用のAnimator。未設定なら歩行と同じAnimatorを使用する")]
    [SerializeField] private Animator _attackAnimator;
    [SerializeField] private AnimationClip _attackClip;
    [SerializeField, Min(0.01f)] private float _attackPlaybackSpeed = 1f;

    private static readonly int WalkState = Animator.StringToHash("Base Layer.Walk");
    private static readonly int AttackState = Animator.StringToHash("Base Layer.Attack");
    private Animator _activeAttackAnimator;
    private AnimatorCullingMode _previousCullingMode;
    private Vector3 _attackLocalPosition;
    private Quaternion _attackLocalRotation;
    private Vector3 _attackLocalScale;
    private bool _isAttacking;
    private float _attackElapsed;
    private float _playbackSpeed;
    private bool _hasPresentationWalkSpeed;
    private float _presentationWalkSpeed;
    private AnimatorUpdateMode _walkUpdateModeBeforePresentation;

    public float AttackProgress => _isAttacking && _attackClip != null
        ? Mathf.Clamp01(_attackElapsed / Mathf.Max(0.01f, _attackClip.length)) : 0f;

    private ChaserMonster _chaser;
    private GameFlow _gameFlow;

    private void Awake()
    {
        _chaser = GetComponent<ChaserMonster>();
        if (_animator == null) _animator = GetComponentInChildren<Animator>(true);
        if (_animator == null) return;

        _animator.applyRootMotion = false;
        _animator.speed = 0f;
    }

    private void Start()
    {
        _gameFlow = FindAnyObjectByType<GameFlow>();
    }

    private void Update()
    {
        if (_isAttacking)
        {
            if (_activeAttackAnimator != null && _attackClip != null)
            {
                _attackElapsed = Mathf.Min(_attackClip.length,
                    _attackElapsed + Time.unscaledDeltaTime * Mathf.Max(0.01f, _attackPlaybackSpeed));
                SampleAttack();
            }
            return;
        }
        if (_animator == null) return;
        if (_hasPresentationWalkSpeed)
        {
            ApplyPresentationWalkSpeed();
            return;
        }

        bool isPlaying = _gameFlow != null &&
            _gameFlow.CurrentState == GameState.Playing && !_chaser.HasCaught;

        if (!isPlaying)
        {
            _playbackSpeed = 0f;
            _animator.speed = 0f;
            return;
        }

        float speed = Mathf.Max(0f, _chaser.CurrentSpeed);
        float target = speed > 0.001f
            ? Mathf.Max(_minWalkPlaybackSpeed, speed / Mathf.Max(0.01f, _referenceSpeed))
            : 0f;
        // 停止からの再開や速度変化を補間する。完全に停止しているときは歩行させない。
        float blend = _speedBlendTime <= 0f
            ? 1f : 1f - Mathf.Exp(-Time.deltaTime / _speedBlendTime);
        _playbackSpeed = Mathf.Lerp(_playbackSpeed, target, blend);
        if (target == 0f && _playbackSpeed < 0.001f) _playbackSpeed = 0f;
        _animator.speed = _playbackSpeed;
    }

    /// <summary>勝敗確定後も演出上の移動速度に合わせてWalkを再生する。</summary>
    public void SetPresentationWalkSpeed(float speed)
    {
        if (_isAttacking || _animator == null) return;
        if (!_hasPresentationWalkSpeed)
        {
            _walkUpdateModeBeforePresentation = _animator.updateMode;
            _animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            _hasPresentationWalkSpeed = true;
        }
        _presentationWalkSpeed = Mathf.Max(0f, speed);
        ApplyPresentationWalkSpeed();
    }

    private void ApplyPresentationWalkSpeed()
    {
        _playbackSpeed = _presentationWalkSpeed > 0.001f
            ? Mathf.Max(_minWalkPlaybackSpeed, _presentationWalkSpeed / Mathf.Max(0.01f, _referenceSpeed))
            : 0f;
        _animator.speed = _playbackSpeed;
    }

    public void ClearPresentationWalkSpeed()
    {
        if (!_hasPresentationWalkSpeed) return;
        _hasPresentationWalkSpeed = false;
        _presentationWalkSpeed = 0f;
        _playbackSpeed = 0f;
        if (_animator == null) return;
        _animator.updateMode = _walkUpdateModeBeforePresentation;
        _animator.speed = 0f;
    }

    /// <summary>歩行停止の制御から独立して、一度だけ攻撃を再生する。</summary>
    public bool TryPlayAttack()
    {
        if (_isAttacking) return true;
        ClearPresentationWalkSpeed();
        if (_animator == null || _attackClip == null || _attackClip.length <= 0f) return false;
        Animator animator = _attackAnimator != null ? _attackAnimator : _animator;
        if (animator.runtimeAnimatorController == null) return false;
        bool separate = animator != _animator;
        if (separate)
        {
            animator.gameObject.SetActive(true);
            _animator.gameObject.SetActive(false);
        }
        if (!animator.isActiveAndEnabled || !animator.HasState(0, AttackState))
        {
            if (separate)
            {
                animator.gameObject.SetActive(false);
                _animator.gameObject.SetActive(true);
            }
            return false;
        }

        _activeAttackAnimator = animator;
        _previousCullingMode = animator.cullingMode;
        _attackLocalPosition = animator.transform.localPosition;
        _attackLocalRotation = animator.transform.localRotation;
        _attackLocalScale = animator.transform.localScale;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.speed = 0f;
        _attackElapsed = 0f;
        _isAttacking = true;
        SampleAttack();
        return true;
    }

    private void SampleAttack()
    {
        Animator animator = _activeAttackAnimator;
        if (animator == null || !animator.isActiveAndEnabled) return;
        // ループするインポート設定でも最終姿勢を保持し、攻撃の親モデルは動かさない。
        animator.Play(AttackState, 0, Mathf.Min(AttackProgress, 0.9999f));
        animator.Update(0f);
        animator.transform.SetLocalPositionAndRotation(_attackLocalPosition, _attackLocalRotation);
        animator.transform.localScale = _attackLocalScale;
    }

    public void ResetAttack()
    {
        if (!_isAttacking) return;
        _isAttacking = false;
        _attackElapsed = 0f;
        if (_activeAttackAnimator != null)
        {
            Animator animator = _activeAttackAnimator;
            animator.cullingMode = _previousCullingMode;
            animator.speed = 0f;
            if (animator.isActiveAndEnabled)
            {
                animator.Rebind();
                animator.Update(0f);
            }
            animator.transform.SetLocalPositionAndRotation(_attackLocalPosition, _attackLocalRotation);
            animator.transform.localScale = _attackLocalScale;
            if (animator != _animator) animator.gameObject.SetActive(false);
        }
        _activeAttackAnimator = null;
        _playbackSpeed = 0f;
        if (_animator == null) return;
        _animator.gameObject.SetActive(true);
        _animator.speed = 0f;
        if (_animator.isActiveAndEnabled && _animator.HasState(0, WalkState))
        {
            _animator.Play(WalkState, 0, 0f);
            _animator.Update(0f);
        }
    }

    private void OnDisable()
    {
        ClearPresentationWalkSpeed();
        ResetAttack();
        _playbackSpeed = 0f;
        if (_animator != null) _animator.speed = 0f;
    }
}
