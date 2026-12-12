using System;
using UnityEngine;
using Unity.Profiling;
using Stopwatch = System.Diagnostics.Stopwatch;

/// <summary>
/// マイクの音を一定間隔で取り出して知らせる（入力）。判定や音量の計算はしない。
/// 後でボイスチャットの音声に差し替えるときは、この部分だけを置き換える。
/// </summary>
[DisallowMultipleComponent]
public class MicrophoneSource : MonoBehaviour
{
    private static readonly ProfilerMarker MicrophonePoll = new ProfilerMarker("VoiceLatency.MicrophonePoll");
    private const int BufferSeconds = 10;
    private const int BlockMilliseconds = 20;
    private const double SampleTimeoutSeconds = 5.0;
    private const double RetryIntervalSeconds = 1.0;
    private const double DeviceCheckIntervalSeconds = 1.0;

    [Tooltip("使うマイクの名前。空なら一覧の先頭を使う")]
    [SerializeField] private string _deviceName = "";

    [Tooltip("要求するサンプルレート（実際は端末に合わせて変わる）")]
    [SerializeField, Min(1)] private int _requestedSampleRate = 16000;

    private AudioClip _clip;
    private string _activeDevice;
    private string _deviceSignature;
    private double _nextDeviceCheckAt;
    private float[] _samples;
    private int _blockFrames;
    private int _readPosition;
    private int _previousWritePosition;
    private double _lastPollTime;
    private double _lastProgressTime;
    private double _retryAt;
    private bool _hasReceivedSamples;
    private string _lastFailureMessage;

    /// <summary>
    /// 約20ms分の音声が取れるたびに呼ばれる（引数: 波形、サンプルレート、チャンネル数）。
    /// 配列は使い回すので、受け取る側はその場で読むか、必要ならコピーする。
    /// </summary>
    public event Action<float[], int, int> SamplesCaptured;

    /// <summary>マイクの取得に成功するたびに呼ばれる（最初の開始と、切断・切り替え後の復旧を含む）。</summary>
    public event Action CaptureStarted;

    /// <summary>マイクを取得できているか。</summary>
    public bool IsCapturing => _clip != null;

    // 直近のブロック末尾が録音された推定時刻。マイクの内部遅延は含まない。
    internal long LastBlockEndTicks { get; private set; }

    private void OnEnable()
    {
        StartCapture();
    }

    private void OnDisable()
    {
        ReleaseCapture();
    }

    private void StartCapture()
    {
        try
        {
            string[] devices = Microphone.devices;
            if (devices.Length == 0)
            {
                FailCapture("マイクが見つかりません");
                return;
            }

            // 空のときは一覧の先頭（OSの既定）を使う。指定が見つからなければ先頭へ切り替える。
            string deviceName = string.IsNullOrEmpty(_deviceName) ? devices[0] : _deviceName;
            if (Array.IndexOf(devices, deviceName) < 0)
            {
                Debug.LogWarning("[音声] 指定したマイクが見つからないため、先頭のマイクを使います: " + deviceName, this);
                deviceName = devices[0];
            }

            if (Microphone.IsRecording(deviceName))
            {
                FailCapture("マイクがすでに使われています");
                return;
            }

            Microphone.GetDeviceCaps(deviceName, out int minRate, out int maxRate);
            int rate = Mathf.Max(1, _requestedSampleRate);
            if (minRate > 0)
            {
                rate = Mathf.Max(rate, minRate);
            }

            if (maxRate > 0)
            {
                rate = Mathf.Min(rate, maxRate);
            }

            _clip = Microphone.Start(deviceName, true, BufferSeconds, rate);
            if (_clip == null)
            {
                FailCapture("マイクを開始できません");
                return;
            }

            _blockFrames = Mathf.Max(1, _clip.frequency * BlockMilliseconds / 1000);
            if (_clip.frequency <= 0 || _clip.channels <= 0 || _clip.samples <= _blockFrames)
            {
                FailCapture("マイクの音声形式が不正です");
                return;
            }

            _activeDevice = deviceName;
            _deviceSignature = string.Join("|", devices);
            _nextDeviceCheckAt = Time.realtimeSinceStartupAsDouble + DeviceCheckIntervalSeconds;
            _lastFailureMessage = null;
            _samples = new float[_blockFrames * _clip.channels];
            _readPosition = 0;
            _previousWritePosition = 0;
            _hasReceivedSamples = false;
            _lastPollTime = Time.realtimeSinceStartupAsDouble;
            _lastProgressTime = _lastPollTime;
            Debug.Log($"[音声] マイク入力を開始: {deviceName} / {_clip.frequency} Hz / {_clip.channels} ch", this);
            CaptureStarted?.Invoke();
        }
        catch (Exception exception)
        {
            FailCapture("マイクのエラー: " + exception.Message);
        }
    }

