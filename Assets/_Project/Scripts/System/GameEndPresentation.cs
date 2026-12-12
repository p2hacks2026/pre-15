using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>確定済みの勝敗から、各端末の終了演出を一度だけ再生する。</summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)]
public sealed class GameEndPresentation : MonoBehaviour
{
    private enum PresentationPhase
    {
        Idle, SuccessEscape, PrepareAttack, Attack, FadeOut,
        ResultMatte, ResultAnimation, Completed
    }

    [SerializeField] private ChaserMonster _chaser;
    [SerializeField] private ChaserAnimation _chaserAnimation;
    [SerializeField] private ExitPoint _exitPoint;
    [SerializeField] private SideViewCamera _camera;
    [SerializeField] private ResultScreen _result;

    [Header("成功時の脱出と接近")]
    [Tooltip("最後尾のモデルをゴール扉から離す距離（m）")]
    [SerializeField, Min(0f)] private float _playerEscapeDistance = 8f;
    [SerializeField, Min(0.01f)] private float _playerEscapeSeconds = 1f;
    [SerializeField, Min(0.01f)] private float _chaserVisibleApproachSeconds = 2f;
    [SerializeField, Min(0.01f)] private float _chaserEnteredApproachSeconds = 3f;
    [SerializeField, Min(0.01f)] private float _chaserOffscreenSpeed = 6f;
    [Tooltip("プレイヤーが退避中の画面内の怪物の相対速度")]
    [SerializeField, Range(0.05f, 1f)] private float _chaserEscapeSpeedRatio = 0.35f;
    [Tooltip("怪物が攻撃位置までこの距離に近づいたら閉鎖を開始する（m）")]
    [SerializeField, Min(0f)] private float _doorCloseApproachDistance = 3f;

    [Header("攻撃とカメラ")]
    [SerializeField, Min(0f)] private float _attackWait = 0.25f;
    [SerializeField, Range(0.05f, 0.99f)] private float _fadeAtAttackProgress = 0.85f;
    [SerializeField, Min(0.1f)] private float _attackTimeout = 8f;
    [SerializeField] private Vector3 _attackLookOffset = new Vector3(1f, 0.2f, 0f);
    [SerializeField] private Vector3 _attackCameraOffset = new Vector3(1.2f, 0.5f, -8f);
    [SerializeField, Min(0f)] private float _successDoorGap = 1f;

    [Header("暗転とリザルト")]
    [SerializeField, Min(0.01f)] private float _fadeSeconds = 0.2f;
    [SerializeField, Min(0f)] private float _matteSeconds = 0.15f;
    [SerializeField, Min(0.01f)] private float _failureFadeSeconds = 0.75f;
    [SerializeField, Min(0.01f)] private float _successFadeSeconds = 0.12f;
    [SerializeField, Min(0.01f)] private float _successScaleSeconds = 0.42f;
    [SerializeField, Range(0.1f, 1f)] private float _successStartScale = 0.88f;
    [SerializeField, Range(1f, 1.2f)] private float _successPeakScale = 1.055f;

    private PresentationPhase _phase;
    private ulong _roundId;
    private GameState _resultState;
    private float _elapsed;
    private GoalDoorView _closingDoor;
    private Image _fadeImage;
    private GameObject _fadeRoot;
    private Vector3 _cameraStart;
    private Quaternion _rotationStart;
    private Vector3 _cameraTarget;
    private Quaternion _rotationTarget;
    private bool _hasCameraTarget;
    private readonly List<RunnerMember> _escapingMembers = new List<RunnerMember>();
    private readonly Plane[] _approachFrustum = new Plane[6];
    private float _escapeWorldDistance;
    private float _escapeElapsed;
    private bool _isPlayerEscapeComplete;
    private bool _isChaserApproachComplete;
    private bool _hasVisibleApproachStarted;
    private float _approachSlowSeconds;
    private bool _hasDoorClosingStarted;
    private bool _isDoorClosed;
    private float _closingElapsed;
    private Vector3 _approachOrigin;
    private Quaternion _approachRotation;
    private float _approachDistance;
    private float _approachEntryDistance;
    private float _approachTravelled;
    private float _approachVisibleElapsed;
    private float _approachVisibleDuration;

