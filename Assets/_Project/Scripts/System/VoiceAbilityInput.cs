using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// 声から能力を発動する入口（ロジック）。マイクの音声を言葉の判定と声量の測定に渡し、
/// 言葉が判定できたら声量から仮のパッションを計算して AbilityActivator.TryActivate に渡す。
/// 表示は知らない。結果は VoiceHeard の知らせで出す。
/// </summary>
public class VoiceAbilityInput : MonoBehaviour
{
    private const float SilenceDbfs = -80f;
    private const string UnknownWord = "[unk]";

    [Tooltip("音声入力の設定（データ）")]
    [SerializeField] private VoiceSettings _settings;

    [Tooltip("言葉の対応表。限定する言葉はここから作る（AbilityActivator と同じもの）")]
    [SerializeField] private AbilityTable _abilityTable;

    [Tooltip("能力の入口。空ならこのオブジェクトから探す")]
    [SerializeField] private AbilityActivator _abilityActivator;

    [Tooltip("マイクの入力。空ならこのオブジェクトから探す")]
    [SerializeField] private MicrophoneSource _microphone;

    [Tooltip("通信専用。旧能力を発動せず、セッション開始後のみ認識する")]
    [SerializeField] private bool _isRecognitionOnly;

    private bool _isNetworkListening;
    public bool IsRecognitionOnly => _isRecognitionOnly;

    private readonly List<string> _extraWords = new List<string>();
    private VoiceMeter _meter;
    private VoiceMeter _previewMeter;
    private VoskKeywordRecognizer _recognizer;
    private float _normalDbfs;
    private float _shoutDbfs;
    private float? _thresholdOverride;

    /// <summary>発話を1回聞き取るたびに呼ばれる。能力が発動しなかった場合も届く。</summary>
    public event Action<VoiceHeard> Heard;

    /// <summary>直近のブロックの音量（dBFS）。</summary>
    public float LiveDbfs => _previewMeter != null ? _previewMeter.CurrentDbfs :
        _meter != null ? _meter.CurrentDbfs : SilenceDbfs;

    /// <summary>声が出ているとみなす音量（dBFS）。設定がなければ -35。</summary>
    public float VoiceThresholdDbfs => _thresholdOverride ?? (_settings != null ? _settings.VoiceThresholdDbfs : -35f);

    /// <summary>いまのパッション0%の音量（dBFS）。</summary>
    public float NormalDbfs => _normalDbfs;

    /// <summary>いまのパッション100%の音量（dBFS）。</summary>
    public float ShoutDbfs => _shoutDbfs;

    /// <summary>認識の準備ができているか。</summary>
    public bool IsRecognizerReady => _recognizer != null && _recognizer.IsReady;

    /// <summary>
    /// 対応表の言葉のほかに、限定認識へ言葉を足す。認識の準備（Start）より前に呼ぶこと。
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

    private void Start()
    {
        if (_isRecognitionOnly)
        {
            if (_microphone == null) _microphone = GetComponent<MicrophoneSource>();
            if (!_isNetworkListening && _previewMeter == null && _microphone != null)
                _microphone.enabled = false;
            return;
        }
        StartRecognition();
    }

    /// <summary>認識専用モードで、ルームごとに認識器・音量測定・マイクを初期化する。</summary>
    public void SetNetworkListening(bool enabled)
    {
        if (!_isRecognitionOnly || _isNetworkListening == enabled) return;
        if (enabled && !isActiveAndEnabled) return;
        if (enabled) SetMeterPreview(false);
        _isNetworkListening = enabled;
        if (enabled) StartRecognition();
        else StopRecognition();
    }

