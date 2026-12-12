using UnityEngine;

/// <summary>列とゲームの状態を主人公の見た目に反映する。移動や通信は行わない。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RunnerMember))]
public sealed class RunnerAnimation : MonoBehaviour
{
    private static readonly int IsRunningId = Animator.StringToHash("IsRunning");

    [SerializeField] private Animator _animator;
    [SerializeField] private AnimationClip _baseRunClip;
    [SerializeField] private AnimationClip[] _runMotions = new AnimationClip[UserSettingsStore.RunMotionCount];

    private AnimatorOverrideController _motionController;
    private int _runMotionIndex = -1;

    private RunnerTrain _train;
    private GameFlow _gameFlow;
    private bool _isConfigured;
    private bool _isPresentationRunning;

    private void Awake()
    {
        _train = GetComponentInParent<RunnerTrain>();
        if (_animator == null) _animator = GetComponentInChildren<Animator>(true);
        if (_animator == null || _animator.runtimeAnimatorController == null) return;

        _animator.applyRootMotion = false;
        foreach (AnimatorControllerParameter parameter in _animator.parameters)
        {
            if (parameter.nameHash == IsRunningId && parameter.type == AnimatorControllerParameterType.Bool)
            {
                _isConfigured = true;
                break;
            }
        }
        if (_isConfigured)
        {
            SetRunMotion(0);
            _animator.SetBool(IsRunningId, false);
        }
        else Debug.LogWarning("[主人公] Animator に Bool の IsRunning がありません。", this);
    }

    /// <summary>このキャラクターの走行クリップだけを変更し、待機や移動は従来どおりにする。</summary>
    public void SetRunMotion(int index)
    {
        if (!_isConfigured || _animator == null || index == _runMotionIndex ||
            index < 0 || index >= UserSettingsStore.RunMotionCount) return;
        // Apply前や従来の検証Prefabでは元のAnimatorを使い続ける。
        if (_baseRunClip == null || _runMotions == null ||
            _runMotions.Length != UserSettingsStore.RunMotionCount || _runMotions[index] == null) return;
        if (_motionController == null)
        {
            RuntimeAnimatorController original = _animator.runtimeAnimatorController;
            if (original == null || System.Array.IndexOf(original.animationClips, _baseRunClip) < 0) return;
            _motionController = new AnimatorOverrideController(original);
            _motionController[_baseRunClip] = _runMotions[index];
            _animator.runtimeAnimatorController = _motionController;
        }
        else _motionController[_baseRunClip] = _runMotions[index];
        _runMotionIndex = index;
    }

    private void OnDestroy()
    {
        if (_motionController == null) return;
        if (_animator != null && _animator.runtimeAnimatorController == _motionController)
            _animator.runtimeAnimatorController = _motionController.runtimeAnimatorController;
        Destroy(_motionController);
    }

    private void Start()
    {
        _gameFlow = FindAnyObjectByType<GameFlow>();
    }

    private void Update()
    {
        if (!_isConfigured || _animator == null) return;

        // ゲストも既存の同期済み停止状態とゲーム状態を使う。
        bool isRunning = _isPresentationRunning ||
            (_gameFlow != null && _gameFlow.CurrentState == GameState.Playing &&
            _train != null && !_train.IsStopped && !_train.IsAtEnd && _train.Speed > 0f);
        _animator.SetBool(IsRunningId, isRunning);
    }

    /// <summary>脱出の見た目だけに走行モーションを継続する。</summary>
    public void SetPresentationRunning(bool enabled)
    {
        _isPresentationRunning = enabled;
        if (_isConfigured && _animator != null) _animator.SetBool(IsRunningId, enabled);
    }

    private void OnDisable()
    {
        SetPresentationRunning(false);
    }
}
