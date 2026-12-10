using UnityEngine;

/// <summary>追跡の状態と速度を見た目の歩行アニメーションに反映する。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ChaserMonster))]
public class ChaserAnimation : MonoBehaviour
{
    [SerializeField] private Animator _animator;
    [Tooltip("通常の再生速度に対応する追跡速度（m/秒）")]
    [SerializeField, Min(0.01f)] private float _referenceSpeed = 3f;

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

        _animator.speed = isPlaying
            ? Mathf.Max(0f, _chaser.CurrentSpeed) / Mathf.Max(0.01f, _referenceSpeed)
            : 0f;
    }

    private void OnDisable()
    {
        if (_animator != null) _animator.speed = 0f;
    }
}
