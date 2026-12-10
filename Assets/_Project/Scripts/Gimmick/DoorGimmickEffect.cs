using TMPro;
using UnityEngine;

/// <summary>
/// 扉の突破演出と見た目。言葉を担当色で表示し、突破したら扉を上へ動かして当たり判定を切る。
/// 言葉は WordCondition、色は ColorCondition があれば取得する（なければ空・白）。
/// VolumeCondition があれば声量の条件も文字に出し、判定のたびに「いま○%」を色つきで出す。
/// 回数条件などの進捗付き条件があれば、「現在 n/必要回数」を全端末で出す。
/// </summary>
public class DoorGimmickEffect : GimmickEffect
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    [Header("設定")]
    [Tooltip("開いたとき、扉が上がる高さ（m）")]
    [SerializeField, Min(0f)] private float _openHeight = 3f;
    [Tooltip("開く動きの時間（秒）")]
    [SerializeField, Min(0f)] private float _openSeconds = 0.5f;

    [Header("参照")]
    [Tooltip("言葉を出す文字（3D）")]
    [SerializeField] private TMP_Text _label;
    [Tooltip("扉の見た目。空なら自分のレンダラー")]
    [SerializeField] private Renderer _doorRenderer;
    [Tooltip("上へ動かす扉。空なら自分のTransform")]
    [SerializeField] private Transform _door;

    private float _elapsed;
    private float _startY;
    private Collider[] _colliders;
    private bool[] _initialColliderStates;
    private VolumeCondition _volume;
    private string _baseText = "";
    private string _volumeText = "";
    private Color _volumeColor = Color.white;
    private Color _baseColor = Color.white;
    private GimmickProgressCondition _progress;
    private bool _isOpened;

    private void Awake()
    {
        if (_door == null) _door = transform;
        if (_doorRenderer == null) _doorRenderer = GetComponent<Renderer>();

        _startY = _door.localPosition.y;
        _colliders = GetComponentsInChildren<Collider>(true);
        _initialColliderStates = new bool[_colliders.Length];
        for (int i = 0; i < _colliders.Length; i++) _initialColliderStates[i] = _colliders[i].enabled;
        ApplyLook();
        _volume = GetComponent<VolumeCondition>();
        if (_volume != null) _volume.Judged += OnVolumeJudged;
        _progress = GetComponent<GimmickProgressCondition>();
        if (_progress != null)
        {
            _progress.ProgressChanged += RefreshLabel;
            RefreshLabel();
        }

        enabled = false;
    }

    private void OnDestroy()
    {
        if (_volume != null) _volume.Judged -= OnVolumeJudged;
        if (_progress != null) _progress.ProgressChanged -= RefreshLabel;
    }

    // 言葉・条件・進捗・声量の判定結果を並べて文字に出す。
    private void RefreshLabel()
    {
        if (_label == null) return;
        string text = _baseText;
        if (_progress != null)
        {
            int current = _isOpened ? _progress.Required : _progress.Current;
            string count = "現在 " + current + "/" + _progress.Required;
            text = text.Length > 0 ? text + "\n" + count : count;
        }

        if (_volumeText.Length > 0) text += "\n" + _volumeText;
        _label.text = text;
        _label.color = _volumeText.Length > 0 ? _volumeColor : _baseColor;
    }

    // 声量条件の判定結果を、扉の文字に出す(判定する端末だけ)。
    private void OnVolumeJudged(float percent, VolumeJudge judge)
    {
        _volumeText = "いま " + percent.ToString("F0") + "%(境目 " +
            (_volume.LastThresholdPercent ?? 0f).ToString("F0") + "%)";
        _volumeColor = judge == VolumeJudge.Ok ? new Color(0.3f, 0.9f, 0.4f)
            : judge == VolumeJudge.TooLoud ? new Color(1f, 0.35f, 0.3f)
            : new Color(1f, 0.8f, 0.2f);
        RefreshLabel();
    }

    private static string DescribeVolume(VolumeCondition volume)
    {
        switch (volume.Requirement)
        {
            case VolumeRequirement.Loud: return "大声のみ";
            case VolumeRequirement.Normal: return "普通の声のみ";
            default: return "声量 問わず";
        }
    }

    private void Update()
    {
        _elapsed += Time.deltaTime;
        float t = _openSeconds <= 0f ? 1f : Mathf.Clamp01(_elapsed / _openSeconds);
        Vector3 position = _door.localPosition;
        position.y = _startY + _openHeight * Mathf.SmoothStep(0f, 1f, t);
        _door.localPosition = position;

        if (t >= 1f)
        {
            enabled = false;
        }
    }

    public override void Play()
    {
        foreach (Collider collider in _colliders)
        {
            if (collider != null) collider.enabled = false;
        }

        _elapsed = 0f;
        _isOpened = true;
        RefreshLabel();
        enabled = true;
    }

    public override void ResetEffect()
    {
        if (_door == null || _colliders == null) return;
        Vector3 position = _door.localPosition;
        position.y = _startY;
        _door.localPosition = position;
        for (int i = 0; i < _colliders.Length; i++)
        {
            if (_colliders[i] != null) _colliders[i].enabled = _initialColliderStates[i];
        }

        _elapsed = 0f;
        enabled = false;
        _isOpened = false;
        _volumeText = "";
        ApplyLook();
    }

    private void ApplyLook()
    {
        WordCondition wordCondition = GetComponent<WordCondition>();
        ColorCondition colorCondition = GetComponent<ColorCondition>();
        VolumeCondition volumeCondition = GetComponent<VolumeCondition>();
        _baseText = wordCondition != null ? wordCondition.Word : "";
        if (volumeCondition != null)
        {
            string volumeText = DescribeVolume(volumeCondition);
            _baseText = _baseText.Length > 0 ? _baseText + "\n" + volumeText : volumeText;
        }

        Color color = colorCondition != null ? colorCondition.RequiredColor : Color.white;

        _baseColor = color;
        RefreshLabel();

        if (_doorRenderer != null)
        {
            var block = new MaterialPropertyBlock();
            _doorRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, color);
            block.SetColor(ColorId, color);
            _doorRenderer.SetPropertyBlock(block);
        }
    }
}