    public bool IsPresenting => _phase != PresentationPhase.Idle && !IsCompleted;
    public bool IsCompleted => _phase == PresentationPhase.Completed;
    public bool IsResultVisible => _phase == PresentationPhase.ResultMatte ||
        _phase == PresentationPhase.ResultAnimation || IsCompleted;
    public float PanelAlpha { get; private set; } = 1f;
    public float PanelScale { get; private set; } = 1f;

    public void Refresh(bool isActive, ulong roundId, RunnerGameSync.Phase phase)
    {
        bool finished = phase == RunnerGameSync.Phase.Cleared || phase == RunnerGameSync.Phase.Failed;
        if (!isActive || !finished)
        {
            if (_phase != PresentationPhase.Idle) ResetPresentation();
            return;
        }
        if (_phase != PresentationPhase.Idle && _roundId == roundId) return;
        ResetPresentation();
        _roundId = roundId;
        Begin(phase == RunnerGameSync.Phase.Cleared ? GameState.Cleared : GameState.Failed);
    }

    private void Begin(GameState result)
    {
        _resultState = result;
        PanelAlpha = 0f;
        PanelScale = result == GameState.Cleared ? _successStartScale : 1f;
        SetFade(0f);
        if (_chaser != null)
            _chaser.SetPresentationPose(_chaser.transform.position, _chaser.transform.rotation);
        if (_camera != null)
            _camera.SetPresentationPose(_camera.transform.position, _camera.transform.rotation);
        _closingDoor = result == GameState.Cleared && _exitPoint != null ? _exitPoint.GoalDoor : null;
        if (_closingDoor != null)
        {
            BeginPlayerEscape();
            BeginChaserApproach();
            Enter(PresentationPhase.SuccessEscape);
        }
        else PrepareAttack();
    }

    private void Enter(PresentationPhase phase)
    {
        _phase = phase;
        _elapsed = 0f;
    }

    private void Update()
    {
        if (!IsPresenting) return;
        float deltaTime = Time.unscaledDeltaTime;
        _elapsed += deltaTime;
        switch (_phase)
        {
            case PresentationPhase.SuccessEscape: UpdateSuccessPresentation(deltaTime); break;
            case PresentationPhase.PrepareAttack: UpdatePrepareAttack(); break;
            case PresentationPhase.Attack: UpdateAttack(deltaTime); break;
            case PresentationPhase.FadeOut: UpdateFade(deltaTime); break;
            case PresentationPhase.ResultMatte:
                if (_elapsed >= _matteSeconds) Enter(PresentationPhase.ResultAnimation);
                break;
            case PresentationPhase.ResultAnimation: UpdateResult(deltaTime); break;
        }
    }

    private void UpdateSuccessPresentation(float deltaTime)
    {
        // 怪物の接近とプレイヤーの退避を同じフレームで進める。
        // 画面進入時の退避残り時間を正しく取るため、先に怪物を更新する。
        if (!_isChaserApproachComplete) UpdateChaserApproach(deltaTime);
        if (!_isPlayerEscapeComplete) UpdatePlayerEscape(deltaTime);

        if (_closingDoor == null) _isDoorClosed = true;
        else if (!_hasDoorClosingStarted && CanBeginDoorClosing()) BeginDoorClosing();
        else if (_hasDoorClosingStarted && !_isDoorClosed) UpdateDoorClosing(deltaTime);

        // 到着だけ、閉鎖だけでは攻撃に移らない。
        if (_isPlayerEscapeComplete && _isChaserApproachComplete && _isDoorClosed)
            PrepareAttack();
    }

    private void BeginPlayerEscape()
    {
        RunnerTrain train = FindAnyObjectByType<RunnerTrain>();
        if (train == null || train.gameObject.scene != gameObject.scene)
        {
            _isPlayerEscapeComplete = true;
            return;
        }

        // 最後尾のモデルの端が扉より十分奥に来る距離を求める。
        float minimumX = float.PositiveInfinity;
        foreach (RunnerMember member in train.Members)
        {
            if (member == null || !member.gameObject.activeInHierarchy) continue;
            _escapingMembers.Add(member);
            Bounds bounds = GetModelBounds(member.gameObject,
                new Bounds(member.transform.position, Vector3.zero));
            minimumX = Mathf.Min(minimumX, bounds.min.x);
        }
        if (_escapingMembers.Count == 0)
        {
            _isPlayerEscapeComplete = true;
            return;
        }
        float doorX = _closingDoor.transform.position.x;
        if (_closingDoor.TryGetCameraBoundary(out Vector3 boundary))
            doorX = Mathf.Max(doorX, boundary.x);
        float clearance = Mathf.Max(0f, _playerEscapeDistance);
        _escapeWorldDistance = Mathf.Max(clearance, doorX + clearance - minimumX);
        foreach (RunnerMember member in _escapingMembers)
        {
            RunnerAnimation animation = member.GetComponent<RunnerAnimation>();
            if (animation != null) animation.SetPresentationRunning(true);
        }
        _escapeElapsed = 0f;
    }

