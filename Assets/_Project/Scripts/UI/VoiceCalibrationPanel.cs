using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Stopwatch = System.Diagnostics.Stopwatch;

/// <summary>
/// ロビーの声量調整とマイクテスト（ビュー）。手動・自動調整で声量範囲を設定し、今の声量をゲージで見せる。
/// 値の保存は UserSettingsStore、反映は VoiceAbilityInput に頼む。自動調整の計算は VoiceAutoCalibration が行う。
/// </summary>
public class VoiceCalibrationPanel : MonoBehaviour
{
    private const float SliderMinDbfs = -60f;
    private const float SliderMaxDbfs = 0f;
    private const double QuietEnd = 4.0;
    private const double NormalStart = 5.0;
    private const double NormalEnd = 9.0;
    private const double LoudStart = 10.0;
    private const double LoudEnd = 14.0;
    private const double SampleTimeout = 0.65;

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

    [Tooltip("自動調整・キャンセルを切り替えるボタン（任意）")]
    [SerializeField] private Button _autoCalibrationButton;

    [Tooltip("自動調整ボタンの文字（任意）")]
    [SerializeField] private TMP_Text _autoCalibrationButtonLabel;

    [Tooltip("測定の案内・残り時間・結果（任意）")]
    [SerializeField] private TMP_Text _autoCalibrationStatus;

    private readonly VoiceAutoCalibration _autoCalibration = new VoiceAutoCalibration();
    private bool _isReady;
    private bool _panelVisible;
    private bool _isCalibrating;
    private float _min;
    private float _max;
    private long _calibrationStartTicks;
    private long _lastBlockEndTicks;
    private Coroutine _calibrationRoutine;
    private string _calibrationMessage = "自動調整で声量を設定";

    private void Start()
    {
        if (_voiceInput == null) _voiceInput = FindAnyObjectByType<VoiceAbilityInput>();
        if (_voiceInput == null)
        {
            Debug.LogWarning("[声量調整] シーンに VoiceAbilityInput がありません。", this);
            if (_autoCalibrationButton != null) _autoCalibrationButton.interactable = false;
            if (_autoCalibrationStatus != null) _autoCalibrationStatus.text = "マイク入力を利用できません";
            return;
        }

        UserSettingsStore.LoadVoiceRangeDbfs(
            _voiceInput.VoiceRangeMinDbfs, _voiceInput.VoiceRangeMaxDbfs, out _min, out _max);
        _min = Mathf.Clamp(_min, SliderMinDbfs, SliderMaxDbfs - VoiceAbilityInput.MinRangeGapDb);
        _max = Mathf.Clamp(_max, _min + VoiceAbilityInput.MinRangeGapDb, SliderMaxDbfs);
        _voiceInput.SetVoiceRange(_min, _max);

        SetupSlider(_minSlider, _min, HandleMinChanged);
        SetupSlider(_maxSlider, _max, HandleMaxChanged);
        if (_autoCalibrationButton != null) _autoCalibrationButton.onClick.AddListener(HandleAutoCalibrationButton);
        _voiceInput.PreviewLevelCaptured += HandlePreviewLevel;
        _voiceInput.PreviewCaptureRestarted += HandlePreviewCaptureRestarted;
        _isReady = true;
        RefreshAutoCalibrationUI();
        if (isActiveAndEnabled) _voiceInput.SetMeterPreview(true);
    }

    private void OnEnable()
    {
        if (_isReady && _voiceInput != null) _voiceInput.SetMeterPreview(true);
    }

    private void OnDisable()
    {
        CancelAutoCalibration();
        if (_voiceInput != null) _voiceInput.SetMeterPreview(false);
    }

    private void OnDestroy()
    {
        CancelAutoCalibration();
        if (_voiceInput != null)
        {
            _voiceInput.PreviewLevelCaptured -= HandlePreviewLevel;
            _voiceInput.PreviewCaptureRestarted -= HandlePreviewCaptureRestarted;
        }
        if (_minSlider != null) _minSlider.onValueChanged.RemoveListener(HandleMinChanged);
        if (_maxSlider != null) _maxSlider.onValueChanged.RemoveListener(HandleMaxChanged);
        if (_autoCalibrationButton != null) _autoCalibrationButton.onClick.RemoveListener(HandleAutoCalibrationButton);
    }

