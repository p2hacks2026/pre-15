using UnityEngine;

/// <summary>
/// 発声の強さに応じて、プレイヤーから広がる波紋を出す表示。
/// 通常発声は控えめな白、大声は担当色（または強さによる色）で表示する。
/// 強さは SetIntensity で受け取り、通信の有無や発話の成否は知らない。
/// 波紋は LineRenderer を使い回す(新しい生成は行わない)。
/// </summary>
public sealed class RippleEffect : MonoBehaviour
{
    [Header("位置・表示")]
    [Tooltip("波紋の中心。このオブジェクトからの相対位置(頭の高さ)")]
    [SerializeField] private Vector3 _centerOffset = new Vector3(0f, 1.8f, 0f);

    [Tooltip("波紋に使うマテリアル(頂点カラーが効くもの)。空なら表示しない")]
    [SerializeField] private Material _material;

    [Tooltip("同時に出せる波紋の数(使い回す本数)")]
    [SerializeField, Range(1, 16)] private int _maxRipples = 8;

    [Tooltip("波紋の円の分割数")]
    [SerializeField, Range(16, 96)] private int _segments = 48;

    [Header("強さによる変化")]
    [Tooltip("最初の半径。波紋はここから広がる")]
    [SerializeField, Min(0f)] private float _startRadius = 0.5f;

    [Tooltip("広がる最大の半径(強さ0 → 強さ1)")]
    [SerializeField] private Vector2 _maxRadius = new Vector2(1.4f, 3.2f);

    [Tooltip("生成の間隔(秒)(強さ0 → 強さ1)。短いほど多く出る")]
    [SerializeField] private Vector2 _interval = new Vector2(0.55f, 0.12f);

    [Tooltip("広がる速さの倍率(強さ0 → 強さ1)")]
    [SerializeField] private Vector2 _speed = new Vector2(0.8f, 1.7f);

    [Tooltip("波紋が消えるまでの秒数(強さ0 → 強さ1。速さの倍率が大きいほど短くなる)")]
    [SerializeField] private Vector2 _life = new Vector2(0.9f, 1.4f);

    [Tooltip("線の太さ(強さ0 → 強さ1)")]
    [SerializeField] private Vector2 _lineWidth = new Vector2(0.06f, 0.14f);

    [Header("色")]
    [Tooltip("オンなら波紋の色をキャラの担当色にする(声量は大きさ・数・速さ・濃さで表す)。RunnerIdentity がないときは下のGradientを使う")]
    [SerializeField] private bool _useIdentityColor = true;

    [Tooltip("担当色を使わないときの色。強さ(0〜1)に応じて、左が境目(薄灰)、右が声量100%(赤)")]
    [SerializeField] private Gradient _colorByIntensity = CreateDefaultGradient();

    [Tooltip("広がるにつれて、強さに足して熱い色へ寄せる量(0〜1)")]
    [SerializeField, Range(0f, 1f)] private float _colorShift = 0.25f;

    [Header("安定化")]
    [Tooltip("更新が途絶えてから、強さを0とみなすまでの秒数(通信の途切れ対策)")]
    [SerializeField, Min(0.1f)] private float _staleSeconds = 0.8f;

    private struct Ripple
    {
        public LineRenderer Line;
        public bool Active;
        public bool IsNormalVoice;
        public float Age;
        public float Life;
        public float MaxRadius;
        public float Speed;
        public float Intensity;
        public float Width;
    }

    private Ripple[] _ripples;
    private RunnerIdentity _identity;
    private float _intensity;
    private bool _isOn;
    private bool _isNormalVoice;
    private float _lastSetTime;
    private float _spawnTimer;

    /// <summary>いまの強さ(0〜1)。通信が途絶えたときは0。</summary>
    public float Intensity => _isOn && Time.time - _lastSetTime <= _staleSeconds ? _intensity : 0f;

    /// <summary>強さ(0〜1)を受け取る。on が false なら波紋の生成を止める(出ている分は消える)。</summary>
    public void SetIntensity(float intensity01, bool on) => SetIntensity(intensity01, on, false);

    /// <summary>通常発声なら白い波紋、大声なら既存の波紋を生成する。</summary>
    public void SetIntensity(float intensity01, bool on, bool isNormalVoice)
    {
        bool nextNormal = on && isNormalVoice;
        if (!on || !_isOn || _isNormalVoice != nextNormal) _spawnTimer = 0f;
        _intensity = Mathf.Clamp01(intensity01);
        _isOn = on;
        _isNormalVoice = nextNormal;
        _lastSetTime = Time.time;
    }