    private void ReleaseCapture()
    {
        if (_clip != null)
        {
            AudioClip clip = _clip;
            _clip = null;
            try
            {
                Microphone.End(_activeDevice);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[音声] マイク停止時のエラー: " + exception.Message, this);
            }

            Destroy(clip);
        }

        _samples = null;
        _hasReceivedSamples = false;
        LastBlockEndTicks = 0;
    }

    private void Update()
    {
        bool measure = VoskKeywordRecognizer.IsLatencyMeasurementEnabled;
        using var profile = measure ? MicrophonePoll.Auto() : default;
        double now = Time.realtimeSinceStartupAsDouble;
        if (!IsCapturing)
        {
            // 取得に失敗したら、一定間隔で取り直す。
            if (now >= _retryAt)
            {
                StartCapture();
            }

            return;
        }

        if (now >= _nextDeviceCheckAt)
        {
            _nextDeviceCheckAt = now + DeviceCheckIntervalSeconds;
            if (HasDeviceChanged())
            {
                FailCapture("マイクの構成が変わったため取り直します");
                // すぐ取り直す。
                _retryAt = now;
                return;
            }
        }

        // 長く止まったあとは古い波形を捨てて取り直す。
        if (now - _lastPollTime >= BufferSeconds / 2.0)
        {
            FailCapture("マイク入力が中断しました");
            return;
        }

        _lastPollTime = now;

        int writePosition;
        bool isRecording;
        try
        {
            writePosition = Microphone.GetPosition(_activeDevice);
            isRecording = Microphone.IsRecording(_activeDevice);
        }
        catch (Exception exception)
        {
            FailCapture("マイクの位置を取得できません: " + exception.Message);
            return;
        }

        if (writePosition < 0 || writePosition >= _clip.samples)
        {
            FailCapture("マイクの位置が不正です");
            return;
        }

        if (writePosition != _previousWritePosition)
        {
            _lastProgressTime = now;
            _previousWritePosition = writePosition;
        }

        if (now - _lastProgressTime >= SampleTimeoutSeconds)
        {
            FailCapture("マイクから音が来ません。許可と接続を確認してください");
            return;
        }

        if (_hasReceivedSamples && !isRecording)
        {
            FailCapture("マイクの録音が止まりました");
            return;
        }

        long pollTicks = Stopwatch.GetTimestamp();
        int available = (writePosition - _readPosition + _clip.samples) % _clip.samples;
        while (IsCapturing && available >= _blockFrames)
        {
            try
            {
                if (!_clip.GetData(_samples, _readPosition))
                {
                    FailCapture("マイクの音声を読めません");
                    return;
                }
            }
            catch (Exception exception)
            {
                FailCapture("マイクの音声読み取りに失敗: " + exception.Message);
                return;
            }

            _readPosition = (_readPosition + _blockFrames) % _clip.samples;
            available -= _blockFrames;
            _hasReceivedSamples = true;
            LastBlockEndTicks = pollTicks - (long)(available * (double)Stopwatch.Frequency / _clip.frequency);
            SamplesCaptured?.Invoke(_samples, _clip.frequency, _clip.channels);
        }
    }

    /// <summary>使用中のマイクが無くなった、または既定（先頭）のマイクが変わったか。</summary>
    private bool HasDeviceChanged()
    {
        string[] devices = Microphone.devices;
        string signature = string.Join("|", devices);
        if (signature == _deviceSignature)
        {
            return false;
        }

        _deviceSignature = signature;
        if (Array.IndexOf(devices, _activeDevice) < 0)
        {
            return true;
        }

        // 指定がないときは既定のマイクに追従する。
        return string.IsNullOrEmpty(_deviceName) && devices.Length > 0 && devices[0] != _activeDevice;
    }

    private void FailCapture(string message)
    {
        ReleaseCapture();
        _retryAt = Time.realtimeSinceStartupAsDouble + RetryIntervalSeconds;

        // 同じ原因の警告が毎秒出続けないようにする。
        if (_lastFailureMessage != message)
        {
            Debug.LogWarning("[音声] " + message, this);
            _lastFailureMessage = message;
        }
    }
}