    private void UpdatePlayerEscape(float deltaTime)
    {
        float duration = Mathf.Max(0.01f, _playerEscapeSeconds);
        _escapeElapsed = Mathf.Min(duration, _escapeElapsed + Mathf.Max(0f, deltaTime));
        float progress = Mathf.Clamp01(_escapeElapsed / duration);
        foreach (RunnerMember member in _escapingMembers)
        {
            if (member == null || !member.gameObject.activeInHierarchy) continue;
            // 列のローカルXへ変換する。走行距離・スロット・ステージは移動させない。
            float worldDistance = _escapeWorldDistance * progress;
            float localOffset = member.transform.parent != null
                ? member.transform.parent.InverseTransformVector(Vector3.right * worldDistance).x
                : worldDistance;
            member.SetPresentationOffset(localOffset);
            if (progress >= 1f)
            {
                RunnerAnimation animation = member.GetComponent<RunnerAnimation>();
                if (animation != null) animation.SetPresentationRunning(false);
            }
        }
        if (progress >= 1f) _isPlayerEscapeComplete = true;
    }

    private bool CanBeginDoorClosing()
    {
        if (!_isPlayerEscapeComplete || _closingDoor == null) return false;
        if (_isChaserApproachComplete) return true;
        // 距離が近づくか、閉鎖時間以内に到着する段階から扉を閉じる。
        float remaining = Mathf.Max(0f, _approachDistance - _approachTravelled);
        if (remaining <= Mathf.Max(0f, _doorCloseApproachDistance)) return true;
        return _hasVisibleApproachStarted &&
            _approachVisibleDuration - _approachVisibleElapsed <= _closingDoor.OpenDuration;
    }

    private void BeginDoorClosing()
    {
        if (_closingDoor == null) { _isDoorClosed = true; return; }
        _hasDoorClosingStarted = true;
        _closingElapsed = 0f;
        _closingDoor.BeginClosing();
    }

    private void UpdateDoorClosing(float deltaTime)
    {
        if (_closingDoor == null) { _isDoorClosed = true; return; }
        float duration = Mathf.Max(0.01f, _closingDoor.OpenDuration);
        _closingElapsed = Mathf.Min(duration, _closingElapsed + Mathf.Max(0f, deltaTime));
        float progress = Mathf.Clamp01(_closingElapsed / duration);
        _closingDoor.SetClosingProgress(progress);
        if (progress >= 1f) _isDoorClosed = true;
    }

    private static Bounds GetModelBounds(GameObject model, Bounds fallback)
    {
        bool hasBounds = false;
        Bounds bounds = fallback;
        foreach (Renderer item in model.GetComponentsInChildren<Renderer>())
        {
            if (!item.enabled || !item.gameObject.activeInHierarchy) continue;
            if (!hasBounds) { bounds = item.bounds; hasBounds = true; }
            else bounds.Encapsulate(item.bounds);
        }
        return bounds;
    }

    private Bounds GetChaserBounds()
    {
        return GetModelBounds(_chaser.gameObject,
            new Bounds(_chaser.transform.position + Vector3.up * 2f, Vector3.one));
    }

