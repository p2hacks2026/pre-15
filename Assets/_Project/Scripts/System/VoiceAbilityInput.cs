using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Unity.Profiling;
using Stopwatch = System.Diagnostics.Stopwatch;

/// <summary>
/// マイクの音声を認識し、声量と認識結果を VoiceHeard で通知する。
/// ゲームの判定や表示は行わない。
/// </summary>
public class VoiceAbilityInput : MonoBehaviour
{
    private static readonly ProfilerMarker CaptureAndFeed = new ProfilerMarker("VoiceLatency.CaptureAndFeed");
    private const float SilenceDbfs = -80f;

    [Tooltip("音声入力の設定（データ）")]
    [SerializeField] private VoiceSettings _settings;

    [Tooltip("マイクの入力。空ならこのオブジェクトから探す")]
    [SerializeField] private MicrophoneSource _microphone;

    private bool _isNetworkListening;

    private readonly List<string> _extraWords = new List<string>();
    private VoiceMeter _meter;
    private VoiceMeter _previewMeter;
    private VoskKeywordRecognizer _recognizer;
    private float? _rangeMinOverride;
    private float? _rangeMaxOverride;
    private float? _thresholdOverride;
    private ulong _recognitionSequence;

    /// <summary>発話を1回聞き取るたびに認識結果を通知する。</summary>
    public event Action<VoiceHeard> Heard;

    /// <summary>マイクテスト中に取得した音量と音声ブロック末尾の推定時刻（Stopwatch ticks）。</summary>
    public event Action<float, long> PreviewLevelCaptured;

    /// <summary>マイクテスト中にマイクが取得・再取得されたことを通知する。</summary>
    public event Action PreviewCaptureRestarted;

    /// <summary>発話認識ではなくマイクテスト用の入力を取得中か。</summary>
    public bool IsMeterPreviewActive => _previewMeter != null && _microphone != null && _microphone.IsCapturing;

    /// <summary>直近のブロックの音量（dBFS）。</summary>
    public float LiveDbfs => _previewMeter != null ? _previewMeter.CurrentDbfs :
        _meter != null ? _meter.CurrentDbfs : SilenceDbfs;

    /// <summary>声が出ているとみなす音量（dBFS）。設定がなければ -35。</summary>
    public float VoiceThresholdDbfs => _thresholdOverride ?? (_settings != null ? _settings.VoiceThresholdDbfs : -35f);

    /// <summary>声量0%にあたる音量（dBFS）。ロビーで設定した値があればそれ、なければ設定アセットの値。</summary>
    public float VoiceRangeMinDbfs => _rangeMinOverride ?? (_settings != null ? _settings.NormalVoiceDbfs : -28f);

    /// <summary>声量100%にあたる音量（dBFS）。ロビーで設定した値があればそれ、なければ設定アセットの値。</summary>
    public float VoiceRangeMaxDbfs => _rangeMaxOverride ?? (_settings != null ? _settings.ShoutVoiceDbfs : -14f);

    /// <summary>いまの声量（0〜1）。範囲の最小〜最大で換算する。</summary>
    public float LivePassion => Mathf.InverseLerp(VoiceRangeMinDbfs, VoiceRangeMaxDbfs, LiveDbfs);

    /// <summary>普通の声と大声の境目（声量%）。設定アセットの値。なければ 75。</summary>
    public float LoudThresholdPercent => _settings != null ? _settings.LoudThresholdPercent : 75f;

    public float MaxGimmickIntervalSeconds => _settings != null
        ? _settings.MaxGimmickIntervalSeconds : VoiceSettings.DefaultMaxGimmickIntervalSeconds;

    /// <summary>範囲の最小と最大の最低の差（dB）。逆転・同値を防ぐ。</summary>
    public const float MinRangeGapDb = 3f;

    /// <summary>ルームの発話判定のために、マイクを聞いている最中か。</summary>
    public bool IsListening => _isNetworkListening && _recognizer != null;

    /// <summary>認識の準備ができているか。</summary>
    public bool IsRecognizerReady => _recognizer != null && _recognizer.IsReady;

