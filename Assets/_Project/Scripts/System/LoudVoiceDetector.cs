using UnityEngine;

/// <summary>
/// マイクの声量から、通常発声・大声の状態と、その強さ(0〜1)を出す。
/// 発話の成否や認識した言葉とは関係なく、声量だけを見る。
/// 境目付近で声量が上下しても明滅しないよう、ONまでの継続とOFFまでの保持を設ける。
/// </summary>
public sealed class LoudVoiceDetector : MonoBehaviour
{
    [Tooltip("大声とみなす声量が、この秒数だけ続いたら大声状態にする")]
    [SerializeField, Min(0f)] private float _onSeconds = 0.08f;

    [Tooltip("大声の声量を下回っても、この秒数は大声状態を保つ")]
    [SerializeField, Min(0f)] private float _releaseSeconds = 0.3f;

    // 通常発声の演出だけの境目。ギミックの声量条件には使わない。
    private const float NormalVoiceThresholdPercent = 40f;

    private VoiceAbilityInput _input;
    private bool _isActive;
    private float _aboveSeconds;
    private float _belowSeconds;
    private float _lastIntensity;

    /// <summary>大声状態か。</summary>
    public bool IsLoud { get; private set; }

    /// <summary>大声の強さ(0〜1)。境目ちょうどが0、声量100%が1。大声状態でなければ0。</summary>
    public float Intensity { get; private set; }

    /// <summary>通常発声の白い波紋を出す状態か。共鳴には含めない。</summary>
    public bool IsNormalVoice { get; private set; }

    /// <summary>通常発声の強さ(40%で0、大声の境目で1)。</summary>
    public float NormalIntensity { get; private set; }

    /// <summary>声量を読み取る入力を結びつける。</summary>
    public void Bind(VoiceAbilityInput input)
    {
        _input = input;
        Clear();
    }

    /// <summary>プレイ中だけ有効にする。無効にすると大声状態を解除する。</summary>
    public void SetActive(bool active)
    {
        if (_isActive == active) return;
        _isActive = active;
        if (!active) Clear();
    }

    private void Clear()
    {
        IsLoud = false;
        Intensity = 0f;
        IsNormalVoice = false;
        NormalIntensity = 0f;
        _aboveSeconds = 0f;
        _belowSeconds = 0f;
        _lastIntensity = 0f;
    }

    private void Update()
    {
        if (!_isActive || _input == null || !_input.IsListening)
        {
            Clear();
            return;
        }

        float percent = _input.LivePassion * 100f;
        float threshold = _input.LoudThresholdPercent;
        bool above = percent >= threshold;
        float span = Mathf.Max(1f, 100f - threshold);
        float raw = Mathf.Clamp01((percent - threshold) / span);

        if (!IsLoud)
        {
            _belowSeconds = 0f;
            _aboveSeconds = above ? _aboveSeconds + Time.deltaTime : 0f;
            if (above && _aboveSeconds >= _onSeconds) IsLoud = true;
        }
        else
        {
            _aboveSeconds = 0f;
            _belowSeconds = above ? 0f : _belowSeconds + Time.deltaTime;
            if (_belowSeconds >= _releaseSeconds) IsLoud = false;
        }

        // 大声の開始・解除の安定化はそのまま維持し、確定した大声を優先する。
        IsNormalVoice = !IsLoud && percent >= NormalVoiceThresholdPercent && percent < threshold;
        NormalIntensity = IsNormalVoice ? Mathf.Clamp01((percent - NormalVoiceThresholdPercent) /
            Mathf.Max(1f, threshold - NormalVoiceThresholdPercent)) : 0f;

        if (!IsLoud)
        {
            Intensity = 0f;
            _lastIntensity = 0f;
            return;
        }

        // 保持中は、最後に聞こえた強さを使う。
        if (above) _lastIntensity = raw;
        Intensity = _lastIntensity;
    }
}