    private void BeginChaserApproach()
    {
        if (_chaser == null || _closingDoor == null)
        {
            _isChaserApproachComplete = true;
            return;
        }
        _approachOrigin = _chaser.transform.position;
        _approachRotation = _chaser.transform.rotation;
        Bounds bounds = GetChaserBounds();
        float doorX = _closingDoor.transform.position.x;
        _approachDistance = Mathf.Max(0f, doorX - Mathf.Max(0f, _successDoorGap) - bounds.max.x);
        if (_approachDistance <= 0.001f)
        {
            _isChaserApproachComplete = true;
            return;
        }

        _approachTravelled = 0f;
        _approachVisibleElapsed = 0f;
        _approachEntryDistance = 0f;
        // 画面内から始まる場合は退避中も緩やかに進み、退避後に約2秒で到着する。
        float escapeSeconds = _isPlayerEscapeComplete ? 0f : Mathf.Max(0.01f, _playerEscapeSeconds);
        _approachVisibleDuration = Mathf.Max(0.01f, _chaserVisibleApproachSeconds) + escapeSeconds;
        Camera view = _camera != null ? _camera.GetComponent<Camera>() : null;
        if (view != null)
        {
            GeometryUtility.CalculateFrustumPlanes(view, _approachFrustum);
            if (!GeometryUtility.TestPlanesAABB(_approachFrustum, bounds))
            {
                // 画面外からは、進入後の約3秒に退避中の減速も含める。
                _approachVisibleDuration = Mathf.Max(0.01f, _chaserEnteredApproachSeconds);
                if (TryGetEntryDistance(bounds, out float entry) && entry < _approachDistance)
                    _approachEntryDistance = entry;
            }
        }

        // 現在位置を維持したまま、次のフレームから連続して移動する。
    }

    private bool TryGetEntryDistance(Bounds bounds, out float entry)
    {
        entry = 0f;
        float exit = _approachDistance;
        Vector3 extent = bounds.extents;
        // AABBを+Xへ動かしたとき、全カメラ平面と交差する距離区間を求める。
        foreach (Plane plane in _approachFrustum)
        {
            Vector3 normal = plane.normal;
            float radius = Mathf.Abs(normal.x) * extent.x + Mathf.Abs(normal.y) * extent.y +
                Mathf.Abs(normal.z) * extent.z;
            float distance = plane.GetDistanceToPoint(bounds.center) + radius;
            float slope = normal.x;
            if (Mathf.Abs(slope) <= 0.0001f)
            {
                if (distance < 0f) return false;
                continue;
            }
            float crossing = -distance / slope;
            if (slope > 0f) entry = Mathf.Max(entry, crossing);
            else exit = Mathf.Min(exit, crossing);
            if (entry > exit) return false;
        }
        return entry <= _approachDistance && exit >= 0f;
    }

    private void UpdateChaserApproach(float deltaTime)
    {
        if (_chaser == null)
        {
            if (_chaserAnimation != null) _chaserAnimation.ClearPresentationWalkSpeed();
            _isChaserApproachComplete = true;
            return;
        }

        float before = _approachTravelled;
        float remainingTime = Mathf.Max(0f, deltaTime);
        if (_approachTravelled < _approachEntryDistance)
        {
            float speed = Mathf.Max(0.01f, _chaserOffscreenSpeed);
            float distanceToEntry = _approachEntryDistance - _approachTravelled;
            float step = Mathf.Min(distanceToEntry, speed * remainingTime);
            _approachTravelled += step;
            remainingTime = Mathf.Max(0f, remainingTime - step / speed);
            if (step >= distanceToEntry) _approachTravelled = _approachEntryDistance;
        }
        if (_approachTravelled >= _approachEntryDistance)
        {
            if (!_hasVisibleApproachStarted)
            {
                _hasVisibleApproachStarted = true;
                // 画面外から進入するフレームの端数も考慮し、進入時点の退避残り時間を記録する。
                float untilEntry = Mathf.Max(0f, deltaTime - remainingTime);
                _approachSlowSeconds = _isPlayerEscapeComplete ? 0f : Mathf.Clamp(
                    Mathf.Max(0.01f, _playerEscapeSeconds) - _escapeElapsed - untilEntry,
                    0f, _approachVisibleDuration);
            }
            _approachVisibleElapsed = Mathf.Min(_approachVisibleDuration, _approachVisibleElapsed + remainingTime);
            float weightedDuration = Mathf.Max(0.0001f, WeightedApproachTime(_approachVisibleDuration));
            float t = Mathf.Clamp01(WeightedApproachTime(_approachVisibleElapsed) / weightedDuration);
            // 終盤15%で減速する。指定の到着時間は維持する。
            const float brake = 0.15f;
            float progress = t <= 1f - brake ? t :
                t - Mathf.Pow(t - (1f - brake), 2f) / (2f * brake);
            progress = Mathf.Clamp01(progress / (1f - brake * 0.5f));
            _approachTravelled = Mathf.Lerp(_approachEntryDistance, _approachDistance, progress);
        }

        bool arrived = _approachVisibleElapsed >= _approachVisibleDuration;
        if (arrived) _approachTravelled = _approachDistance;
        _chaser.SetPresentationPose(_approachOrigin + Vector3.right * _approachTravelled, _approachRotation);
        if (_chaserAnimation != null)
        {
            float speed = deltaTime > 0f ? Mathf.Max(0f, _approachTravelled - before) / deltaTime : 0f;
            _chaserAnimation.SetPresentationWalkSpeed(arrived ? 0f : speed);
        }
        if (!arrived) return;
        if (_chaserAnimation != null) _chaserAnimation.ClearPresentationWalkSpeed();
        _isChaserApproachComplete = true;
    }