    /// <summary>
    /// 限定認識へ言葉を登録する。認識の開始前に呼ぶこと。
    /// 準備後に呼ぶと警告を出して無視する。
    /// </summary>
    public void AddExtraWords(IEnumerable<string> words)
    {
        if (words == null)
        {
            return;
        }

        if (_recognizer != null)
        {
            Debug.LogWarning("[音声] 認識の開始後に言葉は足せません。Start より前に呼んでください", this);
            return;
        }

        foreach (string word in words)
        {
            if (!string.IsNullOrWhiteSpace(word))
            {
                _extraWords.Add(word);
            }
        }
    }

    /// <summary>認識器を開始する前に、確定した語彙へ差し替える。</summary>
    public bool SetRecognitionWords(IReadOnlyList<string> words)
    {
        if (_recognizer != null || words == null) return false;
        _extraWords.Clear();
        AddExtraWords(words);
        return true;
    }

    /// <summary>マイクを起動せず、認識と同じモデルで名前を検証する。</summary>
    public System.Threading.Tasks.Task<bool> CanRegisterWordAsync(string word)
    {
        if (_settings == null) return System.Threading.Tasks.Task.FromResult(false);
        string modelPath = Path.Combine(Application.streamingAssetsPath, _settings.ModelFolderName);
        return System.Threading.Tasks.Task.Run(() =>
        {
            IntPtr model = IntPtr.Zero;
            try
            {
                if (!File.Exists(Path.Combine(modelPath, "graph", "HCLr.fst")) ||
                    !File.Exists(Path.Combine(modelPath, "graph", "Gr.fst")) ||
                    File.Exists(Path.Combine(modelPath, "graph", "HCLG.fst"))) return false;
                model = VoskNative.vosk_model_new(modelPath);
                return VoskKeywordRecognizer.CanRecognizePhrase(model, word);
            }
            finally
            {
                if (model != IntPtr.Zero) VoskNative.vosk_model_free(model);
            }
        });
    }

    private void Start()
    {
        if (_microphone == null) _microphone = GetComponent<MicrophoneSource>();
        if (!_isNetworkListening && _previewMeter == null && _microphone != null)
            _microphone.enabled = false;
    }

    /// <summary>ルームごとに認識器・音量測定・マイクを初期化する。</summary>
    public void SetNetworkListening(bool enabled)
    {
        if (_isNetworkListening == enabled) return;
        if (enabled && !isActiveAndEnabled) return;
        if (enabled) SetMeterPreview(false);
        _isNetworkListening = enabled;
        if (enabled) StartRecognition();
        else StopRecognition();
    }

    /// <summary>設定画面で、発話判定を行わずマイクの音量だけを測る。</summary>
    public void SetMeterPreview(bool enabled)
    {
        if (enabled)
        {
            if (!isActiveAndEnabled || _isNetworkListening || _recognizer != null || _previewMeter != null) return;
            if (_microphone == null) _microphone = GetComponent<MicrophoneSource>();
            if (_microphone == null)
            {
                Debug.LogWarning("[音声] マイク測定用の MicrophoneSource がありません。", this);
                return;
            }
            _previewMeter = new VoiceMeter(VoiceThresholdDbfs);
            _microphone.SamplesCaptured += OnPreviewSamplesCaptured;
            _microphone.CaptureStarted += OnCaptureStarted;
            _microphone.enabled = true;
        }
        else
        {
            if (_previewMeter == null) return;
            if (_microphone != null)
            {
                _microphone.SamplesCaptured -= OnPreviewSamplesCaptured;
                _microphone.CaptureStarted -= OnCaptureStarted;
                if (!_isNetworkListening && _recognizer == null) _microphone.enabled = false;
            }
            _previewMeter = null;
        }
    }

    /// <summary>マイクが取り直されたら、取り直し前の音声と音量の蓄積を捨てる。</summary>
    private void OnCaptureStarted()
    {
        _meter?.Reset();
        _previewMeter?.Reset();
        _recognizer?.DiscardPending();
        if (_previewMeter != null) PreviewCaptureRestarted?.Invoke();
    }

