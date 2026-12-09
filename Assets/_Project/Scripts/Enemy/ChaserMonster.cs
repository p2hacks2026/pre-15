using System;
using UnityEngine;

/// <summary>
/// 制限時間に合わせて迫る化け物。位置ではなく「最後尾との差（m）」の数値で動かし、
/// 差が追いつく距離以下になったら失敗にする。プレイヤー・カメラ・ステージには触らない。
/// 速さは最低速度から最高速度へ制限時間をかけて直線的に上がる。
/// </summary>
public class ChaserMonster : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("列（空ならシーンから探す）")]
    [SerializeField] private RunnerTrain _train;

    [Header("制限時間")]
    [Tooltip("制限時間（秒）。この時間で最低速度から最高速度まで上がり、過ぎたら最高速度のまま")]
    [SerializeField, Min(1f)] private float _timeLimit = 120f;

    [Header("速さ")]
    [Tooltip("開始時の速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _minSpeed = 3.0f;
    [Tooltip("制限時間に達したときの速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _maxSpeed = 5.0f;

    [Header("最後尾との差")]
    [Tooltip("開始時の最後尾との差（m）")]
    [SerializeField, Min(0f)] private float _startGap = 10f;
    [Tooltip("差の上限（m）。これ以上は離れない")]
    [SerializeField, Min(0f)] private float _maxGap = 20f;
    [Tooltip("この差（m）以下になったら追いついたとする")]
    [SerializeField, Min(0f)] private float _catchDistance = 1.2f;
    [Tooltip("最後尾から見て化け物を置く向き（列の進行方向の反対）")]
    [SerializeField] private Vector3 _backDirection = Vector3.left;

    [Header("確認用")]
    [Tooltip("Consoleに残り時間などを出す間隔（秒）")]
    [SerializeField, Min(0.1f)] private float _logInterval = 1f;

    private GameFlow _gameFlow;
    private float _nextLogTime;
    private bool _stopped;
    private bool _warnedNoTrain;
    private bool _isNetworkControlled;
    private bool _hasHostSimulation;

    /// <summary>追いついた瞬間に1回だけ呼ばれる。</summary>
    public event Action Caught;

    /// <summary>開始からの経過時間（秒）。</summary>
    public float ElapsedTime { get; private set; }

    /// <summary>制限時間までの残り（秒）。0未満にならない。</summary>
    public float RemainingTime => Mathf.Max(0f, _timeLimit - ElapsedTime);

    /// <summary>今の速さ（m/秒）。</summary>
    public float CurrentSpeed { get; private set; }

    /// <summary>最後尾との差（m）。</summary>
    public float Gap { get; private set; }

    /// <summary>追いついたか。</summary>
    public bool HasCaught { get; private set; }

    private void Start()
    {
        Gap = Mathf.Min(_startGap, _maxGap);
        CurrentSpeed = _minSpeed;

        if (_train == null)
        {
            _train = FindAnyObjectByType<RunnerTrain>();
        }

        _gameFlow = FindAnyObjectByType<GameFlow>();
        if (_gameFlow != null)
        {
            _gameFlow.Finished += HandleFinished;
        }
        else
        {
            Debug.LogWarning("[化け物] シーンに GameFlow がないため、失敗にできず、ゲーム終了でも止まりません。", this);
        }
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
        if (HasCaught || _stopped || (_isNetworkControlled && !_hasHostSimulation))
        {
            return;
        }

        // タイトル画面の間は動かない
        if (_gameFlow != null && _gameFlow.CurrentState == GameState.BeforeStart)
        {
            return;
        }

        if (_train == null || _train.Order.Count == 0)
        {
            if (!_warnedNoTrain)
            {
                _warnedNoTrain = true;
                Debug.LogWarning("[化け物] 列（RunnerTrain）がないため動けません。", this);
            }

            return;
        }

        float dt = Time.deltaTime;
        ElapsedTime += dt;

        // 速さ: 最低 → 最高へ直線的に上がる
        CurrentSpeed = Mathf.Lerp(_minSpeed, _maxSpeed, Mathf.Clamp01(ElapsedTime / _timeLimit));

        // 差: 列のほうが速ければ開き、化け物のほうが速ければ縮む（止まっている列の速さは0）
        float trainSpeed = _train.IsStopped ? 0f : _train.Speed;
        Gap = Mathf.Clamp(Gap + (trainSpeed - CurrentSpeed) * dt, 0f, _maxGap);

        // 見た目だけ、最後尾の後ろに差の分だけ置く
        if (!_isNetworkControlled) ApplyPosition();

        LogStatus();

        if (Gap <= _catchDistance)
        {
            Catch();
        }
    }

    private void LateUpdate()
    {
        if (_isNetworkControlled) ApplyPosition();
    }

    private void ApplyPosition()
    {
        if (_train == null || _train.Order.Count == 0) return;
        Transform tail = _train.Order[_train.Order.Count - 1].transform;
        transform.position = tail.position + _backDirection.normalized * Gap;
    }

    public void SetNetworkControlled(bool enabled)
    {
        _isNetworkControlled = enabled;
        _hasHostSimulation = false;
    }

    public void SetHostSimulation(bool enabled)
    {
        _hasHostSimulation = _isNetworkControlled && enabled;
    }

    /// <summary>ゲストはホストが確定した距離を反映するだけ。追いつき判定は行わない。</summary>
    public void ApplyRemoteState(float gap, float elapsedTime, float speed, bool caught)
    {
        if (!_isNetworkControlled || _hasHostSimulation) return;
        Gap = gap;
        ElapsedTime = elapsedTime;
        CurrentSpeed = speed;
        HasCaught = caught;
        ApplyPosition();
    }

    public void ResetRound()
    {
        if (!_isNetworkControlled) return;
        Gap = Mathf.Min(_startGap, _maxGap);
        CurrentSpeed = _minSpeed;
        ElapsedTime = 0f;
        HasCaught = false;
        _stopped = false;
        _nextLogTime = 0f;
        _warnedNoTrain = false;
        ApplyPosition();
    }

    /// <summary>追いついたので、知らせて失敗にする。</summary>
    private void Catch()
    {
        HasCaught = true;
        Debug.Log($"[化け物] 追いつきました（経過 {ElapsedTime:F1}秒 / 制限時間 {_timeLimit:F0}秒）");

        Caught?.Invoke();

        if (_gameFlow != null)
        {
            _gameFlow.Fail();
        }
    }

    /// <summary>ゲームが終わったら、その場で止まる。</summary>
    private void HandleFinished(GameState result)
    {
        _stopped = true;
    }

    private void LogStatus()
    {
        if (Time.time < _nextLogTime)
        {
            return;
        }

        _nextLogTime = Time.time + _logInterval;
        Debug.Log($"[化け物] 残り {RemainingTime:F1}秒 / 速さ {CurrentSpeed:F1}m/s / 差 {Gap:F1}m");
    }
}
