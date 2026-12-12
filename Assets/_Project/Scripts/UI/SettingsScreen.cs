using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 設定画面（ビュー）。拾い始める音量と全体の音量を変え、マイクの今の音量をバーで見せる。
/// 値の保存は UserSettingsStore、反映は VoiceAbilityInput と SoundPlayer に頼むだけ。
/// このオブジェクト自体は常に有効にしておき、_panel だけを開け閉めする（起動時に保存値を反映するため）。
/// </summary>
public class SettingsScreen : MonoBehaviour
{
    private const float ThresholdMinDbfs = -60f;
    private const float ThresholdMaxDbfs = -10f;
    private const float BarMinDbfs = -60f;
    private const float BarMaxDbfs = 0f;

    [Tooltip("設定の表示一式（最初は非表示にする）")]
    [SerializeField] private GameObject _panel;

    [Tooltip("声の入口（空ならシーンから探す）")]
    [SerializeField] private VoiceAbilityInput _voiceInput;

    [Tooltip("拾い始める音量のスライダー")]
    [SerializeField] private Slider _thresholdSlider;

    [Tooltip("全体の音量のスライダー")]
    [SerializeField] private Slider _volumeSlider;

    [Tooltip("マイクの今の音量を見せるバー（左端から伸ばす）")]
    [SerializeField] private RectTransform _micBarFill;

    [Tooltip("「戻る」ボタン")]
    [SerializeField] private Button _backButton;

    [SerializeField] private TMP_Text _thresholdValue;
    [SerializeField] private TMP_Text _volumeValue;
    [SerializeField] private TMP_Text _micValue;

    public bool IsOpen => _panel != null && _panel.activeInHierarchy;

    private void Start()
    {
        if (_voiceInput == null)
        {
            _voiceInput = FindAnyObjectByType<VoiceAbilityInput>();
        }

        if (_voiceInput == null)
        {
            Debug.LogWarning("[設定画面] シーンに VoiceAbilityInput がありません。声の設定は反映されません。", this);
        }

        // 保存した値を反映してからスライダーに見せる（反映の呼び出しが保存し直さないよう、通知なしで入れる）
        float threshold = UserSettingsStore.LoadVoiceThresholdDbfs(
            _voiceInput != null ? _voiceInput.VoiceThresholdDbfs : -35f);
        threshold = Mathf.Clamp(threshold, ThresholdMinDbfs, ThresholdMaxDbfs);
        float volume = UserSettingsStore.LoadMasterVolume(SoundPlayer.Instance.Settings.MasterVolume);

        ApplyThreshold(threshold);
        ApplyVolume(volume);

        if (_thresholdSlider != null)
        {
            _thresholdSlider.minValue = ThresholdMinDbfs;
            _thresholdSlider.maxValue = ThresholdMaxDbfs;
            _thresholdSlider.SetValueWithoutNotify(threshold);
            _thresholdSlider.onValueChanged.AddListener(HandleThresholdChanged);
        }

        if (_volumeSlider != null)
        {
            _volumeSlider.minValue = 0f;
            _volumeSlider.maxValue = 1f;
            _volumeSlider.SetValueWithoutNotify(volume);
            _volumeSlider.onValueChanged.AddListener(HandleVolumeChanged);
        }

        if (_backButton != null)
        {
            _backButton.onClick.AddListener(Close);
        }

        SetPanelActive(false);
    }

    private void OnDisable()
    {
        Close();
    }

    private void OnDestroy()
    {
        if (_thresholdSlider != null)
        {
            _thresholdSlider.onValueChanged.RemoveListener(HandleThresholdChanged);
        }

        if (_volumeSlider != null)
        {
            _volumeSlider.onValueChanged.RemoveListener(HandleVolumeChanged);
        }

        if (_backButton != null)
        {
            _backButton.onClick.RemoveListener(Close);
        }
    }

    private void Update()
    {
        if (_panel == null || !_panel.activeSelf || _micBarFill == null || _voiceInput == null)
        {
            return;
        }

        float level = Mathf.InverseLerp(BarMinDbfs, BarMaxDbfs, _voiceInput.LiveDbfs);
        _micBarFill.anchorMax = new Vector2(level, 1f);
        if (_thresholdValue != null && _thresholdSlider != null)
            _thresholdValue.text = $"{_thresholdSlider.value:0} dB";
        if (_volumeValue != null && _volumeSlider != null)
            _volumeValue.text = Mathf.RoundToInt(_volumeSlider.normalizedValue * 100f).ToString();
        if (_micValue != null) _micValue.text = $"{_voiceInput.LiveDbfs:0} dB";
    }

    /// <summary>設定画面を開く。</summary>
    public void Open()
    {
        // ロビーでの自動調整後は、手動設定にも現在のしきい値を反映する。
        if (_thresholdSlider != null && _voiceInput != null)
            _thresholdSlider.SetValueWithoutNotify(Mathf.Clamp(_voiceInput.VoiceThresholdDbfs, ThresholdMinDbfs, ThresholdMaxDbfs));
        SetPanelActive(true);
        if (IsOpen && _voiceInput != null) _voiceInput.SetMeterPreview(true);
    }

    /// <summary>設定画面を閉じる（タイトルへ戻る）。</summary>
    public void Close()
    {
        if (_voiceInput != null) _voiceInput.SetMeterPreview(false);
        SetPanelActive(false);
    }

    private void HandleThresholdChanged(float value)
    {
        ApplyThreshold(value);
        UserSettingsStore.SaveVoiceThresholdDbfs(value);
    }

    private void HandleVolumeChanged(float value)
    {
        ApplyVolume(value);
        UserSettingsStore.SaveMasterVolume(value);
    }

    private void ApplyThreshold(float value)
    {
        if (_voiceInput != null)
        {
            _voiceInput.SetVoiceThreshold(value);
        }
    }

    private static void ApplyVolume(float value)
    {
        SoundPlayer.Instance.Settings.MasterVolume = value;
    }

    private void SetPanelActive(bool isActive)
    {
        if (_panel != null)
        {
            _panel.SetActive(isActive);
        }
    }
}
