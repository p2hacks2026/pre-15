using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 横視点カメラ（ビュー）。列の中心の横（-Z側）に固定し、列の中心を基準に画面構成を調整する。
/// </summary>
public class SideViewCamera : MonoBehaviour
{
    [Tooltip("映す列")]
    [SerializeField] private RunnerTrain _train;
    [Tooltip("列の中心から見たカメラの位置（横10m・上3m）")]
    [SerializeField] private Vector3 _offset = new Vector3(0f, 3f, -10f);

    [Tooltip("列の中心から見た注視点の高さ補正（m）")]
    [SerializeField] private float _lookHeightOffset;
    [Tooltip("画面内での列の中心の水平位置（0.5が中央）")]
    [SerializeField, Range(0.25f, 0.75f)] private float _horizontalPosition = 0.5f;

    [Header("ゴール地点のカメラ上限")]
    [Tooltip("ゴール扉。未設定のシーンでは従来通りの追従を行う")]
    [SerializeField] private GoalDoorView _goalDoor;
    [Tooltip("扉のカメラ側の端を置く水平画面位置")]
    [SerializeField, Range(0.85f, 1f)] private float _goalViewportRight = 0.99f;

    [Header("大声による画面揺れ")]
    [Tooltip("列を管理する通信コンポーネント。空ならシーンから探す")]
    [SerializeField] private RunnerNetworkSync _network;
    [Tooltip("2人が大声を出したときの揺れ幅（m）")]
    [SerializeField, Min(0f)] private float _smallShakeAmplitude = 0.04f;
    [Tooltip("3〜4人が大声を出したときの揺れ幅（m）")]
    [SerializeField, Min(0f)] private float _mediumShakeAmplitude = 0.08f;
    [Tooltip("揺れの細かさ")]
    [SerializeField, Min(0f)] private float _shakeFrequency = 12f;
    [Tooltip("演出の切り替え時間（秒）")]
    [SerializeField, Min(0.01f)] private float _shakeTransitionSeconds = 0.2f;

    [Header("ゲーム開始時の小揺れ")]
    [Tooltip("発話条件達成時の一時的な揺れ幅（m）")]
    [SerializeField, Min(0f)] private float _startShakeAmplitude = 0.04f;
    [Tooltip("開始時の揺れが収まるまでの時間（秒）")]
    [SerializeField, Min(0f)] private float _startShakeSeconds = 0.35f;

    [Header("4人の大声による輪郭ぼかし")]
    [Tooltip("白〜薄灰色の輪郭の透明度")]
    [SerializeField, Range(0f, 1f)] private float _ghostOpacity = 0.45f;
    [Tooltip("輪郭のずれ幅（1080p換算のピクセル）")]
    [SerializeField, Range(0f, 16f)] private float _ghostOffsetPixels = 5f;
    [Tooltip("輪郭のぼかし幅（1080p換算のピクセル）")]
    [SerializeField, Range(0.5f, 6f)] private float _ghostBlurPixels = 2f;

    private static readonly int GhostParamsId = Shader.PropertyToID("_LoudVoiceGhostParams");
    private Camera _camera;
    private float _shakeAmplitude;
    private float _ghostBlend;
    private float _shakeTime;
    private ulong _shakeRoundId;
    private bool _wasAwaitingStartVoice;
    private float _startShakeUntil;
    private Vector4 _ghostParams;
    private bool _hasPresentationPose;
    private Vector3 _presentationPosition;
    private Quaternion _presentationRotation;

