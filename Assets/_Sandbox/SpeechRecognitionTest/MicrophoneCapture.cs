using System;
using UnityEngine;

namespace P2Hacks.Sandbox.SpeechRecognition
{
    [DisallowMultipleComponent]
    public sealed class MicrophoneCapture : MonoBehaviour
    {
        private const int BufferSeconds = 10;
        private const int BlockMilliseconds = 20;
        private const double SampleTimeoutSeconds = 5.0;
        private const double RetryIntervalSeconds = 1.0;

        [SerializeField] private string _deviceName = "";
        [SerializeField, Min(1)] private int _requestedSampleRate = 16000;

        private AudioClip _clip;
        private float[] _samples;
        private int _blockFrames;
        private int _readPosition;
        private int _previousWritePosition;
        private long _nextFrameIndex;
        private double _lastPollTime;
        private double _lastProgressTime;
        private bool _hasReceivedSamples;
        private bool _isCaptureRequested;
        private double _retryAt;
        private string _lastFailureMessage;

        // 配列は再利用する。購読側は同期的に読み取り、保持が必要ならコピーする。
        // 引数はPCM波形（チャンネル交互配置）、サンプルレート、チャンネル数、先頭フレーム番号。
        public event Action<float[], int, int, long> SamplesCaptured;

        public bool IsCapturing => _clip != null;
        public string DeviceName { get; private set; } = "";
        public int SampleRate => _clip != null ? _clip.frequency : 0;
        public int Channels => _clip != null ? _clip.channels : 0;
        public string Status { get; private set; } = "Stopped";

        private void OnEnable()
        {
            StartCapture();
        }

        private void OnDisable()
        {
            StopCapture();
        }

        public bool StartCapture()
        {
            if (!isActiveAndEnabled)
            {
                return false;
            }

            _isCaptureRequested = true;
            if (IsCapturing)
            {
                return true;
            }

            DeviceName = "";
            try
            {
                string[] devices = Microphone.devices;
                if (devices.Length == 0)
                {
                    FailCapture("No microphone found");
                    return false;
                }

                // 未指定なら一覧の先頭を使う。指定時は実在する名前だけを受け付ける。
                DeviceName = string.IsNullOrEmpty(_deviceName) ? devices[0] : _deviceName;
                if (Array.IndexOf(devices, DeviceName) < 0)
                {
                    FailCapture("Microphone not found: " + DeviceName);
                    return false;
                }

                if (Microphone.IsRecording(DeviceName))
                {
                    FailCapture("Microphone is already recording");
                    return false;
                }

                Microphone.GetDeviceCaps(DeviceName, out int minRate, out int maxRate);
                int rate = Mathf.Max(1, _requestedSampleRate);
                if (minRate > 0)
                {
                    rate = Mathf.Max(rate, minRate);
                }
                if (maxRate > 0)
                {
                    rate = Mathf.Min(rate, maxRate);
                }

                _clip = Microphone.Start(DeviceName, true, BufferSeconds, rate);
                if (_clip == null)
                {
                    FailCapture("Microphone start failed");
                    return false;
                }

                // デバイスによって要求レートと実際のレートが異なる場合がある。
                _blockFrames = Mathf.Max(1, _clip.frequency * BlockMilliseconds / 1000);
                if (_clip.frequency <= 0 || _clip.channels <= 0 || _clip.samples <= _blockFrames)
                {
                    FailCapture("Invalid microphone audio format");
                    return false;
                }

                _samples = new float[_blockFrames * _clip.channels];
                _readPosition = 0;
                _previousWritePosition = 0;
                _nextFrameIndex = 0;
                _hasReceivedSamples = false;
                _lastPollTime = Time.realtimeSinceStartupAsDouble;
                _lastProgressTime = _lastPollTime;
                Status = "Waiting for samples";
                Debug.Log($"マイク入力を開始: {DeviceName} / {SampleRate} Hz / {Channels} ch", this);
                return true;
            }
            catch (Exception exception)
            {
                FailCapture("Microphone error: " + exception.Message);
                return false;
            }
        }

        public void StopCapture()
        {
            // 明示的な停止と無効化では自動再開しない。
            _isCaptureRequested = false;
            ReleaseCapture();
            _lastFailureMessage = null;
            Status = "Stopped";
        }

        private void ReleaseCapture()
        {
            if (_clip != null)
            {
                AudioClip clip = _clip;
                _clip = null;
                try
                {
                    Microphone.End(DeviceName);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("マイク停止時のエラー: " + exception.Message, this);
                }
                Destroy(clip);
            }

            _samples = null;
            _hasReceivedSamples = false;
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (!IsCapturing)
            {
                // デバイスの復帰やOSの録音許可を待ち、一定間隔で再試行する。
                if (_isCaptureRequested && now >= _retryAt)
                {
                    StartCapture();
                }
                return;
            }

            // 長い停止の後はリングバッファの周回回数を特定できないため、古い波形を破棄して録音を再開する。
            if (now - _lastPollTime >= BufferSeconds / 2.0)
            {
                FailCapture("Capture interrupted");
                return;
            }
            _lastPollTime = now;

            int writePosition;
            bool isRecording;
            try
            {
                writePosition = Microphone.GetPosition(DeviceName);
                isRecording = Microphone.IsRecording(DeviceName);
            }
            catch (Exception exception)
            {
                FailCapture("Microphone polling failed: " + exception.Message);
                return;
            }
            if (writePosition < 0 || writePosition >= _clip.samples)
            {
                FailCapture("Microphone position unavailable");
                return;
            }

            if (writePosition != _previousWritePosition)
            {
                _lastProgressTime = now;
                _previousWritePosition = writePosition;
            }
            if (now - _lastProgressTime >= SampleTimeoutSeconds)
            {
                FailCapture("No microphone samples; check permission or device");
                return;
            }
            if (_hasReceivedSamples && !isRecording)
            {
                FailCapture("Microphone recording stopped");
                return;
            }

            // サンプル位置はフレーム単位。末尾から先頭への周回にも対応する。
            int available = (writePosition - _readPosition + _clip.samples) % _clip.samples;
            while (IsCapturing && available >= _blockFrames)
            {
                // AudioClip.GetData は配列がクリップ末尾をまたぐ場合、先頭に折り返す。
                try
                {
                    if (!_clip.GetData(_samples, _readPosition))
                    {
                        FailCapture("Failed to read microphone audio");
                        return;
                    }
                }
                catch (Exception exception)
                {
                    FailCapture("Audio read failed: " + exception.Message);
                    return;
                }

                long firstFrameIndex = _nextFrameIndex;
                _nextFrameIndex += _blockFrames;
                _readPosition = (_readPosition + _blockFrames) % _clip.samples;
                available -= _blockFrames;
                if (!_hasReceivedSamples && _lastFailureMessage != null)
                {
                    Debug.Log("マイク入力が復帰しました。", this);
                    _lastFailureMessage = null;
                }
                _hasReceivedSamples = true;
                Status = "Recording";
                SamplesCaptured?.Invoke(_samples, SampleRate, Channels, firstFrameIndex);
            }
        }

        private void FailCapture(string message)
        {
            ReleaseCapture();
            _retryAt = Time.realtimeSinceStartupAsDouble + RetryIntervalSeconds;
            Status = _isCaptureRequested ? "Retrying: " + message : message;
            // 同じ原因による再試行のログが毎秒出続けないようにする。
            if (_lastFailureMessage != message)
            {
                Debug.LogWarning("マイク入力エラー: " + Status, this);
                _lastFailureMessage = message;
            }
        }
    }
}