    // 退避中の速度を落とした分を後半に配分する。実時間での到着目標は維持する。
    // 退避終了直前は速度を滑らかにつなぎ、接近の途中で停止しないようにする。
    private float WeightedApproachTime(float seconds)
    {
        float slow = _approachSlowSeconds;
        if (slow <= 0f) return seconds;
        float ramp = Mathf.Min(0.25f, slow);
        float rampElapsed = Mathf.Clamp(seconds - (slow - ramp), 0f, ramp);
        float deficit = Mathf.Min(seconds, slow) - rampElapsed * rampElapsed / (2f * ramp);
        return seconds - (1f - Mathf.Clamp(_chaserEscapeSpeedRatio, 0.05f, 1f)) * deficit;
    }

    private void PrepareAttack()
    {
        Enter(PresentationPhase.PrepareAttack);
        _hasCameraTarget = false;
        if (_camera == null || _chaser == null) return;
        _cameraStart = _camera.transform.position;
        _rotationStart = _camera.transform.rotation;

        // 歩行モデルの境界を基準に構図を決める。巨大化後の境界には追従しない。
        Bounds bounds = GetChaserBounds();
        Vector3 target = bounds.center + _attackLookOffset;
        _cameraTarget = target + _attackCameraOffset;
        Vector3 direction = target - _cameraTarget;
        _rotationTarget = direction.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(direction, Vector3.up) : _rotationStart;
        _hasCameraTarget = true;
    }

    private void UpdatePrepareAttack()
    {
        float progress = _attackWait <= 0f ? 1f : Mathf.Clamp01(_elapsed / _attackWait);
        if (_hasCameraTarget && _camera != null)
        {
            float blend = Mathf.SmoothStep(0f, 1f, progress);
            _camera.SetPresentationPose(Vector3.Lerp(_cameraStart, _cameraTarget, blend),
                Quaternion.Slerp(_rotationStart, _rotationTarget, blend));
        }
        if (progress < 1f) return;
        GameAudioDirector.Current?.PlayAttackSound(_resultState == GameState.Cleared);
        if (_chaserAnimation == null || !_chaserAnimation.TryPlayAttack())
        {
            Debug.LogWarning("[ゲーム終了演出] Attackを再生できないため、暗転へ進みます。", this);
            Enter(PresentationPhase.FadeOut);
            return;
        }
        Enter(PresentationPhase.Attack);
    }

    private void UpdateAttack(float deltaTime)
    {
        // 失敗時は短縮した攻撃音が終われば暗転へ進む。音がない場合は従来のモーション基準を使う。
        GameAudioDirector audio = GameAudioDirector.Current;
        bool isFailureSoundFinished = _resultState == GameState.Failed && audio != null &&
            audio.HasFailureAttackSoundFinished;
        if (isFailureSoundFinished || _chaserAnimation == null ||
            _chaserAnimation.AttackProgress >= _fadeAtAttackProgress ||
            _elapsed >= Mathf.Max(0.1f, _attackTimeout))
            Enter(PresentationPhase.FadeOut);
    }

