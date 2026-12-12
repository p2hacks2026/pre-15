using System;
using UnityEngine;

/// <summary>
/// 捕獲までの猶予と表示位置を分けて管理する。
/// 基準速度は経過時間に応じて変化し、停止中は実時間で猶予を消費する。
/// </summary>
// 列・カメラの通常のLateUpdate後に表示位置を合わせる。
[DefaultExecutionOrder(100)]
public class ChaserMonster : MonoBehaviour
{
    private const float ScreenSpeedRatio = 0.8f;

    [Header("参照")]
    [Tooltip("列（空ならシーンから探す）")]
    [SerializeField] private RunnerTrain _train;
    [Tooltip("表示範囲を計算するカメラ（空ならMain Camera）")]
    [SerializeField] private Camera _viewCamera;

    [Header("到達時間")]
    [Tooltip("開始時の捕獲までの猶予（秒）")]
    [SerializeField, Min(0.01f)] private float _initialArrivalTime = 5f;
    [Tooltip("停止してから捕獲までの最大猶予（秒）")]
    [SerializeField, Min(0.01f)] private float _maxArrivalTime = 25f;
    [Tooltip("画面内に出現してから捕獲までの猶予（秒）")]
    [SerializeField, Min(0.01f)] private float _screenArrivalTime = 15f;
    [Tooltip("移動中の速度差による猶予の増減倍率")]
    [SerializeField, Min(0f)] private float _movingTimeMultiplier = 3f;

    [Header("制限時間")]
    [Tooltip("制限時間（秒）。この時間で最低速度から最高速度まで上がり、過ぎたら最高速度のまま")]
    [SerializeField, Min(1f)] private float _timeLimit = 120f;

