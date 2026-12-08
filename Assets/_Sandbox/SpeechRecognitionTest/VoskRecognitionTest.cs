using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace P2Hacks.Sandbox.SpeechRecognition
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MicrophoneCapture))]
    public sealed class VoskRecognitionTest : MonoBehaviour
    {
        private const int RecognitionSampleRate = 16000;
        private const int MaxPendingBlocks = 200;
        private const double HistorySeconds = 30.0;
        private const string NativeLibrary = "libvosk";

        [SerializeField] private string _modelFolderName = "vosk-model-small-ja-0.22";

        private MicrophoneCapture _capture;
        private BlockingCollection<AudioBlock> _input;
        private ConcurrentQueue<WorkerMessage> _messages;
        private CancellationTokenSource _cancellation;
        private Task _worker;
        private bool _isAccepting;
        private bool _isStopping;
        private long _nextFrameIndex = -1;
        private int _sampleRate;
        private int _channels;
        private string _status = "Idle";
        private string _partial = "";
        private string _lastText = "";
        private string _metrics = "";
        private double _fpsWindowStart;
        private int _fpsWindowFrame;
        private float _idleFps;
        private float _listeningFps;

        [Serializable]
        private struct WordTiming
        {
            public float start;
            public float end;
        }

        [Serializable]
        private struct RecognitionJson
        {
            public string text;
            public string partial;
            public WordTiming[] result;
        }

        private struct AudioBlock
        {
            public short[] Pcm;
            public double MeanSquare;
            public float Peak;
            public long CapturedTicks;
            public bool IsDiscontinuous;
        }

        private struct MetricBlock
        {
            public double Start;
            public double End;
            public double MeanSquare;
            public float Peak;
            public long CapturedTicks;
        }

        private enum MessageKind
        {
            Ready, Partial, Result, Notice, Error
        }

        private struct WorkerMessage
        {
            public MessageKind Kind;
            public string Text;
            public string Metrics;
        }

        private void OnEnable()
        {
            _capture = GetComponent<MicrophoneCapture>();
            _capture.SamplesCaptured += OnSamplesCaptured;
            ResetFpsWindow();
        }

        private void OnDisable()
        {
            if (_capture != null)
            {
                _capture.SamplesCaptured -= OnSamplesCaptured;
            }
            // シーン終了時は未処理の音声を捨てる。ネイティブ処理の解放は作業スレッドで行う。
            StopListening(true);
        }

        private void StartListening()
        {
            if (_worker != null || !_capture.IsCapturing)
            {
                return;
            }
            if ((Application.platform != RuntimePlatform.WindowsEditor &&
                 Application.platform != RuntimePlatform.WindowsPlayer) || IntPtr.Size != 8)
            {
                _status = "This test requires Windows x64";
                return;
            }
            if (string.IsNullOrWhiteSpace(_modelFolderName) ||
                Path.GetFileName(_modelFolderName) != _modelFolderName)
            {
                _status = "Specify a model folder name only";
                return;
            }

            string path = Path.GetFullPath(Path.Combine(Application.dataPath,
                "..", "Library", "SpeechRecognitionModels", _modelFolderName));
            if (!Directory.Exists(Path.Combine(path, "am")) ||
                !Directory.Exists(Path.Combine(path, "conf")))
            {
                _status = "Model folder not found or incomplete";
                Debug.LogWarning("Voskモデルの展開先を確認してください: " + path, this);
                return;
            }

            _input = new BlockingCollection<AudioBlock>(MaxPendingBlocks);
            _messages = new ConcurrentQueue<WorkerMessage>();
            _cancellation = new CancellationTokenSource();
            _isAccepting = false;
            _isStopping = false;
            _nextFrameIndex = -1;
            _partial = "";
            _lastText = "";
            _metrics = "";
            _listeningFps = 0f;
            _status = "Loading Vosk model";
            ResetFpsWindow();

            BlockingCollection<AudioBlock> input = _input;
            ConcurrentQueue<WorkerMessage> messages = _messages;
            CancellationToken token = _cancellation.Token;
            _worker = Task.Run(() => RunRecognition(path, input, messages, token));
        }

        private void StopListening(bool cancel)
        {
            if (_worker == null)
            {
                return;
            }

            _isAccepting = false;
            _isStopping = true;
            if (cancel)
            {
                _cancellation.Cancel();
            }
            if (!_input.IsAddingCompleted)
            {
                _input.CompleteAdding();
            }
            _status = cancel ? "Stopping" : "Finalizing";
        }

        private void OnSamplesCaptured(float[] samples, int sampleRate, int channels, long firstFrameIndex)
        {
            if (!_isAccepting || sampleRate <= 0 || channels <= 0 ||
                samples.Length == 0 || samples.Length % channels != 0)
            {
                return;
            }

            long capturedTicks = Stopwatch.GetTimestamp();
            bool isDiscontinuous = _nextFrameIndex >= 0 &&
                (_nextFrameIndex != firstFrameIndex || _sampleRate != sampleRate || _channels != channels);

            _sampleRate = sampleRate;
            _channels = channels;
            _nextFrameIndex = firstFrameIndex + samples.Length / channels;

            // 元の波形から音量を算出する。認識用には別のPCM配列を生成するため再利用配列を保持しない。
            VoiceVolumeAnalyzer.Analyze(samples, out float rms, out float peak);
            AudioBlock block = new AudioBlock
            {
                Pcm = ConvertToPcm16(samples, sampleRate, channels),
                MeanSquare = (double)rms * rms,
                Peak = peak,
                CapturedTicks = capturedTicks,
                IsDiscontinuous = isDiscontinuous
            };

            // キューが一杯になった場合、音声の欠落を隠さず検証を終了する。
            if (!_input.TryAdd(block))
            {
                StopListening(true);
                _status = "Input queue full; session invalid";
                Debug.LogWarning("Voskが入力速度に追いつかないため検証を停止しました。", this);
            }
        }

        public static short[] ConvertToPcm16(float[] samples, int sampleRate, int channels)
        {
            int frames = samples.Length / channels;
            int count = Math.Max(1, (int)Math.Round(frames * (double)RecognitionSampleRate / sampleRate));
            short[] pcm = new short[count];

            // 約20msの入力ブロックをモノラル16kHzに変換する。
            // 48kHz→16kHzでは隣接3フレームの平均を取る。非整数比は区間の重みで平均する。
            for (int i = 0; i < count; i++)
            {
                double left = i * (double)frames / count;
                double right = (i + 1) * (double)frames / count;
                double sum = 0.0;
                for (int j = (int)Math.Floor(left); j < frames && j < right; j++)
                {
                    double weight = Math.Min(right, j + 1.0) - Math.Max(left, j);
                    for (int ch = 0; ch < channels; ch++)
                    {
                        sum += samples[j * channels + ch] * weight;
                    }
                }

                double value = Math.Max(-1.0, Math.Min(1.0, sum / (right - left) / channels));
                pcm[i] = (short)Math.Round(value * (value < 0.0 ? 32768.0 : 32767.0));
            }
            return pcm;
        }

        private static void RunRecognition(string path, BlockingCollection<AudioBlock> input,
            ConcurrentQueue<WorkerMessage> messages, CancellationToken token)
        {
            IntPtr model = IntPtr.Zero;
            IntPtr recognizer = IntPtr.Zero;
            try
            {
                vosk_set_log_level(-1);
                model = vosk_model_new(path);
                if (model == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Vosk model load failed");
                }

                recognizer = CreateRecognizer(model);
                Queue<MetricBlock> history = new Queue<MetricBlock>();
                long processed = 0;
                long lastPartial = 0;
                string previousPartial = "";
                messages.Enqueue(new WorkerMessage { Kind = MessageKind.Ready });

                foreach (AudioBlock block in input.GetConsumingEnumerable(token))
                {
                    if (block.IsDiscontinuous)
                    {
                        // マイクの再接続前後の波形・認識結果を混ぜない。
                        vosk_recognizer_free(recognizer);
                        recognizer = IntPtr.Zero;
                        recognizer = CreateRecognizer(model);
                        history.Clear();
                        processed = 0;
                        lastPartial = 0;
                        previousPartial = "";
                        messages.Enqueue(new WorkerMessage
                        {
                            Kind = MessageKind.Notice,
                            Text = "Listening (microphone reconnected)"
                        });
                    }

                    double start = processed / (double)RecognitionSampleRate;
                    processed += block.Pcm.Length;
                    double end = processed / (double)RecognitionSampleRate;
                    history.Enqueue(new MetricBlock
                    {
                        Start = start, End = end, MeanSquare = block.MeanSquare,
                        Peak = block.Peak, CapturedTicks = block.CapturedTicks
                    });
                    while (history.Count > 0 && history.Peek().End < end - HistorySeconds)
                    {
                        history.Dequeue();
                    }

                    int accepted = vosk_recognizer_accept_waveform_s(recognizer, block.Pcm, block.Pcm.Length);
                    if (accepted < 0)
                    {
                        throw new InvalidOperationException("Vosk failed to process audio");
                    }
                    if (accepted == 1)
                    {
                        PublishResult(vosk_recognizer_result(recognizer), history, messages, true);
                        previousPartial = "";
                        lastPartial = processed;
                    }
                    else if (processed - lastPartial >= RecognitionSampleRate / 5)
                    {
                        // 部分結果の取得は約200ms間隔に抑える。
                        lastPartial = processed;
                        RecognitionJson result = ParseResult(vosk_recognizer_partial_result(recognizer));
                        string partial = result.partial ?? "";
                        if (partial != previousPartial)
                        {
                            previousPartial = partial;
                            messages.Enqueue(new WorkerMessage { Kind = MessageKind.Partial, Text = partial });
                        }
                    }
                }

                if (!token.IsCancellationRequested)
                {
                    PublishResult(vosk_recognizer_final_result(recognizer), history, messages, false);
                }
            }
            catch (OperationCanceledException)
            {
                // Playモード終了などの明示的な中止。
            }
            catch (Exception exception)
            {
                messages.Enqueue(new WorkerMessage { Kind = MessageKind.Error, Text = exception.Message });
            }
            finally
            {
                if (recognizer != IntPtr.Zero)
                {
                    vosk_recognizer_free(recognizer);
                }
                if (model != IntPtr.Zero)
                {
                    vosk_model_free(model);
                }
            }
        }

        private static IntPtr CreateRecognizer(IntPtr model)
        {
            IntPtr recognizer = vosk_recognizer_new(model, RecognitionSampleRate);
            if (recognizer == IntPtr.Zero)
            {
                throw new InvalidOperationException("Vosk recognizer creation failed");
            }
            vosk_recognizer_set_words(recognizer, 1);
            return recognizer;
        }

        private static RecognitionJson ParseResult(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero)
            {
                return default;
            }

            // 日本語の結果はUTF-8。ポインタは次のネイティブ呼出しまでに文字列へコピーする。
            string json = Marshal.PtrToStringUTF8(pointer);
            return string.IsNullOrEmpty(json) ? default : JsonUtility.FromJson<RecognitionJson>(json);
        }

        private static void PublishResult(IntPtr pointer, Queue<MetricBlock> history,
            ConcurrentQueue<WorkerMessage> messages, bool isEndpoint)
        {
            RecognitionJson result = ParseResult(pointer);
            if (string.IsNullOrWhiteSpace(result.text))
            {
                messages.Enqueue(new WorkerMessage { Kind = MessageKind.Partial, Text = "" });
                return;
            }

            string metrics = "Word timing unavailable";
            if (result.result != null && result.result.Length > 0)
            {
                double start = result.result[0].start;
                double end = result.result[result.result.Length - 1].end;
                double weight = 0.0;
                double sum = 0.0;
                float peak = 0f;
                long speechEndTicks = 0;

                // Voskの単語時刻と20ms単位の元音声の音量を対応付ける。
                foreach (MetricBlock block in history)
                {
                    double overlap = Math.Min(end, block.End) - Math.Max(start, block.Start);
                    if (overlap > 0.0)
                    {
                        weight += overlap;
                        sum += block.MeanSquare * overlap;
                        peak = Math.Max(peak, block.Peak);
                    }

                    if (end > block.Start && end <= block.End + 0.00001)
                    {
                        speechEndTicks = block.CapturedTicks -
                            (long)(Math.Max(0.0, block.End - end) * Stopwatch.Frequency);
                    }
                }

                // 古い区間が履歴から落ちている場合、部分値を全発話の音量として報告しない。
                if (weight > 0.0 && end - start - weight < 0.025)
                {
                    double rms = Math.Sqrt(sum / weight);
                    metrics = $"Speech: {end - start:F2}s | RMS: {ToDbfs(rms):F1} dBFS | Peak: {ToDbfs(peak):F1} dBFS";
                }
                if (isEndpoint && speechEndTicks > 0)
                {
                    double delay = Math.Max(0.0, (Stopwatch.GetTimestamp() - speechEndTicks) /
                        (double)Stopwatch.Frequency);
                    metrics += $"\nEnd to result: {delay:F3}s (est.)";
                }
                else
                {
                    metrics += "\nEnd to result: N/A";
                }
            }

            messages.Enqueue(new WorkerMessage
            {
                Kind = MessageKind.Result, Text = result.text.Trim(), Metrics = metrics
            });
        }

        private static double ToDbfs(double amplitude)
        {
            return amplitude <= 0.0 ? -80.0 :
                Math.Max(-80.0, Math.Min(0.0, 20.0 * Math.Log10(amplitude)));
        }

        private void Update()
        {
            if (_messages != null)
            {
                while (_messages.TryDequeue(out WorkerMessage message))
                {
                    switch (message.Kind)
                    {
                        case MessageKind.Ready:
                            if (!_isStopping)
                            {
                                _isAccepting = true;
                                _status = "Listening";
                                ResetFpsWindow();
                            }
                            break;
                        case MessageKind.Partial:
                            _partial = message.Text;
                            break;
                        case MessageKind.Result:
                            _lastText = message.Text;
                            _metrics = message.Metrics;
                            _partial = "";
                            Debug.Log($"[Vosk] {_lastText}\n{_metrics}\nIdle FPS: {_idleFps:F1} | Listening FPS: {_listeningFps:F1}", this);
                            break;
                        case MessageKind.Notice:
                            _partial = "";
                            _status = message.Text;
                            break;
                        case MessageKind.Error:
                            _isAccepting = false;
                            _status = "Vosk error: " + message.Text;
                            Debug.LogWarning(_status, this);
                            break;
                    }
                }
            }

            if (_worker != null && _worker.IsCompleted)
            {
                _isAccepting = false;
                _isStopping = false;
                _worker = null;
                _input.Dispose();
                _cancellation.Dispose();
                _input = null;
                _cancellation = null;
                if (_status == "Finalizing" || _status == "Stopping" || _status == "Listening")
                {
                    _status = "Idle";
                }
                ResetFpsWindow();
            }

            double elapsed = Time.realtimeSinceStartupAsDouble - _fpsWindowStart;
            if (elapsed >= 2.0)
            {
                float fps = (float)((Time.frameCount - _fpsWindowFrame) / elapsed);
                if (_isAccepting)
                {
                    _listeningFps = fps;
                }
                else if (_worker == null)
                {
                    _idleFps = fps;
                }
                ResetFpsWindow();
            }
        }

        private void ResetFpsWindow()
        {
            _fpsWindowStart = Time.realtimeSinceStartupAsDouble;
            _fpsWindowFrame = Time.frameCount;
        }

        private void OnGUI()
        {
            float width = Mathf.Min(520f, Screen.width - 24f);
            if (width < 120f)
            {
                return;
            }

            GUILayout.BeginArea(new Rect(12f, 188f, width, 300f), GUI.skin.box);
            GUILayout.Label("Vosk Japanese Recognition Test (Windows x64)");
            GUILayout.Label("Status: " + _status);
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && _worker == null && _capture.IsCapturing;
            if (GUILayout.Button("Start listening"))
            {
                StartListening();
            }
            GUI.enabled = previousEnabled && _worker != null && !_isStopping;
            if (GUILayout.Button("Stop & finalize"))
            {
                StopListening(false);
            }
            GUI.enabled = previousEnabled;
            GUILayout.Label("Partial: " + _partial);
            GUILayout.Label("Last final result:");
            GUILayout.TextArea(_lastText, GUILayout.Height(46f));
            GUILayout.Label(_metrics);
            GUILayout.Label($"Idle FPS: {_idleFps:F1} | Listening FPS: {_listeningFps:F1}");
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
        private static extern void vosk_recognizer_set_words(IntPtr recognizer, int words);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern int vosk_recognizer_accept_waveform_s(IntPtr recognizer, [In] short[] data, int length);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_result(IntPtr recognizer);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_partial_result(IntPtr recognizer);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_final_result(IntPtr recognizer);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern void vosk_recognizer_free(IntPtr recognizer);
    }
}