    private void UpdateFade(float deltaTime)
    {
        float progress = Mathf.Clamp01(_elapsed / Mathf.Max(0.01f, _fadeSeconds));
        SetFade(Mathf.SmoothStep(0f, 1f, progress));
        // 完全に黒いフレームを残してから既存の下地へ切り替える。
        if (progress < 1f || _elapsed < Mathf.Max(0.01f, _fadeSeconds) + 0.05f) return;
        // 暗転が先に完了した場合も、短縮後の攻撃音の終了までは待つ。
        if (GameAudioDirector.Current != null && GameAudioDirector.Current.IsAttackSoundPlaying) return;
        // 次のUI更新で既存下地を表示する。パネルは透明のまま。
        Enter(PresentationPhase.ResultMatte);
        SetFade(0f);
    }

    private void UpdateResult(float deltaTime)
    {
        if (_resultState == GameState.Failed)
        {
            float progress = Mathf.Clamp01(_elapsed / Mathf.Max(0.01f, _failureFadeSeconds));
            PanelAlpha = Mathf.SmoothStep(0f, 1f, progress);
            PanelScale = 1f;
            if (progress >= 1f) Complete();
            return;
        }
        PanelAlpha = Mathf.Clamp01(_elapsed / Mathf.Max(0.01f, _successFadeSeconds));
        float t = Mathf.Clamp01(_elapsed / Mathf.Max(0.01f, _successScaleSeconds));
        PanelScale = t < 0.6f
            ? Mathf.Lerp(_successStartScale, _successPeakScale, 1f - Mathf.Pow(1f - t / 0.6f, 3f))
            : Mathf.SmoothStep(_successPeakScale, 1f, (t - 0.6f) / 0.4f);
        if (t >= 1f && PanelAlpha >= 1f) Complete();
    }

    private void Complete()
    {
        PanelAlpha = 1f;
        PanelScale = 1f;
        SetFade(0f);
        Enter(PresentationPhase.Completed);
    }

    private void SetFade(float alpha)
    {
        if (_fadeImage == null && alpha > 0f)
        {
            _fadeRoot = new GameObject("GameEndFade", typeof(RectTransform), typeof(Canvas));
            _fadeRoot.transform.SetParent(transform, false);
            Canvas canvas = _fadeRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32760;
            var overlay = new GameObject("Black", typeof(RectTransform), typeof(Image));
            RectTransform rect = overlay.GetComponent<RectTransform>();
            rect.SetParent(_fadeRoot.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            _fadeImage = overlay.GetComponent<Image>();
            _fadeImage.raycastTarget = false;
        }
        if (_fadeImage != null) _fadeImage.color = new Color(0f, 0f, 0f, Mathf.Clamp01(alpha));
        if (_fadeRoot != null && _fadeRoot.activeSelf != (alpha > 0f))
            _fadeRoot.SetActive(alpha > 0f);
    }

    public void ResetPresentation()
    {
        if (_closingDoor != null) _closingDoor.ResetClosingPresentation();
        _closingDoor = null;
        foreach (RunnerMember member in _escapingMembers)
        {
            if (member == null) continue;
            RunnerAnimation animation = member.GetComponent<RunnerAnimation>();
            if (animation != null) animation.SetPresentationRunning(false);
            member.ClearPresentationOffset();
        }
        _escapingMembers.Clear();
        _escapeWorldDistance = 0f;
        _escapeElapsed = 0f;
        _isPlayerEscapeComplete = false;
        _isChaserApproachComplete = false;
        _hasVisibleApproachStarted = false;
        _approachSlowSeconds = 0f;
        _hasDoorClosingStarted = false;
        _isDoorClosed = false;
        _closingElapsed = 0f;
        _approachDistance = 0f;
        _approachEntryDistance = 0f;
        _approachTravelled = 0f;
        _approachVisibleElapsed = 0f;
        _approachVisibleDuration = 0f;
        if (_chaserAnimation != null)
        {
            _chaserAnimation.ClearPresentationWalkSpeed();
            _chaserAnimation.ResetAttack();
        }
        if (_chaser != null) _chaser.ClearPresentationPose();
        if (_camera != null) _camera.ClearPresentationPose();
        if (_result != null) _result.ResetPresentation();
        SetFade(0f);
        PanelAlpha = 1f;
        PanelScale = 1f;
        _hasCameraTarget = false;
        _roundId = 0;
        Enter(PresentationPhase.Idle);
    }

    private void OnDisable()
    {
        ResetPresentation();
    }
}