    [Header("基準速度")]
    [Tooltip("開始時の速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _minSpeed = 3.0f;
    [Tooltip("制限時間に達したときの速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _maxSpeed = 5.0f;

    [Header("表示位置")]
    [Tooltip("モデル先端から最後尾の中心までの捕獲時の余白（m）")]
    [SerializeField, Min(0f)] private float _catchDistance = 1.2f;
    [Tooltip("画面端に置く際の余白（m）")]
    [SerializeField, Min(0f)] private float _screenMargin = 0.01f;
    [Tooltip("画面外で接近速度を滑らかに切り替える時間（秒）")]
    [SerializeField, Min(0.01f)] private float _entryTransitionTime = 1f;
    [Tooltip("画面内で捕獲に向けて徐々に加速する強さ。0は等速")]
    [SerializeField, Range(0f, 0.5f)] private float _approachAcceleration = 0.15f;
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
    private Renderer[] _renderers;
    private Bounds _modelBounds;
    private readonly Plane[] _frustumPlanes = new Plane[6];
    private bool _hasPresentationPose;
    private Vector3 _presentationPosition;
    private Quaternion _presentationRotation;
    private Quaternion _rotationBeforePresentation;
    private bool _hasPendingChaseStep;
    private float _previousArrivalTime;
    private float _stepTrainSpeed;
    private float _stepDeltaTime;
    private int _lastRosterCount;
    private Vector3 _rosterTransitionFrom;
    private float _rosterTransitionStart = -1f;
    private const float RosterTransitionSeconds = 0.6f;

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

    /// <summary>今すぐ停止した場合の捕獲までの猶予（秒）。</summary>
    public float RemainingArrivalTime { get; private set; }
    public float MaxArrivalTime => Mathf.Max(0.01f, _maxArrivalTime);
    private float ScreenArrivalTime => Mathf.Clamp(_screenArrivalTime, 0.01f, MaxArrivalTime);
    public bool IsOutsideScreen => RemainingArrivalTime >= ScreenArrivalTime;
    private Vector3 BackDirection => _backDirection.sqrMagnitude > 0.0001f
        ? _backDirection.normalized : Vector3.left;

    private void OnValidate()
    {
        _maxArrivalTime = Mathf.Max(0.01f, _maxArrivalTime);
        _screenArrivalTime = Mathf.Clamp(_screenArrivalTime, 0.01f, _maxArrivalTime);
        _initialArrivalTime = Mathf.Clamp(_initialArrivalTime, 0.01f, _screenArrivalTime);
        _maxSpeed = Mathf.Max(_minSpeed, _maxSpeed);
    }

    private void Start()
    {
        if (_viewCamera == null) _viewCamera = Camera.main;
        _renderers = GetComponentsInChildren<Renderer>(true);
        ResetChaseState();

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
        if (_gameFlow != null && _gameFlow.CurrentState != GameState.Playing)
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
        if (dt <= 0f) return;
        _previousArrivalTime = RemainingArrivalTime;
        _stepTrainSpeed = _train.IsStopped || _train.IsAtEnd ? 0f : _train.Speed;
        _stepDeltaTime = dt;
        ElapsedTime += dt;
        UpdateArrivalTime(dt, _stepTrainSpeed);
        _hasPendingChaseStep = true;
    }

    private float CalculateBaseSpeed()
    {
        return Mathf.Lerp(_minSpeed, Mathf.Max(_minSpeed, _maxSpeed),
            Mathf.Clamp01(ElapsedTime / Mathf.Max(1f, _timeLimit)));
    }

    private void UpdateArrivalTime(float deltaTime, float trainSpeed)
    {
        float rate;
        if (trainSpeed <= 0f)
        {
            // 停止中は基準速度や表示距離に依存せず、毎秒1秒ずつ猶予を消費する。
            rate = -1f;
        }
        else
        {
            float baseSpeed = CalculateBaseSpeed();
            rate = (trainSpeed - baseSpeed) / Mathf.Max(0.01f, baseSpeed) * _movingTimeMultiplier;
            // 画面外では移動中に猶予を消費しない。
            if (IsOutsideScreen) rate = Mathf.Max(0f, rate);
        }
        RemainingArrivalTime = Mathf.Clamp(RemainingArrivalTime + rate * deltaTime, 0f, MaxArrivalTime);
    }

    private void LateUpdate()
    {
        ApplyPosition();
        if (!_hasPendingChaseStep) return;
        _hasPendingChaseStep = false;
        if (_stopped || (_isNetworkControlled && !_hasHostSimulation)) return;
        LogStatus();
        if (RemainingArrivalTime <= 0f && !HasCaught) Catch();
    }

    // モデル境界を取得する。Rendererの参照配列は毎フレーム生成しない。
    private void UpdateModelBounds()
    {
        if (_renderers == null) _renderers = GetComponentsInChildren<Renderer>(true);
        bool hasBounds = false;
        foreach (Renderer item in _renderers)
        {
            if (item == null || !item.enabled || !item.gameObject.activeInHierarchy) continue;
            if (!hasBounds)
            {
                _modelBounds = item.bounds;
                hasBounds = true;
            }
            else _modelBounds.Encapsulate(item.bounds);
        }
        if (!hasBounds) _modelBounds = new Bounds(transform.position, Vector3.zero);
    }

    private float CalculateCatchGap()
    {
        Vector3 forward = -BackDirection;
        Vector3 extent = _modelBounds.extents;
        float front = Vector3.Dot(_modelBounds.center - transform.position, forward) +
            Mathf.Abs(forward.x) * extent.x + Mathf.Abs(forward.y) * extent.y + Mathf.Abs(forward.z) * extent.z;
        return Mathf.Max(0f, front + _catchDistance);
    }

    private float CalculateScreenEdgeGap()
    {
        float catchGap = CalculateCatchGap();
        if (_viewCamera == null) _viewCamera = Camera.main;
        // カメラなしの旧検証シーンでも追跡を継続する。
        if (_viewCamera == null) return catchGap + 20f;

        Transform tail = _train.Order[_train.Order.Count - 1].transform;
        Vector3 centerAtTail = tail.position + (_modelBounds.center - transform.position);
        Vector3 back = BackDirection;
        Vector3 extent = _modelBounds.extents;
        GeometryUtility.CalculateFrustumPlanes(_viewCamera, _frustumPlanes);
        float leftDot = Vector3.Dot(_frustumPlanes[0].normal, back);
        float rightDot = Vector3.Dot(_frustumPlanes[1].normal, back);
        Plane plane = leftDot < rightDot ? _frustumPlanes[0] : _frustumPlanes[1];
        float slope = Mathf.Min(leftDot, rightDot);
        if (slope >= -0.0001f) return catchGap + 20f;
        Vector3 normal = plane.normal;
        float radius = Mathf.Abs(normal.x) * extent.x + Mathf.Abs(normal.y) * extent.y +
            Mathf.Abs(normal.z) * extent.z;
        // モデル境界の全体が画面外になる距離を求める。
        float edgeGap = (plane.GetDistanceToPoint(centerAtTail) + radius) / -slope;
        return Mathf.Max(catchGap, edgeGap + _screenMargin);
    }

    private float CalculateDisplayGap(float arrivalTime, float catchGap, float edgeGap)
    {
        float duration = ScreenArrivalTime;
        float span = Mathf.Max(0f, edgeGap - catchGap);
        float acceleration = Mathf.Clamp(_approachAcceleration, 0f, 0.5f);
        if (arrivalTime <= duration)
        {
            // 画面内では減速せず、捕獲に向けて緩やかに加速する。
            // 両端の位置は従来と同じため、出現・捕獲時刻は変わらない。
            float t = Mathf.Clamp01(arrivalTime / duration);
            return catchGap + span * (t + acceleration * t * (1f - t));
        }

        // 画面外の短い区間で、等速移動から画面内への接近速度に連続的につなぐ。
        // 区間より外側では相対距離を固定して待機する。
        float transition = Mathf.Max(0.01f, _entryTransitionTime);
        float u = Mathf.Clamp01((arrivalTime - duration) / transition);
        float entrySpeed = span / duration * (1f - acceleration);
        return edgeGap + entrySpeed * transition * (u - 0.5f * u * u);
    }

    // 表示距離は猶予に対して単調増加するため、距離制限を猶予へ逆変換できる。
    private float FindArrivalTimeForGap(float targetGap, float catchGap, float edgeGap, bool roundUp)
    {
        float low = 0f;
        float high = MaxArrivalTime;
        for (int i = 0; i < 24; i++)
        {
            float mid = (low + high) * 0.5f;
            if (CalculateDisplayGap(mid, catchGap, edgeGap) < targetGap)
                low = mid;
            else
                high = mid;
        }
        return roundUp ? high : low;
    }

    private void LimitScreenChase(float catchGap, float edgeGap, float previousGap)
    {
        // 画面外同士の移動は従来どおり。画面内へ入るフレームも制限する。
        if (_previousArrivalTime >= ScreenArrivalTime && RemainingArrivalTime >= ScreenArrivalTime)
            return;

        float maxSpeed = Mathf.Max(0f, _train.Speed) * ScreenSpeedRatio;
        float desiredGap = CalculateDisplayGap(RemainingArrivalTime, catchGap, edgeGap);
        float minimumGap = previousGap - maxSpeed * _stepDeltaTime;
        if (_stepTrainSpeed > 0f)
        {
            // 画面端までの間は走行速度との差だけ離れる。
            // 画面外に出た後は従来の等速追跡に戻る。
            minimumGap = Mathf.Min(edgeGap,
                previousGap + (_stepTrainSpeed - maxSpeed) * _stepDeltaTime);
        }

        if (desiredGap < minimumGap)
        {
            RemainingArrivalTime = FindArrivalTimeForGap(minimumGap, catchGap, edgeGap, true);
        }
        else if (_stepTrainSpeed > 0f)
        {
            // 猶予の増加が急すぎて化け物が後退することも防ぐ。
            float maximumGap = previousGap + _stepTrainSpeed * _stepDeltaTime;
            if (desiredGap > maximumGap)
                RemainingArrivalTime = FindArrivalTimeForGap(maximumGap, catchGap, edgeGap, false);
        }
    }

    private void ApplyPosition()
    {
        // 攻撃で右手が拡大してもモデル境界による追跡位置の補正を行わない。
        if (_hasPresentationPose)
        {
            transform.SetPositionAndRotation(_presentationPosition, _presentationRotation);
            return;
        }
        if (_train == null || _train.Order.Count == 0) return;
        RunnerMember tail = _train.Order[_train.Order.Count - 1];
        if (tail == null) return;
        int count = _train.Order.Count;
        if (_lastRosterCount > count && count >= 2 && !_stopped && !HasCaught &&
            _gameFlow != null && _gameFlow.CurrentState == GameState.Playing)
            PreservePositionAfterRosterChange(transform.position);
        _lastRosterCount = count;
        UpdateModelBounds();
        float catchGap = CalculateCatchGap();
        float edgeGap = CalculateScreenEdgeGap();
        if (_hasPendingChaseStep && _stepDeltaTime > 0f)
        {
            // 画面幅変更による位置調整を歩行速度に含めない。
            float previousGap = CalculateDisplayGap(_previousArrivalTime, catchGap, edgeGap);
            LimitScreenChase(catchGap, edgeGap, previousGap);
            Gap = CalculateDisplayGap(RemainingArrivalTime, catchGap, edgeGap);
            CurrentSpeed = Mathf.Max(0f, _stepTrainSpeed - (Gap - previousGap) / _stepDeltaTime);
        }
        else
        {
            Gap = CalculateDisplayGap(RemainingArrivalTime, catchGap, edgeGap);
        }
        Vector3 target = tail.transform.position + BackDirection * Gap;
        if (_rosterTransitionStart >= 0f && !HasCaught && !_stopped)
        {
            float t = Mathf.Clamp01((Time.time - _rosterTransitionStart) / RosterTransitionSeconds);
            // 捕獲猶予は変更せず、隊列短縮による表示位置の飛びだけを滑らかにする。
            transform.position = Vector3.Lerp(_rosterTransitionFrom, target, Mathf.SmoothStep(0f, 1f, t));
            if (t >= 1f) _rosterTransitionStart = -1f;
        }
        else transform.position = target;
    }

    internal void PreservePositionAfterRosterChange(Vector3 previousPosition)
    {
        _rosterTransitionFrom = previousPosition;
        _rosterTransitionStart = Time.time;
    }

    public void SetPresentationPose(Vector3 position, Quaternion rotation)
    {
        if (!_hasPresentationPose) _rotationBeforePresentation = transform.rotation;
        _hasPresentationPose = true;
        _presentationPosition = position;
        _presentationRotation = rotation;
        _hasPendingChaseStep = false;
        transform.SetPositionAndRotation(position, rotation);
    }

    public void ClearPresentationPose()
    {
        if (!_hasPresentationPose) return;
        _hasPresentationPose = false;
        transform.rotation = _rotationBeforePresentation;
        ApplyPosition();
    }

    public void SetNetworkControlled(bool enabled)
    {
        _isNetworkControlled = enabled;
        _hasHostSimulation = false;
    }

    public void SetHostSimulation(bool enabled)
    {
        _hasHostSimulation = _isNetworkControlled && enabled;
        if (!_hasHostSimulation)
        {
            _hasPendingChaseStep = false;
            CurrentSpeed = 0f;
        }
    }

    /// <summary>ゲストはホストの猶予を反映し、自端末の画面範囲に合わせて表示する。</summary>
    public void ApplyRemoteState(float gap, float elapsedTime, float speed, bool caught, float remainingArrivalTime = 0f)
    {
        if (!_isNetworkControlled || _hasHostSimulation) return;
        Gap = gap;
        ElapsedTime = elapsedTime;
        CurrentSpeed = speed;
        HasCaught = caught;
        RemainingArrivalTime = caught ? 0f : Mathf.Clamp(remainingArrivalTime, 0f, MaxArrivalTime);
        ApplyPosition();
    }

    public void ResetRound()
    {
        if (!_isNetworkControlled) return;
        ResetChaseState();
        ApplyPosition();
    }

    private void ResetChaseState()
    {
        if (_hasPresentationPose) transform.rotation = _rotationBeforePresentation;
        _hasPresentationPose = false;
        RemainingArrivalTime = Mathf.Clamp(_initialArrivalTime, 0.01f, ScreenArrivalTime);
        Gap = 0f;
        CurrentSpeed = 0f;
        ElapsedTime = 0f;
        _hasPendingChaseStep = false;
        _lastRosterCount = 0;
        _rosterTransitionStart = -1f;
        HasCaught = false;
        _stopped = false;
        _nextLogTime = 0f;
        _warnedNoTrain = false;
    }

    /// <summary>追いついたので、知らせて失敗にする。</summary>
    private void Catch()
    {
        HasCaught = true;
        CurrentSpeed = 0f;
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
        _hasPendingChaseStep = false;
        CurrentSpeed = 0f;
    }

    private void LogStatus()
    {
        if (Time.time < _nextLogTime)
        {
            return;
        }

        _nextLogTime = Time.time + _logInterval;
        Debug.Log($"[化け物] 到達まで {RemainingArrivalTime:F1}/{MaxArrivalTime:F1}秒 / 基準速度 {CalculateBaseSpeed():F1}m/s / 表示速度 {CurrentSpeed:F1}m/s / 差 {Gap:F1}m / {(IsOutsideScreen ? "画面外" : "画面内")}");
    }
}
