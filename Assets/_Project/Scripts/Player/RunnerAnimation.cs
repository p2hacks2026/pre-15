using UnityEngine;

/// <summary>列とゲームの状態を主人公の見た目に反映する。移動や通信は行わない。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RunnerMember))]
public sealed class RunnerAnimation : MonoBehaviour
{
    private static readonly int IsRunningId = Animator.StringToHash("IsRunning");

    [SerializeField] private Animator _animator;

    private RunnerTrain _train;
    private GameFlow _gameFlow;
    private bool _isConfigured;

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
        if (_isConfigured) _animator.SetBool(IsRunningId, false);
        else Debug.LogWarning("[主人公] Animator に Bool の IsRunning がありません。", this);
    }

    private void Start()
    {
        _gameFlow = FindAnyObjectByType<GameFlow>();
    }

    private void Update()
    {
        if (!_isConfigured || _animator == null) return;

        // ゲストも既存の同期済み停止状態とゲーム状態を使う。
        bool isRunning = _gameFlow != null && _gameFlow.CurrentState == GameState.Playing &&
            _train != null && !_train.IsStopped && !_train.IsAtEnd && _train.Speed > 0f;
        _animator.SetBool(IsRunningId, isRunning);
    }

    private void OnDisable()
    {
        if (_isConfigured && _animator != null) _animator.SetBool(IsRunningId, false);
    }
}