    /// <summary>親CanvasGroupの表示状態。非表示になったら測定を破棄する。</summary>
    public void SetPanelVisible(bool visible)
    {
        _panelVisible = visible;
        if (!visible) CancelAutoCalibration();
        else if (_isReady && isActiveAndEnabled && _voiceInput != null)
            _voiceInput.SetMeterPreview(true);
    }

    private void Update()
    {
        if (!_isReady || _voiceInput == null) return;
        float level = _voiceInput.LivePassion;
        if (_gaugeFill != null) _gaugeFill.anchorMax = new Vector2(Mathf.Clamp01(level), 1f);
        if (_valueText != null)
            _valueText.text = _isCalibrating
                ? $"0%: {_min:0} dB / 100%: {_max:0} dB\n入力 {_voiceInput.LiveDbfs:0} dB"
                : $"0%: {_min:0} dB / 100%: {_max:0} dB\n現在 {Mathf.RoundToInt(level * 100f)}%";
    }

    private void HandleAutoCalibrationButton()
    {
        if (_isCalibrating)
        {
            CancelAutoCalibration();
            return;
        }

        if (!_isReady || !_panelVisible || !isActiveAndEnabled || _voiceInput == null) return;
        _voiceInput.SetMeterPreview(true);
        if (!_voiceInput.IsMeterPreviewActive)
        {
            _calibrationMessage = "マイクを確認して\nもう一度お試しください";
            RefreshAutoCalibrationUI();
            return;
        }

        _autoCalibration.Reset();
        _calibrationStartTicks = Stopwatch.GetTimestamp();
        _lastBlockEndTicks = _calibrationStartTicks;
        _isCalibrating = true;
        _calibrationMessage = "1/3 環境音の測定\n静かにしてください";
        RefreshAutoCalibrationUI();
        _calibrationRoutine = StartCoroutine(RunAutoCalibration());
    }

    private IEnumerator RunAutoCalibration()
    {
        // 最初のフレームで終了してCoroutine参照が残ることを防ぐ。
        yield return null;
        while (_isCalibrating)
        {
            long now = Stopwatch.GetTimestamp();
            double elapsed = SecondsSinceStart(now);
            if (!_panelVisible || _voiceInput == null || !_voiceInput.IsMeterPreviewActive ||
                (now - _lastBlockEndTicks) / (double)Stopwatch.Frequency > SampleTimeout)
            {
                Debug.LogWarning("[#246 自動声量調整] マイク入力が中断しました / " + _autoCalibration.GetDiagnostics(), this);
                FinishCalibration("マイク入力が中断しました\nもう一度お試しください");
                yield break;
            }

            if (elapsed >= LoudEnd) break;
            if (elapsed < QuietEnd)
                _calibrationMessage = $"1/3 静かにしてください\n残り {RemainingSeconds(QuietEnd, elapsed)} 秒";
            else if (elapsed < NormalStart)
                _calibrationMessage = "2/3 準備\n普段の声で話す";
            else if (elapsed < NormalEnd)
                _calibrationMessage = $"2/3 普段の声で話してください！\n残り {RemainingSeconds(NormalEnd, elapsed)} 秒";
            else if (elapsed < LoudStart)
                _calibrationMessage = "3/3 準備\n無理のない大きな声で";
            else
                _calibrationMessage = $"3/3 大きな声を出してください！\n残り {RemainingSeconds(LoudEnd, elapsed)} 秒";
            RefreshAutoCalibrationUI();
            yield return null;
        }

        if (!_isCalibrating) yield break;

        if (!_autoCalibration.TryCalculate(_voiceInput.VoiceThresholdDbfs, _voiceInput.LoudThresholdPercent,
            out float min, out float max, out float threshold, out string failureReason, out string diagnostics))
        {
            Debug.LogWarning("[#246 自動声量調整] 失敗: " + failureReason + " / " + diagnostics, this);
            FinishCalibration(failureReason + "\nもう一度お試しください");
            yield break;
        }

        if (!ApplyRange(min, max))
        {
            Debug.LogWarning("[#246 自動声量調整] 設定を反映できませんでした / " + diagnostics, this);
            FinishCalibration("設定を反映できませんでした\nもう一度お試しください");
            yield break;
        }

        // 全測定の成功と声量範囲の適用を確認した後にだけ、発話検出しきい値を変更・保存する。
        _voiceInput.SetVoiceThreshold(threshold);
        UserSettingsStore.SaveVoiceThresholdDbfs(threshold);
        Debug.Log("[#246 自動声量調整] 成功: " + diagnostics, this);
        FinishCalibration("調整完了\n設定を保存しました");
    }