    private void Awake()
    {
        _camera = GetComponent<Camera>();
        if (_network == null) _network = FindAnyObjectByType<RunnerNetworkSync>();
    }

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += HandleBeginCameraRendering;
        RenderPipelineManager.endCameraRendering += HandleEndCameraRendering;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= HandleBeginCameraRendering;
        RenderPipelineManager.endCameraRendering -= HandleEndCameraRendering;
        ResetShake();
        Shader.SetGlobalVector(GhostParamsId, Vector4.zero);
    }

    // このカメラだけに演出パラメータを渡し、Sceneビューや他のカメラへ残さない。
    private void HandleBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        if (camera == _camera) Shader.SetGlobalVector(GhostParamsId, _ghostParams);
    }

    private void HandleEndCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        if (camera == _camera) Shader.SetGlobalVector(GhostParamsId, Vector4.zero);
    }

    private void ResetShake()
    {
        _shakeAmplitude = 0f;
        _ghostBlend = 0f;
        _shakeTime = 0f;
        _ghostParams = Vector4.zero;
        _wasAwaitingStartVoice = false;
        _startShakeUntil = 0f;
    }

    private Vector3 CalculateShakeOffset(int loudPlayerCount)
    {
        float dt = Time.deltaTime;
        float transition = Mathf.Max(0.01f, _shakeTransitionSeconds);
        float small = Mathf.Max(0f, _smallShakeAmplitude);
        float medium = Mathf.Max(small, _mediumShakeAmplitude);
        float targetAmplitude = loudPlayerCount >= 3 ? medium : loudPlayerCount == 2 ? small : 0f;
        _shakeAmplitude = Mathf.MoveTowards(_shakeAmplitude, targetAmplitude, medium * dt / transition);
        _ghostBlend = Mathf.MoveTowards(_ghostBlend, loudPlayerCount >= 4 ? 1f : 0f, dt / transition);

        float startAmplitude = 0f;
        if (_startShakeUntil > Time.unscaledTime)
        {
            float remaining = Mathf.Clamp01((_startShakeUntil - Time.unscaledTime) /
                Mathf.Max(0.01f, _startShakeSeconds));
            startAmplitude = Mathf.Max(0f, _startShakeAmplitude) * Mathf.SmoothStep(0f, 1f, remaining);
        }
        else _startShakeUntil = 0f;

        // 既存の共鳴の揺れと足し合わせず、強い方だけを使う。
        float amplitude = Mathf.Max(_shakeAmplitude, startAmplitude);
        if (amplitude <= 0f && _ghostBlend <= 0f)
        {
            ResetShake();
            return Vector3.zero;
        }

        _shakeTime += dt;
        float phase = _shakeTime * Mathf.Max(0f, _shakeFrequency);
        float x = Mathf.PerlinNoise(phase, 1.3f) * 2f - 1f;
        float y = Mathf.PerlinNoise(7.9f, phase) * 2f - 1f;
        // 輪郭の重なりは白〜薄灰色。方向をゆっくり変化させ、点滅させない。
        float angle = Mathf.Sin(_shakeTime * 8f) * 0.6f;
        float offset = Mathf.Max(0f, _ghostOffsetPixels) * _ghostBlend;
        _ghostParams = new Vector4(
            Mathf.Clamp01(_ghostOpacity) * _ghostBlend,
            Mathf.Cos(angle) * offset, Mathf.Sin(angle) * offset,
            Mathf.Max(0.5f, _ghostBlurPixels));

        return new Vector3(x, y, 0f) * amplitude;
    }

    public void SetPresentationPose(Vector3 position, Quaternion rotation)
    {
        _hasPresentationPose = true;
        _presentationPosition = position;
        _presentationRotation = rotation;
        ResetShake();
        ClampAtGoal(ref position, rotation);
        transform.SetPositionAndRotation(position, rotation);
    }

    public void ClearPresentationPose()
    {
        _hasPresentationPose = false;
        ResetShake();
    }

    private void LateUpdate()
    {
        if (_hasPresentationPose)
        {
            Vector3 presentationPosition = _presentationPosition;
            ClampAtGoal(ref presentationPosition, _presentationRotation);
            transform.SetPositionAndRotation(presentationPosition, _presentationRotation);
            return;
        }
        if (_train == null)
        {
            ResetShake();
            return;
        }

        Vector3 center = _train.CenterPosition;
        Vector3 position = center + _offset;
        Vector3 target = center + Vector3.up * _lookHeightOffset;
        Vector3 direction = target - position;
        if (direction.sqrMagnitude < 0.0001f)
        {
            ResetShake();
            return;
        }

        Quaternion rotation = Quaternion.LookRotation(direction, Vector3.up);
        if (_camera != null)
        {
            // カメラの向きは変えず、画面の横幅に応じて横方向だけ移動する。
            float depth = Vector3.Dot(center - position, rotation * Vector3.forward);
            float halfWidth = _camera.orthographic
                ? _camera.orthographicSize * _camera.aspect
                : Mathf.Max(0f, depth) * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * _camera.aspect;
            float shift = (Mathf.Clamp(_horizontalPosition, 0.25f, 0.75f) - 0.5f) * 2f * halfWidth;
            position -= rotation * Vector3.right * shift;
        }
        // 追従位置を毎フレーム計算してから揺れを加える。移動量は蓄積しない。
        if (_network != null && _network.isActiveAndEnabled && _network.IsConnected)
        {
            if (_shakeRoundId != _network.RoundId)
            {
                ResetShake();
                _shakeRoundId = _network.RoundId;
            }
            if (_network.IsAwaitingStartVoice)
            {
                ResetShake();
                _wasAwaitingStartVoice = true;
            }
            else if (_network.IsPlaying)
            {
                if (_wasAwaitingStartVoice)
                {
                    _wasAwaitingStartVoice = false;
                    _startShakeUntil = Time.unscaledTime + Mathf.Max(0f, _startShakeSeconds);
                }
                position += rotation * CalculateShakeOffset(_network.LoudPlayerCount);
            }
            else ResetShake();
        }
        else ResetShake();
        // ステージの流しに合わせ、出口から先の区間へカメラが進まないようにする。
        ClampAtGoal(ref position, rotation);
        transform.SetPositionAndRotation(position, rotation);
    }

    private void ClampAtGoal(ref Vector3 position, Quaternion rotation)
    {
        if (_camera == null || _goalDoor == null || !_goalDoor.TryGetCameraBoundary(out Vector3 boundary)) return;

        Vector3 forward = rotation * Vector3.forward;
        Vector3 right = rotation * Vector3.right;
        Vector3 relative = boundary - position;
        float depth = Vector3.Dot(relative, forward);
        if (!_camera.orthographic && depth <= _camera.nearClipPlane) return;

        float halfWidth = _camera.orthographic
            ? _camera.orthographicSize * _camera.aspect
            : depth * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * _camera.aspect;
        if (halfWidth <= 0f) return;

        // 閉じた扉の端を右端に固定する。開放・通過後も同じステージ座標を使う。
        float limit = Vector3.Dot(relative, right) -
            (Mathf.Clamp(_goalViewportRight, 0.85f, 1f) * 2f - 1f) * halfWidth;
        if (limit < 0f) position += right * limit;
    }
}
