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

    private float _playbackSpeed;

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
        if (_animator == null) return;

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

    private void OnDisable()
    {
        _playbackSpeed = 0f;
        if (_animator != null) _animator.speed = 0f;
    }
}