    /// <summary>認識専用モードの設定画面で、発話判定を行わずマイクの音量だけを測る。</summary>
    public void SetMeterPreview(bool enabled)
    {
        if (!_isRecognitionOnly) return;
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
            _microphone.enabled = true;
        }
        else
        {
            if (_previewMeter == null) return;
            if (_microphone != null)
            {
                _microphone.SamplesCaptured -= OnPreviewSamplesCaptured;
                if (!_isNetworkListening && _recognizer == null) _microphone.enabled = false;
            }
            _previewMeter = null;
        }
    }

    private void OnPreviewSamplesCaptured(float[] samples, int sampleRate, int channels)
    {
        if (_previewMeter == null) return;
        _previewMeter.Feed(samples);
        // 発話区間を蓄積しない。表示に使う直近の音量は残る。
        _previewMeter.Reset();
    }

    private void StartRecognition()
    {
        if (_recognizer != null) return;
        if (_settings == null || (!_isRecognitionOnly && _abilityTable == null))
        {
            Debug.LogWarning("[音声] VoiceSettings または AbilityTable が設定されていません。音声入力を使いません", this);
            return;
        }

        if (!_isRecognitionOnly && _abilityActivator == null)
        {
            _abilityActivator = GetComponent<AbilityActivator>();
        }

        if (_microphone == null)
        {
            _microphone = GetComponent<MicrophoneSource>();
        }

        if ((!_isRecognitionOnly && _abilityActivator == null) || _microphone == null)
        {
            Debug.LogWarning("[音声] AbilityActivator または MicrophoneSource が見つかりません。音声入力を使いません", this);
            return;
        }

        var words = new List<string>();
        if (!_isRecognitionOnly)
        {
            foreach (AbilityEntry entry in _abilityTable.Entries)
            {
                if (entry == null) continue;
                foreach (string keyword in entry.Keywords)
                {
                    if (!string.IsNullOrWhiteSpace(keyword)) words.Add(keyword);
                }
            }
        }

        words.AddRange(_extraWords);

        if (words.Count == 0)
        {
            Debug.LogWarning("[音声] 対応表に言葉がありません。音声入力を使いません", this);
            return;
        }

        _normalDbfs = _settings.NormalVoiceDbfs;
        _shoutDbfs = _settings.ShoutVoiceDbfs;
        _meter = new VoiceMeter(VoiceThresholdDbfs);
        _recognizer = new VoskKeywordRecognizer(
            Path.Combine(Application.streamingAssetsPath, _settings.ModelFolderName),
            words, VoiceThresholdDbfs, _settings.EndSilenceSeconds);
        _recognizer.Start();
        _microphone.SamplesCaptured += OnSamplesCaptured;
        if (_isRecognitionOnly) _microphone.enabled = true;
    }

    private void StopRecognition()
    {
        if (_microphone != null)
        {
            _microphone.SamplesCaptured -= OnSamplesCaptured;
            if (_isRecognitionOnly) _microphone.enabled = false;
        }
        _recognizer?.Dispose();
        _recognizer = null;
        _meter = null;
    }

    private void OnDisable()
    {
        SetMeterPreview(false);
        if (_isRecognitionOnly) SetNetworkListening(false);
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

        while (_recognizer != null && _recognizer.TryDequeueUtterance(out string text))
        {
            HandleUtterance(text);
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
    /// 実行中だけ、普通の声と大声の音量を差し替える（設定のデータは書き換えない）。
    /// 大声が普通の声以下のときは無視する。
    /// </summary>
    public bool SetBaseline(float normalDbfs, float shoutDbfs)
    {
        if (shoutDbfs <= normalDbfs)
        {
            return false;
        }

        _normalDbfs = normalDbfs;
        _shoutDbfs = shoutDbfs;
        return true;
    }

    private void OnSamplesCaptured(float[] samples, int sampleRate, int channels)
    {
        if (_meter == null || _recognizer == null) return;
        _meter.Feed(samples);
        _recognizer.Feed(samples, sampleRate, channels);
    }

    private void HandleUtterance(string text)
    {
        if (!_meter.TakeUtterance(out float dbfs, out float delaySeconds))
        {
            // 声量が取れなかった（取り出しの行き違いなど）ときは、直近の音量を使う。
            dbfs = _meter.CurrentDbfs;
            delaySeconds = 0f;
        }

        float passion = Mathf.InverseLerp(_normalDbfs, _shoutDbfs, dbfs);
        string keyword = RemoveWhitespace(text);
        bool activated = false;
        if (!_isRecognitionOnly && !text.Contains(UnknownWord))
        {
            activated = _abilityActivator.TryActivate(keyword, passion);
        }

        Heard?.Invoke(new VoiceHeard(keyword, dbfs, passion, delaySeconds, activated));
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
