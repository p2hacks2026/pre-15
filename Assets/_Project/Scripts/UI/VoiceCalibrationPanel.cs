using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ロビーの声量調整とマイクテスト（ビュー）。声量の最小値（0%）・最大値（100%）を変え、今の声量をゲージで見せる。
/// 値の保存は UserSettingsStore、反映は VoiceAbilityInput に頼むだけ。表示中は音量だけを測り、発話判定は行わない。
/// </summary>
public class VoiceCalibrationPanel : MonoBehaviour
{
    private const float SliderMinDbfs = -60f;
    private const float SliderMaxDbfs = 0f;

    [Tooltip("声の入口（空ならシーンから探す）")]
    [SerializeField] private VoiceAbilityInput _voiceInput;

    [Tooltip("声量の最小値（0%）のスライダー")]
    [SerializeField] private Slider _minSlider;

    [Tooltip("声量の最大値（100%）のスライダー")]
    [SerializeField] private Slider _maxSlider;

    [Tooltip("今の声量を見せるゲージ（左端から伸ばす）")]
    [SerializeField] private RectTransform _gaugeFill;

    [Tooltip("範囲と今の声量の表示（任意）")]
    [SerializeField] private TMP_Text _valueText;

    private bool _isReady;
    private float _min;
    private float _max;

    private void Start()
    {
        if (_voiceInput == null) _voiceInput = FindAnyObjectByType<VoiceAbilityInput>();
        if (_voiceInput == null)
        {
            Debug.LogWarning("[声量調整] シーンに VoiceAbilityInput がありません。", this);
            return;
        }

        UserSettingsStore.LoadVoiceRangeDbfs(
            _voiceInput.VoiceRangeMinDbfs, _voiceInput.VoiceRangeMaxDbfs, out _min, out _max);
        _min = Mathf.Clamp(_min, SliderMinDbfs, SliderMaxDbfs - VoiceAbilityInput.MinRangeGapDb);
        _max = Mathf.Clamp(_max, _min + VoiceAbilityInput.MinRangeGapDb, SliderMaxDbfs);
        _voiceInput.SetVoiceRange(_min, _max);

        SetupSlider(_minSlider, _min, HandleMinChanged);
        SetupSlider(_maxSlider, _max, HandleMaxChanged);
        _isReady = true;
        if (isActiveAndEnabled) _voiceInput.SetMeterPreview(true);
    }

    private void OnEnable()
    {
        if (_isReady) _voiceInput.SetMeterPreview(true);
    }

    private void OnDisable()
    {
        if (_voiceInput != null) _voiceInput.SetMeterPreview(false);
    }

    private void OnDestroy()
    {
        if (_minSlider != null) _minSlider.onValueChanged.RemoveListener(HandleMinChanged);
        if (_maxSlider != null) _maxSlider.onValueChanged.RemoveListener(HandleMaxChanged);
    }

    private void Update()
    {
        if (!_isReady) return;
        float level = _voiceInput.LivePassion;
        if (_gaugeFill != null) _gaugeFill.anchorMax = new Vector2(Mathf.Clamp01(level), 1f);
        if (_valueText != null)
            _valueText.text = $"0%: {_min:0} dB / 100%: {_max:0} dB\n現在 {Mathf.RoundToInt(level * 100f)}%";
    }

    private void SetupSlider(Slider slider, float value, UnityEngine.Events.UnityAction<float> handler)
    {
        if (slider == null) return;
        slider.minValue = SliderMinDbfs;
        slider.maxValue = SliderMaxDbfs;
        slider.SetValueWithoutNotify(value);
        slider.onValueChanged.AddListener(handler);
    }

    private void HandleMinChanged(float value)
    {
        // 最大との差を保つ。最大が上限なら最小の方を止める。
        _min = Mathf.Min(value, SliderMaxDbfs - VoiceAbilityInput.MinRangeGapDb);
        if (_max - _min < VoiceAbilityInput.MinRangeGapDb) _max = _min + VoiceAbilityInput.MinRangeGapDb;
        Apply();
    }

    private void HandleMaxChanged(float value)
    {
        _max = Mathf.Max(value, SliderMinDbfs + VoiceAbilityInput.MinRangeGapDb);
        if (_max - _min < VoiceAbilityInput.MinRangeGapDb) _min = _max - VoiceAbilityInput.MinRangeGapDb;
        Apply();
    }

    private void Apply()
    {
        if (_minSlider != null) _minSlider.SetValueWithoutNotify(_min);
        if (_maxSlider != null) _maxSlider.SetValueWithoutNotify(_max);
        if (_voiceInput.SetVoiceRange(_min, _max)) UserSettingsStore.SaveVoiceRangeDbfs(_min, _max);
    }
}
