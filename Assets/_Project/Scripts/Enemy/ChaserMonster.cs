using System;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 制限時間に合わせて迫り、追いつくとプレイヤーを死亡させる化け物（NavMeshAgent を使用）。
/// 速さは最低速度から最高速度へ制限時間をかけて直線的に上がる。判定だけを持ち、見た目や表示は持たない。
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
public class ChaserMonster : MonoBehaviour
{
    // 追う相手を探し直す間隔（秒）
    private const float TargetSearchInterval = 0.2f;

    [Header("制限時間")]
    [Tooltip("制限時間（秒）。この時間で最低速度から最高速度まで上がり、過ぎたら最高速度のまま")]
    [SerializeField, Min(1f)] private float _timeLimit = 120f;

    [Header("速さ")]
    [Tooltip("開始時の速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _minSpeed = 3.0f;
    [Tooltip("制限時間に達したときの速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _maxSpeed = 6.5f;

    [Header("追いつく")]
    [Tooltip("この距離（m）まで近づいたら追いついたとする")]
    [SerializeField, Min(0f)] private float _catchDistance = 1.2f;
    [Tooltip("追いついたときに与えるダメージ（最大体力以上にする）")]
    [SerializeField, Min(1)] private int _lethalDamage = 9999;

    [Header("確認用")]
    [Tooltip("Consoleに残り時間などを出す間隔（秒）")]
    [SerializeField, Min(0.1f)] private float _logInterval = 1f;

    private NavMeshAgent _agent;
    private GameFlow _gameFlow;
    private PlayerHealth _target;
    private float _nextSearchTime;
    private float _nextLogTime;

    /// <summary>追いついた瞬間に1回だけ呼ばれる。</summary>
    public event Action Caught;

    /// <summary>開始からの経過時間（秒）。</summary>
    public float ElapsedTime { get; private set; }

    /// <summary>制限時間までの残り（秒）。0未満にならない。</summary>
    public float RemainingTime => Mathf.Max(0f, _timeLimit - ElapsedTime);

    /// <summary>今の速さ（m/秒）。</summary>
    public float CurrentSpeed { get; private set; }

    /// <summary>追っている相手までの水平距離（m）。相手がいないときは無限大。</summary>
    public float DistanceToTarget { get; private set; } = Mathf.Infinity;

    /// <summary>追いついたか。</summary>
    public bool HasCaught { get; private set; }

    private void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();

        // 速さがそのまま出るように、加速・減速をなくす
        _agent.acceleration = 1000f;
        _agent.angularSpeed = 720f;
        _agent.stoppingDistance = 0f;
        _agent.autoBraking = false;
    }

    private void Start()
    {
        _gameFlow = FindAnyObjectByType<GameFlow>();
        if (_gameFlow != null)
        {
            _gameFlow.Finished += HandleFinished;
        }
        else
        {
            Debug.LogWarning("[化け物] シーンに GameFlow がないため、ゲーム終了で止まりません。", this);
        }

        CurrentSpeed = _minSpeed;
        _agent.speed = CurrentSpeed;
    }

    private void OnDestroy()
    {
        if (_gameFlow != null)
        {
            _gameFlow.Finished -= HandleFinished;
        }
    }

    private void Update()
    {
        if (HasCaught)
        {
            return;
        }

        ElapsedTime += Time.deltaTime;

        // 速さ: 最低 → 最高へ直線的に上がる（近づいても遅くならない）
        CurrentSpeed = Mathf.Lerp(_minSpeed, _maxSpeed, Mathf.Clamp01(ElapsedTime / _timeLimit));
        _agent.speed = CurrentSpeed;

        if (Time.time >= _nextSearchTime)
        {
            _nextSearchTime = Time.time + TargetSearchInterval;
            _target = FindNearestAlivePlayer();
        }

        if (_target == null)
        {
            DistanceToTarget = Mathf.Infinity;
            return;
        }

        _agent.SetDestination(_target.transform.position);

        Vector3 offset = _target.transform.position - transform.position;
        offset.y = 0f;
        DistanceToTarget = offset.magnitude;

        LogStatus();

        if (DistanceToTarget <= _catchDistance)
        {
            Catch();
        }
    }

    /// <summary>生きているプレイヤーのうち、いちばん近いものを返す（いなければ null）。</summary>
    private PlayerHealth FindNearestAlivePlayer()
    {
        PlayerHealth nearest = null;
        float nearestSqr = Mathf.Infinity;

        foreach (PlayerHealth player in FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None))
        {
            if (player.IsDead)
            {
                continue;
            }

            float sqr = (player.transform.position - transform.position).sqrMagnitude;
            if (sqr < nearestSqr)
            {
                nearestSqr = sqr;
                nearest = player;
            }
        }

        return nearest;
    }

    /// <summary>追いついたので、相手を死亡させて知らせる。</summary>
    private void Catch()
    {
        HasCaught = true;
        _agent.isStopped = true;

        Debug.Log($"[化け物] 追いつきました（経過 {ElapsedTime:F1}秒 / 制限時間 {_timeLimit:F0}秒）");

        _target.TakeDamage(_lethalDamage);
        Caught?.Invoke();
    }

    /// <summary>ゲームが終わったら、その場で止まる。</summary>
    private void HandleFinished(GameState result)
    {
        _agent.isStopped = true;
        enabled = false;
    }

    private void LogStatus()
    {
        if (Time.time < _nextLogTime)
        {
            return;
        }

        _nextLogTime = Time.time + _logInterval;
        Debug.Log($"[化け物] 残り {RemainingTime:F1}秒 / 速さ {CurrentSpeed:F1}m/s / 距離 {DistanceToTarget:F1}m");
    }
}
