using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace P2Hacks.Sandbox.SpeechRecognition
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MicrophoneCapture))]
    public sealed class ContinuousSpeechRecognitionTest : MonoBehaviour
    {
        private const int Rate = 16000;
        private const int MaxPendingBlocks = 200;
        private const double HistorySeconds = 30.0;
        private const string NativeLibrary = "libvosk";
        private const string CsvHeader = "event,mode,audio_sec,text,keyword,decision,endpoint,word_start_sec,word_end_sec,rms_dbfs,peak_dbfs,delay_est_sec,voice_threshold_dbfs,passion_threshold_dbfs,silence_sec,idle_fps,listening_fps,fps_drop_pct,source_hz,channels,model,details";
        private static readonly string[] Commands = { "来るなー！", "死にたくない！", "おすわり！" };
        private static readonly string[][] Variants =
        {
            new[] { "来るな", "くるな", "来るなぁ", "くるなぁ", "来るなあ", "くるなあ" },
            new[] { "死にたくない", "しにたくない", "死にたく無い" },
            new[] { "おすわり", "お座り", "お坐り" }
        };

        [SerializeField] private string _modelFolderName = "vosk-model-small-ja-0.22";
        [SerializeField] private bool _isKeywordMode = true;
        [SerializeField, Range(-70f, -5f)] private float _voiceThresholdDbfs = -35f;
        [SerializeField, Range(-70f, 0f)] private float _passionThresholdDbfs = -20f;
        [SerializeField, Range(0.1f, 1f)] private float _endSilenceSeconds = 0.2f;

        private MicrophoneCapture _capture;
        private Session _session;
        private bool _isAutoStartPending;
        private bool _isAccepting;
        private bool _isStopping;
        private long _nextFrameIndex = -1;
        private int _sourceRate;
        private int _channels;
        private double _idleStart;
        private int _idleFrame;
        private float _idleFps;
        private float _liveDbfs = -80f;
        private string _status = "Waiting for microphone";
        private string _lastText = "";
        private string _csvPath = "";
        private int _candidateCount;
        private int _quietCount;
        private readonly Queue<string> _recent = new Queue<string>();
        private Vector2 _scroll;

        private sealed class Session
        {
            public readonly BlockingCollection<AudioBlock> Input = new BlockingCollection<AudioBlock>(MaxPendingBlocks);
            public readonly ConcurrentQueue<Notice> Notices = new ConcurrentQueue<Notice>();
            public readonly CancellationTokenSource Cancellation = new CancellationTokenSource();
            public Task Worker;
            public string ModelPath;
            public string CsvPath;
            public bool IsKeywordMode;
            public float VoiceThreshold;
            public float PassionThreshold;
            public double Silence;
            public float IdleFps;
            public volatile string AbortReason = "";
        }

        private struct AudioBlock
        {
            public short[] Pcm;
            public double MeanSquare;
            public float Peak;
            public long CapturedTicks;
            public int Frame;
            public int SourceRate;
            public int Channels;
        }

        private struct MetricBlock
        {
            public double Start;
            public double End;
            public double MeanSquare;
            public float Peak;
            public long CapturedTicks;
        }

        [Serializable]
        private struct WordTiming
        {
            public string word;
            public float start;
            public float end;
        }

        [Serializable]
        private struct RecognitionJson
        {
            public string text;
            public WordTiming[] result;
        }

        private struct Match
        {
            public string Command;
            public int First;
            public int Last;
        }

        private enum NoticeKind { Ready, Result, Candidate, Quiet, Error, End }

        private struct Notice
        {
            public NoticeKind Kind;
            public string Text;
        }

        private sealed class Window
        {
            public double Start;
            public double End;
            public double Sum;
            public double Weight;
            public float Peak;
            public long FirstTicks;
            public long LastTicks;
            public int FirstFrame;
            public int LastFrame;
            public int SourceRate;
            public int Channels;

            public void Add(AudioBlock block, double start, double end)
            {
                if (Weight <= 0)
                {
                    Start = start;
                    FirstTicks = block.CapturedTicks;
                    FirstFrame = block.Frame;
                }
                End = end;
                double length = end - start;
                Sum += block.MeanSquare * length;
                Weight += length;
                Peak = Math.Max(Peak, block.Peak);
                LastTicks = block.CapturedTicks;
                LastFrame = block.Frame;
                SourceRate = block.SourceRate;
                Channels = block.Channels;
            }

            public double? Fps
            {
                get
                {
                    double seconds = (LastTicks - FirstTicks) / (double)Stopwatch.Frequency;
                    return seconds >= 1.0 ? (LastFrame - FirstFrame) / seconds : (double?)null;
                }
            }
        }

        private void OnEnable()
        {
            _capture = GetComponent<MicrophoneCapture>();
            _capture.SamplesCaptured += OnSamplesCaptured;
            _isAutoStartPending = true;
            _status = "Waiting for microphone and 2s idle FPS";
            ResetIdle();
        }

        private void OnDisable()
        {
            if (_capture != null)
            {
                _capture.SamplesCaptured -= OnSamplesCaptured;
            }
            _isAutoStartPending = false;
            Session session = _session;
            if (session != null)
            {
                StopSession("Play stopped or component disabled");
                _session = null;
                // Unity終了時もワーカー側のネイティブ解放を待ってからキューを破棄する。
                _ = session.Worker.ContinueWith(_ => DisposeSession(session), TaskScheduler.Default);
            }
        }

        private void ResetIdle()
        {
            _idleFps = 0f;
            _idleStart = Time.realtimeSinceStartupAsDouble;
            _idleFrame = Time.frameCount;
        }

        private void Update()
        {
            if (_session == null)
            {
                double elapsed = Time.realtimeSinceStartupAsDouble - _idleStart;
                if (elapsed >= 2.0)
                {
                    _idleFps = (float)((Time.frameCount - _idleFrame) / elapsed);
                    _idleStart = Time.realtimeSinceStartupAsDouble;
                    _idleFrame = Time.frameCount;
                }
                if (_isAutoStartPending && _idleFps > 0 && _capture.IsCapturing)
                {
                    _isAutoStartPending = false;
                    StartSession();
                }
                return;
            }

            Session session = _session;
            DrainNotices(session);
            if (_isAccepting && !_capture.IsCapturing)
            {
                StopSession("Microphone disconnected");
            }
            if (session.Worker.IsCompleted)
            {
                DrainNotices(session);
                _isAccepting = false;
                _isStopping = false;
                _session = null;
                DisposeSession(session);
                ResetIdle();
            }
        }

        private void DrainNotices(Session session)
        {
            while (session.Notices.TryDequeue(out Notice notice))
            {
                switch (notice.Kind)
                {
                    case NoticeKind.Ready:
                        if (!_isStopping)
                        {
                            _isAccepting = true;
                            _status = "Listening - speak freely";
                        }
                        break;
                    case NoticeKind.Result:
                        _lastText = notice.Text;
                        AddRecent("Text: " + notice.Text);
                        break;
                    case NoticeKind.Candidate:
                        _candidateCount++;
                        AddRecent("CANDIDATE: " + notice.Text);
                        Debug.Log("[Continuous Speech] CANDIDATE: " + notice.Text, this);
                        break;
                    case NoticeKind.Quiet:
                        _quietCount++;
                        AddRecent(notice.Text);
                        break;
                    case NoticeKind.Error:
                        _isAccepting = false;
                        _status = "Error: " + notice.Text;
                        Debug.LogWarning("[Continuous Speech] " + notice.Text, this);
                        break;
                    case NoticeKind.End:
                        _isAccepting = false;
                        _status = notice.Text;
                        Debug.Log("[Continuous Speech] " + notice.Text + "\nCSV: " + _csvPath, this);
                        break;
                }
            }
        }

        private void AddRecent(string text)
        {
            _recent.Enqueue(text);
            while (_recent.Count > 12)
            {
                _recent.Dequeue();
            }
        }

        private void StartSession()
        {
            if (_session != null || !_capture.IsCapturing || _idleFps <= 0)
            {
                return;
            }
            try
            {
                if ((Application.platform != RuntimePlatform.WindowsEditor &&
                     Application.platform != RuntimePlatform.WindowsPlayer) || IntPtr.Size != 8)
                {
                    throw new PlatformNotSupportedException("Windows x64 required");
                }
                if (string.IsNullOrWhiteSpace(_modelFolderName) ||
                    Path.GetFileName(_modelFolderName) != _modelFolderName ||
                    _modelFolderName == "." || _modelFolderName == "..")
                {
                    throw new ArgumentException("Specify a model folder name only");
                }
                string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library",
                    "SpeechRecognitionModels", _modelFolderName));
                if (!Directory.Exists(Path.Combine(path, "am")) || !Directory.Exists(Path.Combine(path, "conf")))
                {
                    throw new DirectoryNotFoundException("Vosk model not found: " + path);
                }
                string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library",
                    "SpeechRecognitionBenchmark"));
                Directory.CreateDirectory(directory);
                _csvPath = Path.Combine(directory, "Continuous_" +
                    DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) +
                    "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".csv");
                Session session = new Session
                {
                    ModelPath = path, CsvPath = _csvPath, IsKeywordMode = _isKeywordMode,
                    VoiceThreshold = _voiceThresholdDbfs, PassionThreshold = _passionThresholdDbfs,
                    Silence = _endSilenceSeconds, IdleFps = _idleFps
                };
                _session = session;
                _isAccepting = false;
                _isStopping = false;
                _nextFrameIndex = -1;
                _candidateCount = 0;
                _quietCount = 0;
                _lastText = "";
                _recent.Clear();
                _status = "Loading Vosk model";
                session.Worker = Task.Run(() => RunRecognition(session));
            }
            catch (Exception exception)
            {
                _status = "Error: " + exception.Message;
                Debug.LogWarning("[Continuous Speech] " + exception.Message, this);
            }
        }

        private void StopSession(string abortReason = null)
        {
            Session session = _session;
            if (session == null)
            {
                return;
            }
            _isAccepting = false;
            _isStopping = true;
            if (abortReason != null)
            {
                session.AbortReason = abortReason;
                session.Cancellation.Cancel();
            }
            if (!session.Input.IsAddingCompleted)
            {
                session.Input.CompleteAdding();
            }
            _status = abortReason == null ? "Saving session" : "Stopping: " + abortReason;
        }

        private static void DisposeSession(Session session)
        {
            session.Input.Dispose();
            session.Cancellation.Dispose();
        }

        private void OnSamplesCaptured(float[] samples, int sampleRate, int channels, long firstFrameIndex)
        {
            if (sampleRate <= 0 || channels <= 0 || samples.Length == 0 || samples.Length % channels != 0)
            {
                return;
            }
            long capturedTicks = Stopwatch.GetTimestamp();
            VoiceVolumeAnalyzer.Analyze(samples, out float rms, out float peak);
            _liveDbfs = (float)ToDbfs(rms);
            if (!_isAccepting || _session == null)
            {
                return;
            }
            if (_nextFrameIndex >= 0 && (_nextFrameIndex != firstFrameIndex ||
                _sourceRate != sampleRate || _channels != channels))
            {
                StopSession("Microphone discontinuity; session incomplete");
                return;
            }
            _sourceRate = sampleRate;
            _channels = channels;
            _nextFrameIndex = firstFrameIndex + samples.Length / channels;
            AudioBlock block = new AudioBlock
            {
                Pcm = VoskRecognitionTest.ConvertToPcm16(samples, sampleRate, channels),
                MeanSquare = (double)rms * rms, Peak = peak, CapturedTicks = capturedTicks,
                Frame = Time.frameCount, SourceRate = sampleRate, Channels = channels
            };
            if (!_session.Input.TryAdd(block))
            {
                StopSession("Input queue full; session incomplete");
            }
        }

        private static void RunRecognition(Session session)
        {
            IntPtr model = IntPtr.Zero;
            IntPtr recognizer = IntPtr.Zero;
            StreamWriter csv = null;
            long processed = 0;
            Queue<MetricBlock> history = new Queue<MetricBlock>();
            Window all = new Window();
            Window window = new Window();
            double? lastVoice = null;
            string error = "";
            try
            {
                csv = new StreamWriter(session.CsvPath, false, new UTF8Encoding(true)) { AutoFlush = true };
                csv.WriteLine(CsvHeader);
                if (session.IsKeywordMode &&
                    (File.Exists(Path.Combine(session.ModelPath, "graph", "HCLG.fst")) ||
                     !File.Exists(Path.Combine(session.ModelPath, "graph", "HCLr.fst")) ||
                     !File.Exists(Path.Combine(session.ModelPath, "graph", "Gr.fst"))))
                {
                    throw new InvalidOperationException("Model does not support runtime grammar");
                }
                vosk_set_log_level(-1);
                model = vosk_model_new(session.ModelPath);
                if (model == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Vosk model load failed");
                }
                string grammar = session.IsKeywordMode ? BuildGrammar(model) : "";
                recognizer = grammar.Length == 0 ? vosk_recognizer_new(model, Rate) :
                    vosk_recognizer_new_grm(model, Rate, grammar);
                if (recognizer == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Vosk recognizer creation failed");
                }
                vosk_recognizer_set_words(recognizer, 1);
                session.Cancellation.Token.ThrowIfCancellationRequested();
                WriteRow(csv, session, "session_start", 0, details: grammar);
                session.Notices.Enqueue(new Notice { Kind = NoticeKind.Ready });

                foreach (AudioBlock block in session.Input.GetConsumingEnumerable(session.Cancellation.Token))
                {
                    double start = processed / (double)Rate;
                    processed += block.Pcm.Length;
                    double end = processed / (double)Rate;
                    history.Enqueue(new MetricBlock
                    {
                        Start = start, End = end, MeanSquare = block.MeanSquare,
                        Peak = block.Peak, CapturedTicks = block.CapturedTicks
                    });
                    while (history.Count > 0 && history.Peek().End < end - HistorySeconds)
                    {
                        history.Dequeue();
                    }
                    all.Add(block, start, end);
                    window.Add(block, start, end);
                    if (ToDbfs(Math.Sqrt(block.MeanSquare)) >= session.VoiceThreshold)
                    {
                        lastVoice = end;
                    }

                    int accepted = vosk_recognizer_accept_waveform_s(recognizer, block.Pcm, block.Pcm.Length);
                    if (accepted < 0)
                    {
                        throw new InvalidOperationException("Vosk waveform processing failed");
                    }
                    bool isRmsEndpoint = lastVoice.HasValue &&
                        end - lastVoice.Value + 0.0000001 >= session.Silence;
                    if (accepted == 1 || isRmsEndpoint)
                    {
                        // 両方式ともfinal_resultで残りの特徴量を処理し、次の入力で再初期化させる。
                        // v0.3.45では再初期化時に処理済みサンプルが時刻オフセットへ加算される。
                        IntPtr result = vosk_recognizer_final_result(recognizer);
                        PublishResult(csv, session, result, history, all, end,
                            accepted == 1 ? "natural" : "rms_silence", true);
                        lastVoice = null;
                    }
                    if (window.Weight >= 5.0)
                    {
                        WriteWindow(csv, session, "window", window);
                        window = new Window();
                    }
                }

                if (processed > 0 && !session.Cancellation.IsCancellationRequested)
                {
                    // 停止時の残りは参考記録だけとし、能力の発動候補にはしない。
                    PublishResult(csv, session, vosk_recognizer_final_result(recognizer),
                        history, all, processed / (double)Rate, "session_stop", false);
                }
            }
            catch (OperationCanceledException)
            {
                error = session.AbortReason.Length > 0 ? session.AbortReason : "Session cancelled";
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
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
                if (session.AbortReason.Length > 0)
                {
                    error = session.AbortReason;
                }
                try
                {
                    if (csv != null)
                    {
                        if (window.Weight > 0)
                        {
                            WriteWindow(csv, session, "window", window);
                        }
                        WriteWindow(csv, session, "session_end", all, error.Length == 0 ? "complete" : error);
                    }
                }
                catch (Exception exception)
                {
                    error = "CSV write failed: " + exception.Message;
                }
                finally
                {
                    try { csv?.Dispose(); }
                    catch (Exception exception) { error = "CSV close failed: " + exception.Message; }
                }
                if (error.Length > 0)
                {
                    session.Notices.Enqueue(new Notice { Kind = NoticeKind.Error, Text = error });
                }
                session.Notices.Enqueue(new Notice
                {
                    Kind = NoticeKind.End,
                    Text = error.Length == 0 ? "Session saved" : "Session incomplete: " + error
                });
            }
        }

        private static string BuildGrammar(IntPtr model)
        {
            if (vosk_model_find_word(model, "[unk]") <= 0)
            {
                throw new InvalidOperationException("Model vocabulary has no [unk]");
            }
            List<string> phrases = new List<string>();
            for (int i = 0; i < Variants.Length; i++)
            {
                bool found = false;
                foreach (string variant in Variants[i])
                {
                    string tokenized = TokenizePhrase(model, variant);
                    if (tokenized != null)
                    {
                        found = true;
                        if (!phrases.Contains(tokenized))
                        {
                            phrases.Add(tokenized);
                        }
                    }
                }
                if (!found)
                {
                    throw new InvalidOperationException("Command missing from model vocabulary: " + Commands[i]);
                }
            }
            phrases.Add("[unk]");
            return "[\"" + string.Join("\",\"", phrases) + "\"]";
        }

        private static string TokenizePhrase(IntPtr model, string phrase)
        {
            string[] best = new string[phrase.Length + 1];
            int[] counts = new int[phrase.Length + 1];
            best[phrase.Length] = "";
            for (int start = phrase.Length - 1; start >= 0; start--)
            {
                counts[start] = int.MaxValue;
                for (int end = phrase.Length; end > start; end--)
                {
                    if (best[end] == null || vosk_model_find_word(model, phrase.Substring(start, end - start)) <= 0)
                    {
                        continue;
                    }
                    int count = counts[end] + 1;
                    if (count < counts[start])
                    {
                        counts[start] = count;
                        best[start] = phrase.Substring(start, end - start) +
                            (best[end].Length > 0 ? " " + best[end] : "");
                    }
                }
            }
            return best[0];
        }

        private static string Normalize(string text)
        {
            StringBuilder result = new StringBuilder();
            foreach (char c in (text ?? "").Normalize(NormalizationForm.FormKC))
            {
                if (!char.IsWhiteSpace(c) && !char.IsPunctuation(c) && c != 'ー')
                {
                    result.Append(c);
                }
            }
            return result.ToString();
        }

        private static List<Match> FindMatches(WordTiming[] words)
        {
            List<Match> matches = new List<Match>();
            if (words == null)
            {
                return matches;
            }
            // 単語境界に沿って最長一致。未知語をまたいだ連結や同一発声の重複判定をしない。
            int maxLength = 0;
            foreach (string[] group in Variants)
            {
                foreach (string variant in group)
                {
                    maxLength = Math.Max(maxLength, Normalize(variant).Length);
                }
            }
            for (int i = 0; i < words.Length; i++)
            {
                StringBuilder joined = new StringBuilder();
                Match? best = null;
                for (int j = i; j < words.Length; j++)
                {
                    string raw = words[j].word ?? "";
                    if (raw == "[unk]" || raw == "<unk>")
                    {
                        break;
                    }
                    string token = Normalize(raw);
                    if (token.Length == 0)
                    {
                        break;
                    }
                    joined.Append(token);
                    if (joined.Length > maxLength)
                    {
                        break;
                    }
                    string value = joined.ToString();
                    for (int k = 0; k < Variants.Length; k++)
                    {
                        foreach (string variant in Variants[k])
                        {
                            if (value == Normalize(variant))
                            {
                                best = new Match { Command = Commands[k], First = i, Last = j };
                                break;
                            }
                        }
                    }
                }
                if (best.HasValue)
                {
                    matches.Add(best.Value);
                    i = best.Value.Last;
                }
            }
            return matches;
        }

        private static void PublishResult(StreamWriter csv, Session session, IntPtr pointer,
            Queue<MetricBlock> history, Window all, double audioEnd, string endpoint, bool canActivate)
        {
            string json = pointer == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(pointer);
            if (string.IsNullOrEmpty(json))
            {
                return;
            }
            RecognitionJson result = JsonUtility.FromJson<RecognitionJson>(json);
            string text = result.text?.Trim() ?? "";
            if (text.Length == 0)
            {
                return;
            }
            long finalizedTicks = Stopwatch.GetTimestamp();
            List<Match> matches = FindMatches(result.result);
            WriteRow(csv, session, "utterance", audioEnd, text: text,
                decision: matches.Count > 0 ? "keyword_detected" :
                    result.result == null || result.result.Length == 0 ? "word_timing_unavailable" : "other",
                endpoint: endpoint, fps: all.Fps, sourceRate: all.SourceRate, channels: all.Channels);
            session.Notices.Enqueue(new Notice { Kind = NoticeKind.Result, Text = text });

            foreach (Match match in matches)
            {
                double start = result.result[match.First].start;
                double end = result.result[match.Last].end;
                bool hasTiming = TryMeasure(history, start, end, finalizedTicks,
                    out double rms, out double peak, out double? delay);
                string decision = !canActivate ? "stop_flush_ignored" :
                    !hasTiming ? "timing_unavailable" :
                    rms >= session.PassionThreshold ? "candidate" : "low_volume";
                WriteRow(csv, session, "keyword", audioEnd, text: text, keyword: match.Command,
                    decision: decision, endpoint: endpoint, wordStart: start, wordEnd: end,
                    rms: hasTiming ? rms : (double?)null, peak: hasTiming ? peak : (double?)null,
                    delay: hasTiming && canActivate ? delay : null,
                    fps: all.Fps, sourceRate: all.SourceRate, channels: all.Channels);
                string display = match.Command + " | " +
                    (hasTiming ? rms.ToString("F1", CultureInfo.InvariantCulture) + " dBFS" : "timing unavailable") +
                    " | " + decision;
                session.Notices.Enqueue(new Notice
                {
                    Kind = decision == "candidate" ? NoticeKind.Candidate : NoticeKind.Quiet,
                    Text = display
                });
            }
        }

        private static bool TryMeasure(Queue<MetricBlock> history, double start, double end,
            long finalizedTicks, out double rms, out double peak, out double? delay)
        {
            rms = -80;
            peak = -80;
            delay = null;
            if (double.IsNaN(start) || double.IsNaN(end) || double.IsInfinity(start) ||
                double.IsInfinity(end) || start < 0 || end <= start)
            {
                return false;
            }
            double weight = 0;
            double sum = 0;
            float maxPeak = 0;
            long speechEndTicks = 0;
            foreach (MetricBlock block in history)
            {
                double overlap = Math.Min(end, block.End) - Math.Max(start, block.Start);
                if (overlap > 0)
                {
                    weight += overlap;
                    sum += block.MeanSquare * overlap;
                    maxPeak = Math.Max(maxPeak, block.Peak);
                }
                if (end > block.Start && end <= block.End + 0.00001)
                {
                    speechEndTicks = block.CapturedTicks -
                        (long)(Math.Max(0, block.End - end) * Stopwatch.Frequency);
                }
            }
            // 時刻推定・20ms区間の丸めを許容するが、履歴にない区間から声量を推測しない。
            if (weight <= 0 || end - start - weight > 0.025 || weight < (end - start) * 0.9)
            {
                return false;
            }
            rms = ToDbfs(Math.Sqrt(sum / weight));
            peak = ToDbfs(maxPeak);
            if (speechEndTicks > 0)
            {
                delay = (finalizedTicks - speechEndTicks) / (double)Stopwatch.Frequency;
            }
            return true;
        }

        private static void WriteWindow(StreamWriter csv, Session session, string kind, Window window, string details = "")
        {
            WriteRow(csv, session, kind, window.End,
                wordStart: window.Weight > 0 ? window.Start : (double?)null,
                wordEnd: window.Weight > 0 ? window.End : (double?)null,
                rms: window.Weight > 0 ? ToDbfs(Math.Sqrt(window.Sum / window.Weight)) : (double?)null,
                peak: window.Weight > 0 ? ToDbfs(window.Peak) : (double?)null, fps: window.Fps,
                sourceRate: window.SourceRate, channels: window.Channels, details: details);
        }

        private static void WriteRow(StreamWriter csv, Session session, string kind, double audioSec,
            string text = "", string keyword = "", string decision = "", string endpoint = "",
            double? wordStart = null, double? wordEnd = null, double? rms = null, double? peak = null,
            double? delay = null, double? fps = null, int sourceRate = 0, int channels = 0, string details = "")
        {
            double? drop = fps.HasValue && session.IdleFps > 0 ?
                (session.IdleFps - fps.Value) / session.IdleFps * 100.0 : (double?)null;
            string[] cells =
            {
                kind, session.IsKeywordMode ? "keyword" : "free", Number(audioSec), text, keyword, decision, endpoint,
                Number(wordStart), Number(wordEnd), Number(rms), Number(peak), Number(delay),
                Number(session.VoiceThreshold), Number(session.PassionThreshold), Number(session.Silence),
                Number(session.IdleFps), Number(fps), Number(drop),
                sourceRate > 0 ? sourceRate.ToString(CultureInfo.InvariantCulture) : "",
                channels > 0 ? channels.ToString(CultureInfo.InvariantCulture) : "",
                Path.GetFileName(session.ModelPath), details
            };
            for (int i = 0; i < cells.Length; i++)
            {
                string value = cells[i] ?? "";
                if ((i == 3 || i == 4 || i == 20 || i == 21) &&
                    value.Length > 0 && "=+-@\t\r\n".IndexOf(value[0]) >= 0)
                {
                    value = "'" + value;
                }
                cells[i] = "\"" + value.Replace("\"", "\"\"") + "\"";
            }
            csv.WriteLine(string.Join(",", cells));
        }

        private static string Number(double? value)
        {
            return value.HasValue ? value.Value.ToString("F4", CultureInfo.InvariantCulture) : "";
        }

        private static double ToDbfs(double amplitude)
        {
            return amplitude <= 0 ? -80 : Math.Max(-80, Math.Min(0, 20 * Math.Log10(amplitude)));
        }

        private void OnGUI()
        {
            float width = Mathf.Min(680f, Screen.width - 24f);
            float height = Screen.height - 200f;
            if (width < 250f || height < 100f)
            {
                return;
            }
            GUILayout.BeginArea(new Rect(12f, 188f, width, height), GUI.skin.box);
            _scroll = GUILayout.BeginScrollView(_scroll);
            GUILayout.Label("Continuous Speech Recognition - local test");
            GUILayout.Label("Status: " + _status);
            GUILayout.Label($"Live RMS: {_liveDbfs:F1} dBFS | Idle FPS: {_idleFps:F1}");
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && _session == null;
            _isKeywordMode = GUILayout.Toggle(_isKeywordMode, "Keyword mode (off = free recognition)");
            GUILayout.Label($"Voice endpoint threshold: {_voiceThresholdDbfs:F1} dBFS");
            _voiceThresholdDbfs = GUILayout.HorizontalSlider(_voiceThresholdDbfs, -70f, -5f);
            GUILayout.Label($"Passion threshold (test only): {_passionThresholdDbfs:F1} dBFS");
            _passionThresholdDbfs = GUILayout.HorizontalSlider(_passionThresholdDbfs, -70f, 0f);
            GUILayout.Label($"End silence: {_endSilenceSeconds:F2}s");
            _endSilenceSeconds = GUILayout.HorizontalSlider(_endSilenceSeconds, 0.1f, 1f);
            GUI.enabled = previousEnabled && _session == null && !_isAutoStartPending &&
                _idleFps > 0 && _capture.IsCapturing;
            if (GUILayout.Button("Start session"))
            {
                StartSession();
            }
            GUI.enabled = previousEnabled && _session != null && !_isStopping;
            if (GUILayout.Button("Stop & save CSV"))
            {
                StopSession();
            }
            GUI.enabled = previousEnabled;
            GUILayout.Label($"Candidates: {_candidateCount} | Rejected keyword results: {_quietCount}");
            GUILayout.Label("Last result: " + _lastText);
            foreach (string entry in _recent)
            {
                GUILayout.Label(entry);
            }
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
        private static extern int vosk_model_find_word(IntPtr model, [MarshalAs(UnmanagedType.LPUTF8Str)] string word);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_new(IntPtr model, float sampleRate);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_new_grm(IntPtr model, float sampleRate,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string grammar);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern void vosk_recognizer_set_words(IntPtr recognizer, int words);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern int vosk_recognizer_accept_waveform_s(IntPtr recognizer, [In] short[] data, int length);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr vosk_recognizer_final_result(IntPtr recognizer);

        [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern void vosk_recognizer_free(IntPtr recognizer);
    }
}
