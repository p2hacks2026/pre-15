using UnityEngine;
using UnityEngine.UI;

/// <summary>確定済みの勝敗から、各端末の終了演出を一度だけ再生する。</summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)]
public sealed class GameEndPresentation : MonoBehaviour
{
    private enum PresentationPhase { Idle, ClosingDoor, PrepareAttack, Attack, FadeOut, ResultMatte, ResultAnimation, Completed }

    [SerializeField] private ChaserMonster _chaser;
    [SerializeField] private ChaserAnimation _chaserAnimation;
    [SerializeField] private ExitPoint _exitPoint;
    [SerializeField] private SideViewCamera _camera;
    [SerializeField] private ResultScreen _result;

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
            _closingDoor.BeginClosing();
            Enter(PresentationPhase.ClosingDoor);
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
            case PresentationPhase.ClosingDoor: UpdateDoorClosing(deltaTime); break;
            case PresentationPhase.PrepareAttack: UpdatePrepareAttack(); break;
            case PresentationPhase.Attack: UpdateAttack(deltaTime); break;
            case PresentationPhase.FadeOut: UpdateFade(deltaTime); break;
            case PresentationPhase.ResultMatte:
                if (_elapsed >= _matteSeconds) Enter(PresentationPhase.ResultAnimation);
                break;
            case PresentationPhase.ResultAnimation: UpdateResult(deltaTime); break;
        }
    }

    private void UpdateDoorClosing(float deltaTime)
    {
        if (_closingDoor == null) { PrepareAttack(); return; }
        float progress = Mathf.Clamp01(_elapsed / Mathf.Max(0.01f, _closingDoor.OpenDuration));
        _closingDoor.SetClosingProgress(progress);
        if (progress >= 1f) PrepareAttack();
    }

    private void PrepareAttack()
    {
        Enter(PresentationPhase.PrepareAttack);
        _hasCameraTarget = false;
        if (_camera == null || _chaser == null) return;
        _cameraStart = _camera.transform.position;
        _rotationStart = _camera.transform.rotation;

        // 歩行モデルの境界を基準に構図を決める。巨大化後の境界には追従しない。
        Bounds bounds = new Bounds(_chaser.transform.position + Vector3.up * 2f, Vector3.one);
        bool hasBounds = false;
        foreach (Renderer item in _chaser.GetComponentsInChildren<Renderer>())
        {
            if (!item.enabled || !item.gameObject.activeInHierarchy) continue;
            if (!hasBounds) { bounds = item.bounds; hasBounds = true; }
            else bounds.Encapsulate(item.bounds);
        }

        Camera view = _camera.GetComponent<Camera>();
        if (_closingDoor != null && view != null)
        {
            Vector3 viewport = view.WorldToViewportPoint(bounds.center);
            if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f)
            {
                // 成功時に怪物が画面外なら、閉鎖済みの扉の手前へ演出上だけ配置する。
                Vector3 position = _chaser.transform.position;
                float offset = _closingDoor.transform.position.x - _successDoorGap - bounds.max.x;
                position.x += offset;
                bounds.center += Vector3.right * offset;
                _chaser.SetPresentationPose(position, _chaser.transform.rotation);
            }
        }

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
        if (_chaserAnimation == null || !_chaserAnimation.TryPlayAttack())
        {
            Debug.LogWarning("[#163] Attackを再生できないため、暗転へ進みます。", this);
            Enter(PresentationPhase.FadeOut);
            return;
        }
        Enter(PresentationPhase.Attack);
    }

    private void UpdateAttack(float deltaTime)
    {
        if (_chaserAnimation == null || _chaserAnimation.AttackProgress >= _fadeAtAttackProgress ||
            _elapsed >= Mathf.Max(0.1f, _attackTimeout))
            Enter(PresentationPhase.FadeOut);
    }

    private void UpdateFade(float deltaTime)
    {
        float progress = Mathf.Clamp01(_elapsed / Mathf.Max(0.01f, _fadeSeconds));
        SetFade(Mathf.SmoothStep(0f, 1f, progress));
        // 完全に黒いフレームを残してから既存の下地へ切り替える。
        if (progress < 1f || _elapsed < Mathf.Max(0.01f, _fadeSeconds) + 0.05f) return;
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
        if (_chaserAnimation != null) _chaserAnimation.ResetAttack();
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