    private void OnPreviewSamplesCaptured(float[] samples, int sampleRate, int channels)
    {
        if (_previewMeter == null) return;
        _previewMeter.Feed(samples);
        // 発話区間を蓄積しない。表示に使う直近の音量は残る。
        float dbfs = _previewMeter.CurrentDbfs;
        _previewMeter.Reset();
        PreviewLevelCaptured?.Invoke(dbfs, _microphone.LastBlockEndTicks);
    }

    private void StartRecognition()
    {
        if (_recognizer != null) return;
        if (_settings == null)
        {
            Debug.LogWarning("[音声] VoiceSettings が設定されていません。音声入力を使いません", this);
            return;
        }

        if (_microphone == null)
        {
            _microphone = GetComponent<MicrophoneSource>();
        }

        if (_microphone == null)
        {
            Debug.LogWarning("[音声] MicrophoneSource が見つかりません。音声入力を使いません", this);
            return;
        }

        if (_extraWords.Count == 0)
        {
            Debug.LogWarning("[音声] 認識する言葉が登録されていません。音声入力を使いません", this);
            return;
        }

        _meter = new VoiceMeter(VoiceThresholdDbfs);
        _recognizer = new VoskKeywordRecognizer(
            Path.Combine(Application.streamingAssetsPath, _settings.ModelFolderName),
            _extraWords, VoiceThresholdDbfs, _settings.EndSilenceSeconds);
        _recognizer.Start();
        _microphone.SamplesCaptured += OnSamplesCaptured;
        _microphone.CaptureStarted += OnCaptureStarted;
        _microphone.enabled = true;
    }

    private void StopRecognition()
    {
        if (_microphone != null)
        {
            _microphone.SamplesCaptured -= OnSamplesCaptured;
            _microphone.CaptureStarted -= OnCaptureStarted;
            _microphone.enabled = false;
        }
        _recognizer?.Dispose();
        _recognizer = null;
        _meter = null;
    }

    private void OnDisable()
    {
        SetMeterPreview(false);
        SetNetworkListening(false);
    }

    private void OnDestroy()
    {
        SetMeterPreview(false);
        StopRecognition();
    }

    private void Update()
    {
        if (_recognizer == null)
        {
            return;
        }

        while (_recognizer.TryDequeueMessage(out string message))
        {
            Debug.LogWarning("[音声] " + message, this);
        }

        while (_recognizer != null && _recognizer.TryDequeueUtterance(out string text, out var timing, out var parts))
        {
            ulong recognitionId = ++_recognitionSequence;
            bool measure = timing.Session != 0 && timing.Session == VoskKeywordRecognizer.LatencySession && timing.PublishedTicks != 0;
            if (measure)
            {
                long now = Stopwatch.GetTimestamp();
                double mainMs = VoskKeywordRecognizer.Milliseconds(now - timing.PublishedTicks);
                double totalMs = timing.LastVoiceTicks == 0 ? -1 :
                    VoskKeywordRecognizer.Milliseconds(now - timing.LastVoiceTicks);
                Debug.Log($"[音声遅延] 認識 word={text} total={totalMs:F1}ms silence={timing.SilenceMs:F1}ms " +
                    $"capture={timing.CaptureMs:F1}ms queue={timing.QueueMs:F1}ms accept={timing.AcceptMs:F1}ms " +
                    $"final={timing.FinalMs:F1}ms main={mainMs:F1}ms peakCapture={timing.PeakCaptureMs:F1}ms " +
                    $"peakQueue={timing.PeakQueueMs:F1}ms peakBlocks={timing.PeakBlocks} " +
                    $"end={(timing.NativeEnd ? "Vosk" : "Silence")} frame={Time.unscaledDeltaTime * 1000f:F1}ms " +
                    $"recognitionId={recognitionId} splitCount={parts?.Length ?? 0}", this);
            }
            HandleUtterance(text, parts, recognitionId, measure);
        }
    }