    private static Gradient CreateDefaultGradient()
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color32(214, 217, 226, 255), 0f),
                new GradientColorKey(new Color32(255, 226, 74, 255), 0.3f),
                new GradientColorKey(new Color32(255, 150, 40, 255), 0.65f),
                new GradientColorKey(new Color32(255, 52, 40, 255), 1f)
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        return gradient;
    }

    private void Awake()
    {
        TryGetComponent(out _identity);
        BuildPool();
    }

    private void OnDisable()
    {
        _isOn = false;
        _isNormalVoice = false;
        _spawnTimer = 0f;
        if (_ripples == null) return;
        for (int i = 0; i < _ripples.Length; i++) Deactivate(ref _ripples[i]);
    }

    private void BuildPool()
    {
        _ripples = new Ripple[_maxRipples];
        for (int i = 0; i < _ripples.Length; i++)
        {
            var go = new GameObject("Ripple_" + i);
            go.transform.SetParent(transform, false);
            LineRenderer line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.loop = true;
            line.positionCount = _segments;
            line.alignment = LineAlignment.View;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.sharedMaterial = _material;
            line.enabled = false;
            _ripples[i].Line = line;
        }
    }

    private void Update()
    {
        if (_ripples == null || _material == null) return;
        float dt = Time.deltaTime;
        float intensity = Intensity;
        if (_isOn && Time.time - _lastSetTime <= _staleSeconds)
        {
            _spawnTimer -= dt;
            if (_spawnTimer <= 0f)
            {
                Spawn(intensity);
                float interval = _isNormalVoice
                    ? Mathf.Lerp(_interval.x * 1.5f, _interval.x, intensity)
                    : Mathf.Lerp(_interval.x, _interval.y, intensity);
                _spawnTimer = Mathf.Max(0.02f, interval);
            }
        }
        else _spawnTimer = 0f;

        Vector3 center = transform.position + _centerOffset;
        Camera camera = Camera.main;
        Vector3 right = camera != null ? camera.transform.right : Vector3.right;
        Vector3 up = camera != null ? camera.transform.up : Vector3.up;
        for (int i = 0; i < _ripples.Length; i++)
        {
            if (!_ripples[i].Active) continue;
            _ripples[i].Age += dt;
            Draw(ref _ripples[i], center, right, up);
        }
    }

    private void Spawn(float intensity)
    {
        int index = -1;
        float oldest = -1f;
        for (int i = 0; i < _ripples.Length; i++)
        {
            if (!_ripples[i].Active) { index = i; break; }
            float ratio = _ripples[i].Age / _ripples[i].Life;
            if (ratio > oldest) { oldest = ratio; index = i; }
        }
        if (index < 0) return;
        ref Ripple ripple = ref _ripples[index];
        ripple.Active = true;
        ripple.Age = 0f;
        ripple.Intensity = intensity;
        // 生成時の種類を保持し、発声の種類が変わっても出ている波紋の色は急変させない。
        ripple.IsNormalVoice = _isNormalVoice;
        float shapeIntensity = ripple.IsNormalVoice ? 0f : intensity;
        ripple.Life = Mathf.Lerp(_life.x, _life.y, shapeIntensity);
        ripple.MaxRadius = ripple.IsNormalVoice
            ? Mathf.Lerp(_startRadius, Mathf.Max(_startRadius, _maxRadius.x), Mathf.Lerp(0.55f, 0.9f, intensity))
            : Mathf.Lerp(_maxRadius.x, _maxRadius.y, intensity);
        ripple.Speed = Mathf.Lerp(_speed.x, _speed.y, shapeIntensity);
        ripple.Width = Mathf.Lerp(_lineWidth.x, _lineWidth.y, shapeIntensity) * (ripple.IsNormalVoice ? 0.8f : 1f);
        ripple.Line.enabled = true;
    }

    private void Draw(ref Ripple ripple, Vector3 center, Vector3 right, Vector3 up)
    {
        float progress = Mathf.Clamp01(ripple.Age * ripple.Speed / ripple.Life);
        if (progress >= 1f)
        {
            Deactivate(ref ripple);
            return;
        }

        // 最初に早く、だんだんゆっくり広がる。
        float eased = 1f - (1f - progress) * (1f - progress);
        float radius = Mathf.Lerp(_startRadius, ripple.MaxRadius, eased);
        float alpha = (1f - progress) * (0.55f + 0.4f * ripple.Intensity);
        Color color = ripple.IsNormalVoice ? Color.white :
            _useIdentityColor && _identity != null
                ? _identity.Color
                : _colorByIntensity.Evaluate(Mathf.Clamp01(ripple.Intensity + _colorShift * progress));
        color.a = ripple.IsNormalVoice ? alpha * 0.6f : alpha;

        LineRenderer line = ripple.Line;
        line.startColor = color;
        line.endColor = color;
        line.widthMultiplier = ripple.Width * (1f - 0.6f * progress);
        for (int i = 0; i < _segments; i++)
        {
            float angle = i * Mathf.PI * 2f / _segments;
            line.SetPosition(i, center + (right * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * radius);
        }
    }

    private static void Deactivate(ref Ripple ripple)
    {
        ripple.Active = false;
        if (ripple.Line != null) ripple.Line.enabled = false;
    }
}
