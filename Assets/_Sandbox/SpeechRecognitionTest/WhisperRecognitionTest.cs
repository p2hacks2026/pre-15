using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using Whisper;

namespace P2Hacks.Sandbox.SpeechRecognition
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MicrophoneCapture))]
    public sealed class WhisperRecognitionTest : MonoBehaviour
    {
        private const int PreRollBlocks = 10;
        private const float MinimumSeconds = 0.15f;
        private const float TailPaddingSeconds = 0.1f;

        [SerializeField] private string _modelFileName = "ggml-tiny.bin";
        [SerializeField] private bool _useGpu;
        [SerializeField, Range(-70f, -5f)] private float _voiceThresholdDbfs = -32f;
        [SerializeField, Range(0.1f, 1f)] private float _endSilenceSeconds = 0.3f;
        [SerializeField, Range(1f, 15f)] private float _maxRecordingSeconds = 8f;
        [SerializeField] private bool _isAutoEnabled;

        private MicrophoneCapture _capture;
        private WhisperWrapper _whisper;
        private WhisperParams _parameters;
        private readonly List<float> _recorded = new List<float>();
        private readonly float[][] _preRoll = new float[PreRollBlocks][];
        private int _preRollWrite;
        private int _preRollCount;
        private int _sampleRate;
        private int _channels;
        private long _nextFrameIndex = -1;
        private bool _isRecording;
        private bool _isAutomaticRecording;
        private bool _isBusy;
        private bool _isReady;
        private int _generation;
        private int _speechStart;
        private int _lastVoiceEnd;
        private double _quietSeconds;
        private double _voicedSeconds;
        private string _status = "Loading model";
        private string _lastText = "";
        private string _lastMetrics = "";
        private string _lastFps = "";
        private string _modelPath = "";
        private double _baselineStart;
        private int _baselineStartFrame;
        private float _baselineFps;
        private int _skippedAttempts;

        private void OnEnable()
        {
            _capture = GetComponent<MicrophoneCapture>();
            _capture.SamplesCaptured += OnSamplesCaptured;
            _nextFrameIndex = -1;
            ResetBaselineWindow();
        }

        private void OnDisable()
        {
            if (_capture != null)
            {
                _capture.SamplesCaptured -= OnSamplesCaptured;
            }
            // 非同期推論自体は中断できないので、無効化前の結果を表示しない。
            _generation++;
            ClearRecording();
            ClearPreRoll();
        }

        private async void Start()
        {
            try
            {
                // 検証専用。Git管理外のLibraryにモデルを置く。
                if (string.IsNullOrWhiteSpace(_modelFileName) ||
                    Path.GetFileName(_modelFileName) != _modelFileName)
                {
                    _status = "Specify a model file name only";
                    return;
                }

                _modelPath = Path.GetFullPath(Path.Combine(
                    Application.dataPath, "..", "Library", "SpeechRecognitionModels", _modelFileName));
                if (!File.Exists(_modelPath))
                {
                    _status = "Model not found. Copy file and restart Play mode.";
                    Debug.LogWarning("音声認識モデルがありません: " + _modelPath, this);
                    return;
                }

                WhisperContextParams context = WhisperContextParams.GetDefaultParams();
                context.UseGpu = _useGpu;
                WhisperWrapper model = await WhisperWrapper.InitFromFileAsync(_modelPath, context);
                if (this == null)
                {
                    return;
                }

                if (model == null || !model.IsMultilingual)
                {
                    _status = "Multilingual model required";
                    Debug.LogError("日本語対応の多言語モデルを読み込めませんでした。", this);
                    return;
                }

                _whisper = model;
                _parameters = WhisperParams.GetDefaultParams();
                _parameters.Language = "ja";
                _parameters.Translate = false;
                _parameters.NoContext = true;
                _isReady = true;
                _status = "Ready";
                ResetBaselineWindow();
                Debug.Log("Whisper日本語認識の準備完了", this);
            }
            catch (Exception exception)
            {
                if (this != null)
                {
                    _status = "Model load failed: " + exception.Message;
                    Debug.LogException(exception, this);
                }
            }
        }

        private void Update()
        {
            if (!_capture.IsCapturing && _isRecording)
            {
                ClearRecording();
                ClearPreRoll();
                _status = "Recording cancelled: microphone stopped";
            }

            // 認識していない間の2秒平均FPSを簡易基準値として保持する。
            if (!_isReady || _isBusy)
            {
                ResetBaselineWindow();
                return;
            }
            double elapsed = Time.realtimeSinceStartupAsDouble - _baselineStart;
            if (elapsed >= 2.0)
            {
                _baselineFps = (float)((Time.frameCount - _baselineStartFrame) / elapsed);
                ResetBaselineWindow();
            }
        }

        private void ResetBaselineWindow()
        {
            _baselineStart = Time.realtimeSinceStartupAsDouble;
            _baselineStartFrame = Time.frameCount;
        }

        private void OnSamplesCaptured(float[] samples, int sampleRate, int channels, long firstFrameIndex)
        {
            if (!_isReady || sampleRate <= 0 || channels <= 0 || samples.Length % channels != 0)
            {
                return;
            }

            // 録音の再開や形式の変更をまたいだデータは結合しない。
            if (_nextFrameIndex >= 0 &&
                (_nextFrameIndex != firstFrameIndex || _sampleRate != sampleRate || _channels != channels))
            {
                ClearRecording();
                ClearPreRoll();
                _status = "Capture restarted";
            }
            _sampleRate = sampleRate;
            _channels = channels;
            _nextFrameIndex = firstFrameIndex + samples.Length / channels;

            if (_isBusy)
            {
                return;
            }

            VoiceVolumeAnalyzer.Analyze(samples, out float rms, out _);
            bool isVoice = VoiceVolumeAnalyzer.AmplitudeToDbfs(rms) >= _voiceThresholdDbfs;

            if (!_isRecording && _isAutoEnabled && isVoice)
            {
                BeginRecording(true);
            }

            if (!_isRecording)
            {
                RememberPreRoll(samples);
                return;
            }

            _recorded.AddRange(samples);
            double blockSeconds = (double)samples.Length / channels / sampleRate;

            if (_isAutomaticRecording)
            {
                if (isVoice)
                {
                    _voicedSeconds += blockSeconds;
                    _quietSeconds = 0.0;
                    _lastVoiceEnd = _recorded.Count;
                }
                else
                {
                    _quietSeconds += blockSeconds;
                }
            }
            else
            {
                _lastVoiceEnd = _recorded.Count;
            }

            double duration = (double)(_recorded.Count - _speechStart) / channels / sampleRate;
            if (_isAutomaticRecording && _quietSeconds >= _endSilenceSeconds)
            {
                FinishRecording(true);
            }
            else if (duration >= _maxRecordingSeconds)
            {
                FinishRecording(false);
            }
        }

        private void RememberPreRoll(float[] samples)
        {
            // マイク側の再利用配列はそのまま保持しない。
            if (_preRoll[_preRollWrite] == null || _preRoll[_preRollWrite].Length != samples.Length)
            {
                _preRoll[_preRollWrite] = new float[samples.Length];
            }
            Array.Copy(samples, _preRoll[_preRollWrite], samples.Length);
            _preRollWrite = (_preRollWrite + 1) % PreRollBlocks;
            _preRollCount = Mathf.Min(_preRollCount + 1, PreRollBlocks);
        }

        private void ClearPreRoll()
        {
            _preRollWrite = 0;
            _preRollCount = 0;
        }

        private void BeginRecording(bool isAutomatic)
        {
            ClearRecording();
            _isRecording = true;
            _isAutomaticRecording = isAutomatic;
            if (isAutomatic)
            {
                // 発話開始直前の約200msを認識用波形に含める。
                int first = (_preRollWrite - _preRollCount + PreRollBlocks) % PreRollBlocks;
                for (int i = 0; i < _preRollCount; i++)
                {
                    _recorded.AddRange(_preRoll[(first + i) % PreRollBlocks]);
                }
            }

            // RMS計測区間には発話前の予備波形を含めない。
            _speechStart = _recorded.Count;
            _lastVoiceEnd = _speechStart;
            ClearPreRoll();
            _status = isAutomatic ? "Auto recording" : "Manual recording";
        }

        private void ClearRecording()
        {
            _recorded.Clear();
            _isRecording = false;
            _isAutomaticRecording = false;
            _speechStart = 0;
            _lastVoiceEnd = 0;
            _quietSeconds = 0.0;
            _voicedSeconds = 0.0;
        }

        private void FinishRecording(bool detectedEnd)
        {
            if (!_isRecording || _isBusy)
            {
                return;
            }

            int sampleRate = _sampleRate;
            int channels = _channels;
            int speechCount = _lastVoiceEnd - _speechStart;
            double duration = sampleRate > 0 && channels > 0
                ? (double)speechCount / channels / sampleRate : 0.0;
            bool automatic = _isAutomaticRecording;
            double quietSeconds = detectedEnd ? _quietSeconds : -1.0;
            if (duration < MinimumSeconds || (automatic && _voicedSeconds < MinimumSeconds))
            {
                _skippedAttempts++;
                ClearRecording();
                _status = "Short input ignored";
                return;
            }

            // 発話単位のRMSとピークを計算。自動時は末尾の無音を含めない。
            double sumSquares = 0.0;
            float peak = 0f;
            for (int i = _speechStart; i < _lastVoiceEnd; i++)
            {
                float sample = _recorded[i];
                sumSquares += (double)sample * sample;
                peak = Mathf.Max(peak, Mathf.Abs(sample));
            }
            float rms = (float)Math.Sqrt(sumSquares / speechCount);

            int padding = automatic ? Mathf.RoundToInt(TailPaddingSeconds * sampleRate) * channels : 0;
            int length = Mathf.Min(_recorded.Count, _lastVoiceEnd + padding);
            float[] audio = new float[length];
            _recorded.CopyTo(0, audio, 0, length);

            ClearRecording();
            ClearPreRoll();
            _ = RecognizeAsync(audio, sampleRate, channels, duration, rms, peak, quietSeconds);
        }

        private async Task RecognizeAsync(float[] audio, int sampleRate, int channels,
            double duration, float rms, float peak, double quietSeconds)
        {
            _isBusy = true;
            _status = "Recognizing (new speech not accepted)";
            int generation = _generation;
            double started = Time.realtimeSinceStartupAsDouble;
            int startFrame = Time.frameCount;
            float baseline = _baselineFps;
            try
            {
                // 48kHz等の実際の入力形式を渡す。Whisper側でモノラル化・16kHz変換される。
                WhisperResult result = await _whisper.GetTextAsync(audio, sampleRate, channels, _parameters);
                if (this == null || generation != _generation)
                {
                    return;
                }

                double elapsed = Time.realtimeSinceStartupAsDouble - started;
                float inferenceFps = elapsed > 0.0 ? (float)((Time.frameCount - startFrame) / elapsed) : 0f;
                _lastText = result == null ? "(recognition failed)" :
                    string.IsNullOrWhiteSpace(result.Result) ? "(no text)" : result.Result.Trim();

                float rmsDbfs = VoiceVolumeAnalyzer.AmplitudeToDbfs(rms);
                float peakDbfs = VoiceVolumeAnalyzer.AmplitudeToDbfs(peak);
                string endLatency = quietSeconds >= 0.0
                    ? $"{quietSeconds + elapsed:F3}s (est.)" : "N/A";
                _lastMetrics = $"Speech: {duration:F2}s | RMS: {rmsDbfs:F1} dBFS | Peak: {peakDbfs:F1} dBFS\n" +
                    $"Inference: {elapsed:F3}s | End to result: {endLatency}";
                _lastFps = $"Idle FPS: {baseline:F1} | Inference FPS: {inferenceFps:F1}";
                _status = result == null ? "Recognition failed" : "Ready";

                // 音声そのものは保存しない。文字列と測定値だけを検証ログに出力する。
                Debug.Log($"[Whisper] {_lastText}\n{_lastMetrics}\n{_lastFps}", this);
            }
            catch (Exception exception)
            {
                if (this != null && generation == _generation)
                {
                    _status = "Recognition failed: " + exception.Message;
                    Debug.LogException(exception, this);
                }
            }
            finally
            {
                if (this != null)
                {
                    _isBusy = false;
                    ResetBaselineWindow();
                    if (generation != _generation && _isReady)
                    {
                        _status = "Ready";
                    }
                }
            }
        }

        private void OnGUI()
        {
            float width = Mathf.Min(520f, Screen.width - 24f);
            if (width < 120f)
            {
                return;
            }

            GUILayout.BeginArea(new Rect(12f, 188f, width, 304f), GUI.skin.box);
            GUILayout.Label("Whisper Japanese Recognition Test");
            GUILayout.Label("Status: " + _status);
            if (!_isReady)
            {
                GUILayout.Label("Model: Library/SpeechRecognitionModels/" + _modelFileName);
            }

            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && _isReady && _capture.IsCapturing && !_isBusy;
            GUILayout.BeginHorizontal();
            GUI.enabled = previousEnabled && _isReady && !_isBusy && !_isRecording;
            _isAutoEnabled = GUILayout.Toggle(_isAutoEnabled, "Auto recognition");
            GUI.enabled = previousEnabled && _isReady && _capture.IsCapturing && !_isBusy && !_isAutoEnabled;
            if (!_isRecording && GUILayout.Button("Start recording"))
            {
                BeginRecording(false);
            }
            else if (_isRecording && !_isAutomaticRecording && GUILayout.Button("Stop & recognize"))
            {
                FinishRecording(false);
            }
            GUILayout.EndHorizontal();
            GUI.enabled = previousEnabled && !_isRecording && !_isBusy;
            GUILayout.Label($"Auto threshold: {_voiceThresholdDbfs:F1} dBFS");
            _voiceThresholdDbfs = GUILayout.HorizontalSlider(_voiceThresholdDbfs, -70f, -5f);
            GUI.enabled = previousEnabled;

            GUILayout.Label($"Silence: {_endSilenceSeconds:F2}s | Short inputs ignored: {_skippedAttempts}");
            GUILayout.Label("Last result:");
            GUILayout.TextArea(_lastText, GUILayout.Height(46f));
            GUILayout.Label(_lastMetrics);
            GUILayout.Label(_lastFps);
            GUILayout.EndArea();
        }
    }
}