    /// <summary>
    /// 実行中だけ、声が出ているとみなす音量（dBFS、-80〜0）を差し替える（設定のデータは書き換えない）。
    /// 開始前に呼んでも、開始時にこの値を使う。
    /// </summary>
    public void SetVoiceThreshold(float dbfs)
    {
        _thresholdOverride = Mathf.Clamp(dbfs, -80f, 0f);
        _meter?.SetVoiceThreshold(_thresholdOverride.Value);
        _previewMeter?.SetVoiceThreshold(_thresholdOverride.Value);
        _recognizer?.SetVoiceThreshold(_thresholdOverride.Value);
    }

    /// <summary>
    /// 実行中だけ、声量の最小（0%）と最大（100%）の音量（dBFS）を差し替える（設定のデータは書き換えない）。
    /// 認識の再開後も保たれる。最大が最小より MinRangeGapDb 以上大きくないときは無視して false。
    /// </summary>
    public bool SetVoiceRange(float minDbfs, float maxDbfs)
    {
        if (float.IsNaN(minDbfs) || float.IsNaN(maxDbfs) || maxDbfs - minDbfs < MinRangeGapDb - 0.001f)
        {
            return false;
        }

        _rangeMinOverride = Mathf.Clamp(minDbfs, -80f, 0f);
        _rangeMaxOverride = Mathf.Clamp(maxDbfs, -80f, 0f);
        return true;
    }

    private void OnSamplesCaptured(float[] samples, int sampleRate, int channels)
    {
        using var profile = VoskKeywordRecognizer.IsLatencyMeasurementEnabled ? CaptureAndFeed.Auto() : default;
        if (_meter == null || _recognizer == null) return;
        _meter.Feed(samples);
        _recognizer.Feed(samples, sampleRate, channels, _microphone.LastBlockEndTicks, _meter.CurrentDbfs);
    }

    private void HandleUtterance(string text, VoskKeywordRecognizer.UtterancePart[] parts,
        ulong recognitionId, bool measure)
    {
        if (_meter == null || _recognizer == null) return;
        if (!_meter.TakeUtterance(out float dbfs, out float delaySeconds))
        {
            // 単発・分離不能の場合は、従来と同じ音量取得とフォールバックを使う。
            dbfs = _meter.CurrentDbfs;
            delaySeconds = 0f;
        }

        if (parts == null || parts.Length < 2)
        {
            NotifyUtterance(RemoveWhitespace(text), dbfs, delaySeconds, recognitionId, 1, 1, measure);
            return;
        }

        VoskKeywordRecognizer source = _recognizer;
        for (int i = 0; i < parts.Length; i++)
        {
            // 通知の途中で認識器が停止・切り替えされた場合は残りを送らない。
            if (_recognizer != source || !_isNetworkListening) break;
            var part = parts[i];
            float delay = (float)Math.Max(0.0, (Stopwatch.GetTimestamp() - part.EndTicks) /
                (double)Stopwatch.Frequency);
            NotifyUtterance(part.Text, part.Dbfs, delay, recognitionId, i + 1, parts.Length, measure);
        }
    }

    private void NotifyUtterance(string word, float dbfs, float delaySeconds,
        ulong recognitionId, int partIndex, int partCount, bool measure)
    {
        float passion = Mathf.InverseLerp(VoiceRangeMinDbfs, VoiceRangeMaxDbfs, dbfs);
        var heard = Heard;
        if (heard == null) return;
        if (measure && VoskKeywordRecognizer.IsLatencyMeasurementEnabled)
        {
            Debug.Log(FormattableString.Invariant(
                $"[音声遅延] 通知 word={word} recognitionId={recognitionId} partIndex={partIndex} partCount={partCount} dbfs={dbfs:F1} passion={passion:F3} partDelay={delaySeconds * 1000f:F1}ms"), this);
        }
        heard.Invoke(new VoiceHeard(word, dbfs, passion, delaySeconds));
    }

    private static string RemoveWhitespace(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (!char.IsWhiteSpace(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }
}
