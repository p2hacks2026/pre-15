using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Whisper;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace P2Hacks.Sandbox.SpeechRecognition
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MicrophoneCapture))]
    public sealed class SpeechRecognitionBenchmark : MonoBehaviour
    {
        private const int Rate = 16000;
        private const int ChunkSize = 320;
        private const string NativeLibrary = "libvosk";
        private static readonly string[] Phrases = { "来るなー！", "死にたくない！", "おすわり！" };
        private static readonly string[] OtherPhrases = { "こんにちは", "宝箱を見つけた", "右に行こう" };
        // 認識候補と能力キーワードの表記揺れを検証前に固定する。
        private static readonly string[][] CommandVariants =
        {
            new[] { "来るな", "くるな", "来るなぁ", "くるなぁ", "来るなあ", "くるなあ" },
            new[] { "死にたくない", "しにたくない", "死にたく無い" },
            new[] { "おすわり", "お座り", "お坐り" }
        };
        private static readonly string[] Conditions =
        {
            "Normal", "Quiet", "Loud", "Fast", "Silence", "Keyboard", "Game sound", "Other speech"
        };

        [SerializeField] private string _whisperModelName = "ggml-tiny.bin";
        [SerializeField] private string _voskModelName = "vosk-model-small-ja-0.22";
        [SerializeField] private bool _useGpu;
        [SerializeField] private bool _compareWhisper;
        [SerializeField] private bool _isEndpointComparison = true;
        [SerializeField, Range(3f, 8f)] private float _recordSeconds = 4f;
        [SerializeField, Range(-70f, -5f)] private float _voiceThresholdDbfs = -45f;
        [SerializeField, Range(0.1f, 1f)] private float _endSilenceSeconds = 0.3f;

        private MicrophoneCapture _capture;
        private readonly List<float> _audio = new List<float>();
        private bool _isRecording;
        private bool _isRunning;
        private int _phraseIndex;
        private int _conditionIndex;
        private int _trialNumber;
        private int _sampleRate;
        private int _channels;
        private int _targetFrames;
        private long _nextFrame;
        private double _recordStarted;
        private float _idleFps;
        private double _idleStarted;
        private int _idleFrame;
        private string _status = "Ready";
        private string _csvPath;
        private string _modelsRoot;
        private string _summary = "";
        private CancellationTokenSource _cancellation;
        private WhisperWrapper _whisper;
        private string _loadedWhisperPath;
        private bool _loadedGpu;
        private Vector2 _scroll;

        private sealed class Trial
        {
            public int Number;
            public string Expected;
            public string Prompt;
            public string Condition;
            public bool CompareWhisper;
            public bool CompareEndpoints;
            public string WhisperModel;
            public string VoskModel;
            public bool UseGpu;
            public float Threshold;
            public float Silence;
            public int SourceRate;
            public int Channels;
            public float IdleFps;
            public short[] Pcm;
            public double[] VoiceBlockEnds;
            public int WhisperLength;
            public double? VoiceEndSeconds;
            public double? VoiceDuration;
            public float Rms;
            public float Peak;
        }

        private sealed class Measurement
        {
            public string Text = "";
            public string Error = "";
            public string Finalization = "";
            public int NaturalSegments;
            public string Grammar = "";
            public readonly List<string> CommandHits = new List<string>();
            public int NaturalCommandHits;
            public int RmsSegments;
            public int ForcedCommandHits;
            public readonly List<string> EndpointCommandHits = new List<string>();
            public double? LastEndpointCommandAt;
            public double? EndpointSilenceSeconds;
            public double? ProcessingSeconds;
            public double? ReplayDelaySeconds;
            public double? ReplayFps;
            public double? ReplayWindowSeconds;
        }

        [Serializable]
        private struct VoskJson
        {
            public string text;
        }

        private void OnEnable()
        {
            _capture = GetComponent<MicrophoneCapture>();
            _capture.SamplesCaptured += OnSamplesCaptured;
            _modelsRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "SpeechRecognitionModels"));
            InvalidateIdleWindow();
        }

        private void OnDisable()
        {
            if (_capture != null)
            {
                _capture.SamplesCaptured -= OnSamplesCaptured;
            }
            _isRecording = false;
            _audio.Clear();
            _cancellation?.Cancel();
            _status = "Stopped";
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_isRecording && (!_capture.IsCapturing || now - _recordStarted > _recordSeconds + 5.0))
            {
                AbortRecording("Recording interrupted; retry the trial");
            }

            if (_isRecording || _isRunning)
            {
                return;
            }

            double elapsed = now - _idleStarted;
            if (elapsed >= 2.0)
            {
                _idleFps = (float)((Time.frameCount - _idleFrame) / elapsed);
                ResetIdleWindow();
            }
        }

        private void ResetIdleWindow()
        {
            _idleStarted = Time.realtimeSinceStartupAsDouble;
            _idleFrame = Time.frameCount;
        }

        private void InvalidateIdleWindow()
        {
            _idleFps = 0f;
            ResetIdleWindow();
        }

        private void BeginRecording()
        {
            if (_isRecording || _isRunning || _idleFps <= 0f || !_capture.IsCapturing ||
                _capture.SampleRate <= 0 || _capture.Channels <= 0)
            {
                return;
            }

            _audio.Clear();
            _sampleRate = _capture.SampleRate;
            _channels = _capture.Channels;
            _targetFrames = Mathf.RoundToInt(_recordSeconds * _sampleRate);
            _nextFrame = -1;
            _recordStarted = Time.realtimeSinceStartupAsDouble;
            _isRecording = true;
            _status = "Recording - speak now, then remain quiet";
        }

        private void AbortRecording(string reason)
        {
            _isRecording = false;
            _audio.Clear();
            _status = reason;
            InvalidateIdleWindow();
        }

        private void OnSamplesCaptured(float[] samples, int sampleRate, int channels, long firstFrameIndex)
        {
            if (!_isRecording)
            {
                return;
            }
            if (sampleRate != _sampleRate || channels != _channels || samples.Length % channels != 0 ||
                (_nextFrame >= 0 && firstFrameIndex != _nextFrame))
            {
                AbortRecording("Microphone restarted; retry the trial");
                return;
            }

            // マイクの再利用配列を保持せず、録音区間のサンプルだけコピーする。
            int frames = samples.Length / channels;
            _nextFrame = firstFrameIndex + frames;
            int remaining = _targetFrames - _audio.Count / channels;
            int copyCount = Math.Min(remaining, frames) * channels;
            if (copyCount == samples.Length)
            {
                _audio.AddRange(samples);
            }
            else
            {
                for (int i = 0; i < copyCount; i++)
                {
                    _audio.Add(samples[i]);
                }
            }

            if (_audio.Count / channels < _targetFrames)
            {
                return;
            }

            _isRecording = false;
            float[] recording = _audio.ToArray();
            _audio.Clear();
            Trial trial = new Trial
            {
                Number = ++_trialNumber,
                Expected = _conditionIndex >= 4 ? "" : Phrases[_phraseIndex],
                Prompt = _conditionIndex == 7 ? OtherPhrases[_phraseIndex] :
                    _conditionIndex >= 4 ? "" : Phrases[_phraseIndex],
                Condition = Conditions[_conditionIndex],
                CompareWhisper = _compareWhisper,
                CompareEndpoints = _isEndpointComparison,
                WhisperModel = _whisperModelName,
                VoskModel = _voskModelName,
                UseGpu = _useGpu,
                Threshold = _voiceThresholdDbfs,
                Silence = _endSilenceSeconds,
                SourceRate = _sampleRate,
                Channels = _channels,
                IdleFps = _idleFps
            };
            _ = RunTrialAsync(trial, recording);
        }

        private static void PrepareTrial(Trial trial, float[] recording)
        {
            // 約20ms区間のRMSから発話の開始・終了を推定する。真の発話時刻ではない。
            int frames = recording.Length / trial.Channels;
            int blockFrames = Math.Max(1, trial.SourceRate / 50);
            int firstVoice = -1;
            int lastVoice = -1;
            List<double> voiceBlockEnds = new List<double>();
            for (int start = 0; start < frames; start += blockFrames)
            {
                int end = Math.Min(frames, start + blockFrames);
                double sum = 0.0;
                for (int i = start * trial.Channels; i < end * trial.Channels; i++)
                {
                    sum += (double)recording[i] * recording[i];
                }
                double rms = Math.Sqrt(sum / ((end - start) * trial.Channels));
                if (ToDbfs(rms) >= trial.Threshold)
                {
                    if (firstVoice < 0)
                    {
                        firstVoice = start;
                    }
                    lastVoice = end;
                    voiceBlockEnds.Add(end / (double)trial.SourceRate);
                }
            }
            trial.VoiceBlockEnds = voiceBlockEnds.ToArray();

            // 認識用の波形は両候補で同じ16kHz・モノラルPCMに統一する。
            trial.Pcm = VoskRecognitionTest.ConvertToPcm16(recording, trial.SourceRate, trial.Channels);
            trial.WhisperLength = trial.Pcm.Length;

            // 無音・環境音は録音全体を測定。発話では閾値から推定した区間の音量を測る。
            bool hasVoice = (trial.Expected.Length > 0 || trial.Condition == "Other speech") &&
                firstVoice >= 0 && lastVoice > firstVoice;
            int metricStart = hasVoice ? firstVoice : 0;
            int metricEnd = hasVoice ? lastVoice : frames;
            double square = 0.0;
            float peak = 0f;
            for (int i = metricStart * trial.Channels; i < metricEnd * trial.Channels; i++)
            {
                float value = recording[i];
                square += (double)value * value;
                peak = Math.Max(peak, Math.Abs(value));
            }
            trial.Rms = (float)Math.Sqrt(square / ((metricEnd - metricStart) * trial.Channels));
            trial.Peak = peak;

            if (hasVoice)
            {
                trial.VoiceDuration = (lastVoice - firstVoice) / (double)trial.SourceRate;
                double voiceEnd = lastVoice / (double)trial.SourceRate;
                double cutoff = voiceEnd + trial.Silence;
                // 末尾の無音が十分ある場合だけ確定遅延を推定する。
                if (cutoff <= trial.Pcm.Length / (double)Rate)
                {
                    trial.VoiceEndSeconds = voiceEnd;
                    trial.WhisperLength = Math.Min(trial.Pcm.Length, Math.Max(1, (int)Math.Ceiling(cutoff * Rate)));
                }
            }
        }

        private async Task RunTrialAsync(Trial trial, float[] recording)
        {
            _isRunning = true;
            _cancellation = new CancellationTokenSource();
            CancellationToken token = _cancellation.Token;

            try
            {
                _status = "Preparing shared recording";
                await Task.Run(() => PrepareTrial(trial, recording), token);
                token.ThrowIfCancellationRequested();

                if (trial.CompareEndpoints)
                {
                    await RunEndpointComparisonAsync(trial, token);
                    return;
                }

                Measurement free;
                Measurement comparison;
                string comparisonName = trial.CompareWhisper ? "Whisper" : "Vosk keyword";
                // 実行順の偏りを減らし、同じ録音で自由認識と限定認識を比較する。
                if (trial.Number % 2 == 1)
                {
                    _status = "Vosk free: loading / replay";
                    free = await MeasureVoskAsync(trial, false, token);
                    _status = comparisonName + ": loading / replay";
                    comparison = trial.CompareWhisper
                        ? await MeasureWhisperAsync(trial, token)
                        : await MeasureVoskAsync(trial, true, token);
                }
                else
                {
                    _status = comparisonName + ": loading / replay";
                    comparison = trial.CompareWhisper
                        ? await MeasureWhisperAsync(trial, token)
                        : await MeasureVoskAsync(trial, true, token);
                    _status = "Vosk free: loading / replay";
                    free = await MeasureVoskAsync(trial, false, token);
                }

                token.ThrowIfCancellationRequested();
                if (this == null || !isActiveAndEnabled)
                {
                    return;
                }
                SaveTrial(trial, free, comparison);
                _summary = FormatResult("Vosk free", trial, free) + "\n\n" + FormatResult(comparisonName, trial, comparison);
                _status = "Trial saved: " + trial.Number;
                Debug.Log("[Speech Benchmark] #" + trial.Number + "\n" + _summary + "\nCSV: " + _csvPath, this);
            }
            catch (OperationCanceledException)
            {
                // Playモードを終了した試行はCSVに書き込まない。
            }
            catch (Exception exception)
            {
                if (this != null && isActiveAndEnabled)
                {
                    _status = "Benchmark error: " + exception.Message;
                    Debug.LogException(exception, this);
                }
            }
            finally
            {
                _cancellation.Dispose();
                _cancellation = null;
                _isRunning = false;
                if (this != null && isActiveAndEnabled)
                {
                    InvalidateIdleWindow();
                }
            }
        }

        private async Task RunEndpointComparisonAsync(Trial trial, CancellationToken token)
        {
            // 3方式を同一の録音・語彙・音量閾値で比較し、実行順を試行ごとにずらす。
            string[] modes = { "keyword", "keyword_rms_030", "keyword_rms_020" };
            string[] names = { "Vosk standard", "Vosk silence 0.3s", "Vosk silence 0.2s" };
            double?[] thresholds = { null, 0.3, 0.2 };
            Measurement[] results = new Measurement[modes.Length];
            for (int i = 0; i < modes.Length; i++)
            {
                int index = (trial.Number - 1 + i) % modes.Length;
                _status = names[index] + ": loading / replay";
                results[index] = await MeasureVoskAsync(trial, true, token, thresholds[index]);
            }
            token.ThrowIfCancellationRequested();
            if (this == null || !isActiveAndEnabled)
            {
                return;
            }

            EnsureCsvPath();
            StringBuilder rows = new StringBuilder();
            StringBuilder summary = new StringBuilder();
            for (int i = 0; i < modes.Length; i++)
            {
                rows.AppendLine(CsvRow(trial, results[i], "Vosk", trial.VoskModel, "0", modes[i]));
                if (i > 0)
                {
                    summary.AppendLine().AppendLine();
                }
                summary.Append(FormatResult(names[i], trial, results[i]));
            }
            File.AppendAllText(_csvPath, rows.ToString(), new UTF8Encoding(false));
            _summary = summary.ToString();
            _status = "Trial saved: " + trial.Number;
            Debug.Log("[Speech Benchmark] #" + trial.Number + "\n" + _summary + "\nCSV: " + _csvPath, this);
        }

        private async Task<Measurement> MeasureWhisperAsync(Trial trial, CancellationToken token)
        {
            Measurement result = new Measurement();
            try
            {
                string path = ModelPath(trial.WhisperModel);
                if (!File.Exists(path))
                {
                    throw new FileNotFoundException("Whisper model not found: " + path);
                }

                if (_whisper == null || _loadedWhisperPath != path || _loadedGpu != trial.UseGpu)
                {
                    WhisperContextParams context = WhisperContextParams.GetDefaultParams();
                    context.UseGpu = trial.UseGpu;
                    _whisper = await WhisperWrapper.InitFromFileAsync(path, context);
                    if (_whisper == null || !_whisper.IsMultilingual)
                    {
                        _whisper = null;
                        throw new InvalidOperationException("Multilingual Whisper model required");
                    }
                    _loadedWhisperPath = path;
                    _loadedGpu = trial.UseGpu;
                }
                token.ThrowIfCancellationRequested();

                WhisperParams parameters = WhisperParams.GetDefaultParams();
                parameters.Language = "ja";
                parameters.Translate = false;
                parameters.NoContext = true;
                float[] pcm = new float[trial.WhisperLength];
                for (int i = 0; i < pcm.Length; i++)
                {
                    pcm[i] = trial.Pcm[i] / 32768f;
                }

                // 実際の発話区間と同じ録音を再生する時間を待ってからバッチ認識する。
                // 音は再生せず、マイクへ二重入力もしない。
                int startFrame = Time.frameCount;
                Stopwatch replay = Stopwatch.StartNew();
                await DelayUntilAsync(replay, pcm.Length / (double)Rate, token);

                Stopwatch processing = Stopwatch.StartNew();
                WhisperResult recognized = await _whisper.GetTextAsync(pcm, Rate, 1, parameters);
                double inference = processing.Elapsed.TotalSeconds;
                double recognizedAt = replay.Elapsed.TotalSeconds;
                token.ThrowIfCancellationRequested();
                if (recognized == null)
                {
                    throw new InvalidOperationException("Whisper returned no result object");
                }

                result.Text = recognized.Result?.Trim() ?? "";
                AddCommandHit(result, result.Text, false);
                result.ProcessingSeconds = inference;
                result.Finalization = trial.VoiceEndSeconds.HasValue ? "Threshold + silence" : "Recorded clip end";
                if (trial.VoiceEndSeconds.HasValue && result.Text.Length > 0)
                {
                    result.ReplayDelaySeconds = recognizedAt - trial.VoiceEndSeconds.Value;
                }

                // 両候補で最低限同じ録音時間をFPS計測窓にする。
                await DelayUntilAsync(replay, trial.Pcm.Length / (double)Rate, token);
                SetReplayFps(result, startFrame, replay.Elapsed.TotalSeconds);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                result.Error = exception.GetType().Name + ": " + exception.Message;
            }
            return result;
        }

        private async Task<Measurement> MeasureVoskAsync(Trial trial, bool useKeywords, CancellationToken token,
            double? endpointSilenceSeconds = null)
        {
            Measurement result = new Measurement { EndpointSilenceSeconds = endpointSilenceSeconds };
            IntPtr model = IntPtr.Zero;
            try
            {
                if ((Application.platform != RuntimePlatform.WindowsEditor &&
                     Application.platform != RuntimePlatform.WindowsPlayer) || IntPtr.Size != 8)
                {
                    throw new PlatformNotSupportedException("Vosk benchmark requires Windows x64");
                }

                string path = ModelPath(trial.VoskModel);
                if (!Directory.Exists(Path.Combine(path, "am")) || !Directory.Exists(Path.Combine(path, "conf")))
                {
                    throw new DirectoryNotFoundException("Vosk model not found: " + path);
                }

                // 固定グラフのモデルでは語彙限定APIを呼ばず、比較不能として明示する。
                if (useKeywords &&
                    (File.Exists(Path.Combine(path, "graph", "HCLG.fst")) ||
                     !File.Exists(Path.Combine(path, "graph", "HCLr.fst")) ||
                     !File.Exists(Path.Combine(path, "graph", "Gr.fst"))))
                {
                    throw new InvalidOperationException("Model does not support runtime grammar (HCLr.fst / Gr.fst required)");
                }

                // モデル読み込みは認識時間やFPS計測に含めない。
                model = await Task.Run(() =>
                {
                    vosk_set_log_level(-1);
                    return vosk_model_new(path);
                });
                if (model == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Vosk model load failed");
                }
                token.ThrowIfCancellationRequested();

                IntPtr loadedModel = model;
                // モデル内の語彙を調べ、辞書に存在する分割だけで認識候補を構築する。
                string grammar = useKeywords
                    ? await Task.Run(() => BuildGrammar(loadedModel), token)
                    : "";
                token.ThrowIfCancellationRequested();
                result.Grammar = grammar;
                int startFrame = Time.frameCount;
                Stopwatch window = Stopwatch.StartNew();
                result = await Task.Run(() => ReplayVosk(loadedModel, trial, grammar, token, endpointSilenceSeconds), token);
                token.ThrowIfCancellationRequested();
                SetReplayFps(result, startFrame, window.Elapsed.TotalSeconds);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                result.Error = exception.GetType().Name + ": " + exception.Message;
            }
            finally
            {
                if (model != IntPtr.Zero)
                {
                    IntPtr loadedModel = model;
                    await Task.Run(() => vosk_model_free(loadedModel));
                }
            }
            return result;
        }

        private static string BuildGrammar(IntPtr model)
        {
            // 未知語を拒否できないモデルでは、誤発動の評価を正しく行えない。
            if (vosk_model_find_word(model, "[unk]") <= 0)
            {
                throw new InvalidOperationException("Model vocabulary has no [unk] token");
            }

            List<string> phrases = new List<string>();
            for (int i = 0; i < CommandVariants.Length; i++)
            {
                bool hasPhrase = false;
                foreach (string variant in CommandVariants[i])
                {
                    string tokenized = TokenizePhrase(model, variant);
                    if (tokenized != null)
                    {
                        hasPhrase = true;
                        if (!phrases.Contains(tokenized))
                        {
                            phrases.Add(tokenized);
                        }
                    }
                }
                if (!hasPhrase)
                {
                    throw new InvalidOperationException("Command missing from model vocabulary: " + Phrases[i]);
                }
            }
            // [unk]を候補に含め、対象外の発言を特定の能力へ強制的に寄せない。
            phrases.Add("[unk]");
            return "[\"" + string.Join("\",\"", phrases) + "\"]";
        }

        private static string TokenizePhrase(IntPtr model, string phrase)
        {
            // 日本語の辞書は単語間の空白が必要。全体の語数が最少になる辞書内分割を探す。
            string[] best = new string[phrase.Length + 1];
            int[] counts = new int[phrase.Length + 1];
            best[phrase.Length] = "";
            for (int start = phrase.Length - 1; start >= 0; start--)
            {
                counts[start] = int.MaxValue;
                for (int end = phrase.Length; end > start; end--)
                {
                    if (best[end] == null)
                    {
                        continue;
                    }
                    string word = phrase.Substring(start, end - start);
                    if (vosk_model_find_word(model, word) <= 0)
                    {
                        continue;
                    }
                    int count = counts[end] + 1;
                    if (count < counts[start])
                    {
                        counts[start] = count;
                        best[start] = word + (best[end].Length > 0 ? " " + best[end] : "");
                    }
                }
            }
            return best[0];
        }

        private static Measurement ReplayVosk(IntPtr model, Trial trial, string grammar, CancellationToken token,
            double? endpointSilenceSeconds)
        {
            IntPtr recognizer = grammar.Length == 0
                ? vosk_recognizer_new(model, Rate)
                : vosk_recognizer_new_grm(model, Rate, grammar);
            if (recognizer == IntPtr.Zero)
            {
                throw new InvalidOperationException("Vosk recognizer creation failed");
            }

            try
            {
                Measurement result = new Measurement
                {
                    Grammar = grammar,
                    EndpointSilenceSeconds = endpointSilenceSeconds
                };
                List<string> segments = new List<string>();
                short[] chunk = new short[ChunkSize];
                Stopwatch replay = Stopwatch.StartNew();
                double processingSeconds = 0.0;
                double? lastEndpointAt = null;
                int voiceBlockIndex = 0;
                double? lastVoiceAt = null;

                // 同じ録音を20msずつ、実時間に合わせてVoskへ流す。
                // 自由認識と限定認識の両方で同じ全録音を送り、Vosk自身の終了判定を待つ。
                for (int offset = 0; offset < trial.Pcm.Length; offset += ChunkSize)
                {
                    int count = Math.Min(ChunkSize, trial.Pcm.Length - offset);
                    double audioTime = (offset + count) / (double)Rate;
                    WaitUntil(replay, audioTime, token);
                    Array.Copy(trial.Pcm, offset, chunk, 0, count);

                    // 現時点までに入力された元波形のRMSだけを参照し、未来の発話終了時刻は使わない。
                    while (voiceBlockIndex < trial.VoiceBlockEnds.Length &&
                           trial.VoiceBlockEnds[voiceBlockIndex] <= audioTime + 0.0000001)
                    {
                        lastVoiceAt = trial.VoiceBlockEnds[voiceBlockIndex++];
                    }

                    Stopwatch process = Stopwatch.StartNew();
                    int accepted = vosk_recognizer_accept_waveform_s(recognizer, chunk, count);
                    if (accepted < 0)
                    {
                        throw new InvalidOperationException("Vosk waveform processing failed");
                    }
                    // Vosk標準が先に確定した場合はそれを採用し、それ以外ではRMS無音時間で早期確定する。
                    bool isRmsEndpoint = accepted == 0 && endpointSilenceSeconds.HasValue &&
                        lastVoiceAt.HasValue && audioTime - lastVoiceAt.Value + 0.0000001 >= endpointSilenceSeconds.Value;
                    if (accepted == 1 || isRmsEndpoint)
                    {
                        string text = ReadVoskText(isRmsEndpoint
                            ? vosk_recognizer_final_result(recognizer)
                            : vosk_recognizer_result(recognizer));
                        double recognizedAt = replay.Elapsed.TotalSeconds;
                        if (text.Length > 0)
                        {
                            segments.Add(text);
                            AddCommandHit(result, text, accepted == 1);
                            if (accepted == 1)
                            {
                                result.NaturalSegments++;
                            }
                            else
                            {
                                result.RmsSegments++;
                            }
                            lastEndpointAt = recognizedAt;
                            string command = CanonicalCommand(text);
                            if (command.Length > 0)
                            {
                                result.EndpointCommandHits.Add(command);
                                result.LastEndpointCommandAt = recognizedAt;
                            }
                        }
                        // final_result後も次のaccept_waveformでVoskが再初期化される。
                        // 一度確定した発話を無音中に繰り返し確定しない。
                        lastVoiceAt = null;
                    }
                    processingSeconds += process.Elapsed.TotalSeconds;
                }

                Stopwatch finish = Stopwatch.StartNew();
                string remaining = ReadVoskText(vosk_recognizer_final_result(recognizer));
                processingSeconds += finish.Elapsed.TotalSeconds;
                if (remaining.Length > 0)
                {
                    segments.Add(remaining);
                    AddCommandHit(result, remaining, false);
                    result.ForcedCommandHits = CanonicalCommand(remaining).Length > 0 ? 1 : 0;
                }

                result.Text = string.Join(" ", segments);
                result.ProcessingSeconds = processingSeconds;
                result.Finalization = remaining.Length > 0 ? "Forced at clip end" :
                    result.RmsSegments > 0 && result.NaturalSegments > 0 ? "Mixed endpoints" :
                    result.RmsSegments > 0 ? "RMS silence endpoint" :
                    result.NaturalSegments > 0 ? "Natural endpoint" : "No text";

                // 録音末尾での強制確定を除く、最後の文字列確定までの従来指標。
                if (remaining.Length == 0 && lastEndpointAt.HasValue && trial.VoiceEndSeconds.HasValue &&
                    lastEndpointAt.Value >= trial.VoiceEndSeconds.Value)
                {
                    result.ReplayDelaySeconds = lastEndpointAt.Value - trial.VoiceEndSeconds.Value;
                }
                return result;
            }
            finally
            {
                vosk_recognizer_free(recognizer);
            }
        }

        private static string ReadVoskText(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero)
            {
                return "";
            }
            string json = Marshal.PtrToStringUTF8(pointer);
            if (string.IsNullOrEmpty(json))
            {
                return "";
            }
            return JsonUtility.FromJson<VoskJson>(json).text?.Trim() ?? "";
        }

        private static async Task DelayUntilAsync(Stopwatch clock, double seconds, CancellationToken token)
        {
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                token.ThrowIfCancellationRequested();
                int delay = Math.Max(1, Math.Min(30, (int)Math.Ceiling((seconds - clock.Elapsed.TotalSeconds) * 1000.0)));
                await Task.Delay(delay, token);
            }
            token.ThrowIfCancellationRequested();
        }

        private static void WaitUntil(Stopwatch clock, double seconds, CancellationToken token)
        {
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                token.ThrowIfCancellationRequested();
                int delay = Math.Max(1, Math.Min(10, (int)Math.Ceiling((seconds - clock.Elapsed.TotalSeconds) * 1000.0)));
                Thread.Sleep(delay);
            }
            token.ThrowIfCancellationRequested();
        }

        private static void SetReplayFps(Measurement result, int startFrame, double seconds)
        {
            if (seconds > 0.0)
            {
                result.ReplayWindowSeconds = seconds;
                result.ReplayFps = (Time.frameCount - startFrame) / seconds;
            }
        }

        private string ModelPath(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name || name == "." || name == "..")
            {
                throw new ArgumentException("Specify a model file or folder name only");
            }
            return Path.Combine(_modelsRoot, name);
        }

        private static double ToDbfs(double amplitude)
        {
            return amplitude <= 0.0 ? -80.0 : Math.Max(-80.0, Math.Min(0.0, 20.0 * Math.Log10(amplitude)));
        }

        private static string NormalizeText(string value)
        {
            StringBuilder normalized = new StringBuilder();
            foreach (char c in (value ?? "").Normalize(NormalizationForm.FormKC))
            {
                // 空白・句読点・長音の有無は検証上の表記揺れとして扱う。
                if (!char.IsWhiteSpace(c) && !char.IsPunctuation(c) && c != 'ー')
                {
                    normalized.Append(c);
                }
            }
            return normalized.ToString();
        }

        private static bool IsCorrect(Trial trial, Measurement result)
        {
            if (result.Error.Length > 0)
            {
                return false;
            }

            // 無発話条件では空白以外の出力が1文字でもあれば誤認識として記録する。
            if (trial.Expected.Length == 0)
            {
                return string.IsNullOrWhiteSpace(result.Text);
            }

            string expected = NormalizeText(trial.Expected);
            string actual = NormalizeText(result.Text);
            if (actual == expected)
            {
                return true;
            }

            // Issue #29のキーワードに合わせ、事前に定義した読みの表記揺れだけ許容する。
            return (expected == "来るな" && actual == "くるな") ||
                   (expected == "死にたくない" && actual == "しにたくない") ||
                   (expected == "おすわり" && actual == "お座り");
        }

        private static string CanonicalCommand(string text)
        {
            string normalized = NormalizeText(text);
            for (int i = 0; i < CommandVariants.Length; i++)
            {
                foreach (string variant in CommandVariants[i])
                {
                    if (normalized == NormalizeText(variant))
                    {
                        return NormalizeText(Phrases[i]);
                    }
                }
            }
            return "";
        }

        private static void AddCommandHit(Measurement result, string text, bool isNatural)
        {
            // 未知語を含む結果・余計な文章はキーワード全体に一致しない限り発動候補にしない。
            string command = CanonicalCommand(text);
            if (command.Length == 0)
            {
                return;
            }
            result.CommandHits.Add(command);
            if (isNatural)
            {
                result.NaturalCommandHits++;
            }
        }

        private static bool IsCommandCorrect(Trial trial, Measurement result)
        {
            if (result.Error.Length > 0)
            {
                return false;
            }
            if (trial.Expected.Length == 0)
            {
                return result.CommandHits.Count == 0;
            }
            return result.CommandHits.Count == 1 &&
                result.CommandHits[0] == CanonicalCommand(trial.Expected);
        }

        private static bool IsEndpointCommandCorrect(Trial trial, Measurement result)
        {
            if (result.Error.Length > 0)
            {
                return false;
            }
            if (trial.Expected.Length == 0)
            {
                return result.EndpointCommandHits.Count == 0;
            }
            return result.EndpointCommandHits.Count == 1 &&
                result.EndpointCommandHits[0] == CanonicalCommand(trial.Expected);
        }

        private static double? EndpointCommandDelay(Trial trial, Measurement result)
        {
            // 負の値も保持する。RMSから推定した発話終了より先に確定したことを示す。
            if (trial.Expected.Length > 0 && IsEndpointCommandCorrect(trial, result) &&
                trial.VoiceEndSeconds.HasValue && result.LastEndpointCommandAt.HasValue)
            {
                return result.LastEndpointCommandAt.Value - trial.VoiceEndSeconds.Value;
            }
            return null;
        }

        private void EnsureCsvPath()
        {
            if (string.IsNullOrEmpty(_csvPath))
            {
                string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "SpeechRecognitionBenchmark"));
                Directory.CreateDirectory(directory);
                _csvPath = Path.Combine(directory, "Results_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) +
                    "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".csv");
                File.WriteAllText(_csvPath,
                    "trial,engine,model,gpu_requested,condition,expected,text,correct,processing_sec,replay_delay_est_sec," +
                    "finalization,natural_segments,idle_fps,replay_fps,replay_window_sec,fps_drop_pct,source_hz,channels," +
                    "record_sec,whisper_input_sec,voice_end_est_sec,voice_duration_est_sec,rms_dbfs,peak_dbfs,threshold_dbfs," +
                    "silence_sec,error,mode,prompt,command_correct,command_hits,natural_command_hits,false_activation,grammar," +
                    "endpoint_silence_sec,rms_segments,endpoint_command_hits,endpoint_command_correct," +
                    "endpoint_command_delay_est_sec,endpoint_false_activation,forced_command_hits\n", new UTF8Encoding(true));
            }
        }

        private void SaveTrial(Trial trial, Measurement free, Measurement comparison)
        {
            EnsureCsvPath();
            string rows = CsvRow(trial, free, "Vosk", trial.VoskModel, "0", "free") + "\n" +
                (trial.CompareWhisper
                    ? CsvRow(trial, comparison, "Whisper", trial.WhisperModel, trial.UseGpu ? "1" : "0", "batch")
                    : CsvRow(trial, comparison, "Vosk", trial.VoskModel, "0", "keyword")) + "\n";
            File.AppendAllText(_csvPath, rows, new UTF8Encoding(false));
        }

        private static string CsvRow(Trial trial, Measurement result, string engine, string model, string gpu, string mode)
        {
            double? drop = trial.IdleFps > 0f && result.ReplayFps.HasValue
                ? (trial.IdleFps - result.ReplayFps.Value) / trial.IdleFps * 100.0 : (double?)null;
            string[] cells =
            {
                trial.Number.ToString(CultureInfo.InvariantCulture), engine, model, gpu,
                trial.Condition, trial.Expected, result.Text, IsCorrect(trial, result) ? "1" : "0",
                Number(result.ProcessingSeconds), Number(result.ReplayDelaySeconds), result.Finalization,
                result.NaturalSegments.ToString(CultureInfo.InvariantCulture), Number(trial.IdleFps > 0f ? trial.IdleFps : (double?)null),
                Number(result.ReplayFps), Number(result.ReplayWindowSeconds), Number(drop),
                trial.SourceRate.ToString(CultureInfo.InvariantCulture), trial.Channels.ToString(CultureInfo.InvariantCulture),
                Number(trial.Pcm.Length / (double)Rate), Number(trial.WhisperLength / (double)Rate),
                Number(trial.VoiceEndSeconds), Number(trial.VoiceDuration), Number(ToDbfs(trial.Rms)), Number(ToDbfs(trial.Peak)),
                Number(trial.Threshold), Number(trial.Silence), result.Error, mode, trial.Prompt,
                result.Error.Length == 0 ? (IsCommandCorrect(trial, result) ? "1" : "0") : "",
                string.Join(" | ", result.CommandHits),
                engine == "Vosk" && result.Error.Length == 0
                    ? result.NaturalCommandHits.ToString(CultureInfo.InvariantCulture) : "",
                trial.Expected.Length == 0 && result.Error.Length == 0
                    ? (result.CommandHits.Count > 0 ? "1" : "0") : "",
                result.Grammar,
                Number(result.EndpointSilenceSeconds),
                engine == "Vosk" && result.Error.Length == 0
                    ? result.RmsSegments.ToString(CultureInfo.InvariantCulture) : "",
                string.Join(" | ", result.EndpointCommandHits),
                engine == "Vosk" && result.Error.Length == 0
                    ? (IsEndpointCommandCorrect(trial, result) ? "1" : "0") : "",
                Number(EndpointCommandDelay(trial, result)),
                engine == "Vosk" && trial.Expected.Length == 0 && result.Error.Length == 0
                    ? (result.EndpointCommandHits.Count > 0 ? "1" : "0") : "",
                engine == "Vosk" && result.Error.Length == 0
                    ? result.ForcedCommandHits.ToString(CultureInfo.InvariantCulture) : ""
            };

            // 日本語・カンマ・引用符・改行を安全にCSVへ保存する。
            for (int i = 0; i < cells.Length; i++)
            {
                string value = cells[i] ?? "";
                // 音声認識テキストやファイル名を表計算ソフトの数式として評価させない。
                if ((i == 2 || i == 5 || i == 6 || i == 26 || i == 28 || i == 30 || i == 33 || i == 36) && value.Length > 0 &&
                    "=+-@\t\r\n".IndexOf(value[0]) >= 0)
                {
                    value = "'" + value;
                }
                cells[i] = "\"" + value.Replace("\"", "\"\"") + "\"";
            }
            return string.Join(",", cells);
        }

        private static string Number(double? value)
        {
            return value.HasValue ? value.Value.ToString("F4", CultureInfo.InvariantCulture) : "";
        }

        private static string FormatResult(string engine, Trial trial, Measurement result)
        {
            if (result.Error.Length > 0)
            {
                return engine + ": ERROR - " + result.Error;
            }
            return engine + ": " + (result.Text.Length == 0 ? "(no text)" : result.Text) +
                (IsCommandCorrect(trial, result) ? " [COMMAND OK]" : " [COMMAND NG]") +
                "\nCommand hits: " + (result.CommandHits.Count == 0 ? "(none)" : string.Join(" / ", result.CommandHits)) +
                "\nProcess: " + DisplayNumber(result.ProcessingSeconds) + "s | Replay delay: " + DisplayNumber(result.ReplayDelaySeconds) +
                "s | FPS: " + DisplayNumber(result.ReplayFps) + "\n" + result.Finalization +
                (engine.StartsWith("Vosk", StringComparison.Ordinal)
                    ? "\nEndpoint: " + (IsEndpointCommandCorrect(trial, result) ? "OK" : "NG") +
                        " | Command delay: " + DisplayNumber(EndpointCommandDelay(trial, result)) + "s" +
                        " | Forced hits: " + result.ForcedCommandHits
                    : "");
        }

        private static string DisplayNumber(double? value)
        {
            return value.HasValue ? value.Value.ToString("F3", CultureInfo.InvariantCulture) : "N/A";
        }

        private void OnGUI()
        {
            float width = Mathf.Min(660f, Screen.width - 24f);
            float height = Screen.height - 200f;
            if (width < 250f || height < 100f)
            {
                return;
            }

            GUILayout.BeginArea(new Rect(12f, 188f, width, height), GUI.skin.box);
            _scroll = GUILayout.BeginScrollView(_scroll);
            GUILayout.Label("Speech Recognition Benchmark - shared recording");
            GUILayout.Label("Status: " + _status);
            GUILayout.Label($"Idle FPS: {_idleFps:F1} | Trial: {_trialNumber} | Record: {_recordSeconds:F1}s");

            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && !_isRunning && !_isRecording;
            _isEndpointComparison = GUILayout.Toggle(_isEndpointComparison, "Compare Vosk endpoint timings");
            if (_isEndpointComparison)
            {
                GUILayout.Label("Mode: Vosk keyword - standard / 0.3s / 0.2s");
            }
            else
            {
                _compareWhisper = GUILayout.Toggle(_compareWhisper, "Compare Whisper instead of Vosk keyword");
                GUILayout.Label(_compareWhisper ? "Mode: Vosk free / Whisper" : "Mode: Vosk free / keyword");
            }
            GUILayout.Label("Condition:");
            _conditionIndex = GUILayout.SelectionGrid(_conditionIndex, Conditions, 4);
            if (_conditionIndex < 4 || _conditionIndex == 7)
            {
                GUILayout.Label("Phrase:");
                _phraseIndex = GUILayout.Toolbar(_phraseIndex, _conditionIndex == 7 ? OtherPhrases : Phrases);
            }
            GUILayout.Label(_conditionIndex == 7 ? "Speak: " + OtherPhrases[_phraseIndex] + " (no command expected)" :
                _conditionIndex >= 4 ? "Expected: (no speech)" : "Expected: " + Phrases[_phraseIndex]);
            GUILayout.Label($"Voice threshold: {_voiceThresholdDbfs:F1} dBFS" +
                (_isEndpointComparison ? " (RMS endpoint / estimate)" : " (estimate only)"));
            _voiceThresholdDbfs = GUILayout.HorizontalSlider(_voiceThresholdDbfs, -70f, -5f);

            GUI.enabled = previousEnabled && !_isRunning && !_isRecording && _capture.IsCapturing && _idleFps > 0f;
            if (!_isRecording && !_isRunning && _idleFps <= 0f)
            {
                GUILayout.Label("Waiting for a fresh 2s idle FPS baseline...");
            }
            if (GUILayout.Button("Record one trial - speak immediately", GUILayout.Height(28f)))
            {
                BeginRecording();
            }
            GUI.enabled = previousEnabled;
            if (_isRecording)
            {
                GUILayout.Label($"Recording: {_audio.Count / (double)Math.Max(1, _channels * _sampleRate):F2}s / {_recordSeconds:F1}s");
            }

            GUILayout.Label(_summary);
            if (!string.IsNullOrEmpty(_csvPath))
            {
                GUILayout.Label("CSV: " + _csvPath);
                if (GUILayout.Button("Copy CSV path"))
                {
                    GUIUtility.systemCopyBuffer = _csvPath;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern void vosk_set_log_level(int logLevel);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_model_new([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern void vosk_model_free(IntPtr model);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_new(IntPtr model, float sampleRate);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern int vosk_model_find_word(IntPtr model, [MarshalAs(UnmanagedType.LPUTF8Str)] string word);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_new_grm(IntPtr model, float sampleRate,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string grammar);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern int vosk_recognizer_accept_waveform_s(IntPtr recognizer, [In] short[] data, int length);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_result(IntPtr recognizer);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_final_result(IntPtr recognizer);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern void vosk_recognizer_free(IntPtr recognizer);
    }
}