    private double SecondsSinceStart(long ticks) => (ticks - _calibrationStartTicks) / (double)Stopwatch.Frequency;

    private static int RemainingSeconds(double end, double elapsed)
        => Mathf.Max(1, Mathf.CeilToInt((float)(end - elapsed)));

    private void HandlePreviewLevel(float dbfs, long blockEndTicks)
    {
        if (!_isCalibrating || blockEndTicks <= _calibrationStartTicks) return;
        // 取得時刻で区間を分ける。フレーム単位で同じ音量を重複して集計しない。
        if (blockEndTicks > _lastBlockEndTicks) _lastBlockEndTicks = blockEndTicks;
        double elapsed = SecondsSinceStart(blockEndTicks);
        if (elapsed <= QuietEnd) _autoCalibration.AddQuietSample(dbfs);
        else if (elapsed > NormalStart && elapsed <= NormalEnd) _autoCalibration.AddNormalSample(dbfs);
        else if (elapsed > LoudStart && elapsed <= LoudEnd) _autoCalibration.AddLoudSample(dbfs);
    }

    private void HandlePreviewCaptureRestarted()
    {
        if (_isCalibrating)
        {
            Debug.LogWarning("[#246 自動声量調整] マイクが再接続されました / " + _autoCalibration.GetDiagnostics(), this);
            CancelAutoCalibration();
            _calibrationMessage = "マイクが再接続されました\nもう一度お試しください";
            RefreshAutoCalibrationUI();
        }
    }

    private void CancelAutoCalibration()
    {
        if (!_isCalibrating) return;
        if (_calibrationRoutine != null) StopCoroutine(_calibrationRoutine);
        FinishCalibration("自動調整を中断しました");
    }

    private void FinishCalibration(string message)
    {
        _isCalibrating = false;
        _calibrationRoutine = null;
        _autoCalibration.Reset();
        _calibrationMessage = message;
        RefreshAutoCalibrationUI();
    }

    private void RefreshAutoCalibrationUI()
    {
        if (_autoCalibrationButtonLabel != null)
            _autoCalibrationButtonLabel.text = _isCalibrating ? "キャンセル" : "自動調整";
        if (_autoCalibrationStatus != null) _autoCalibrationStatus.text = _calibrationMessage;
        if (_minSlider != null) _minSlider.interactable = !_isCalibrating;
        if (_maxSlider != null) _maxSlider.interactable = !_isCalibrating;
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
        if (!_isReady || _isCalibrating) return;
        // 最大との差を保つ。最大が上限なら最小の方を止める。
        float min = Mathf.Min(value, SliderMaxDbfs - VoiceAbilityInput.MinRangeGapDb);
        float max = Mathf.Max(_max, min + VoiceAbilityInput.MinRangeGapDb);
        ApplyRange(min, max);
    }

    private void HandleMaxChanged(float value)
    {
        if (!_isReady || _isCalibrating) return;
        float max = Mathf.Max(value, SliderMinDbfs + VoiceAbilityInput.MinRangeGapDb);
        float min = Mathf.Min(_min, max - VoiceAbilityInput.MinRangeGapDb);
        ApplyRange(min, max);
    }

    private bool ApplyRange(float minDbfs, float maxDbfs)
    {
        if (_voiceInput == null || float.IsNaN(minDbfs) || float.IsNaN(maxDbfs) ||
            minDbfs < SliderMinDbfs || maxDbfs > SliderMaxDbfs ||
            maxDbfs - minDbfs < VoiceAbilityInput.MinRangeGapDb - 0.001f ||
            !_voiceInput.SetVoiceRange(minDbfs, maxDbfs))
            return false;

        _min = minDbfs;
        _max = maxDbfs;
        if (_minSlider != null) _minSlider.SetValueWithoutNotify(_min);
        if (_maxSlider != null) _maxSlider.SetValueWithoutNotify(_max);
        UserSettingsStore.SaveVoiceRangeDbfs(_min, _max);
        return true;
    }
}
