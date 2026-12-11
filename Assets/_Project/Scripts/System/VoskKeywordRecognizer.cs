using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
using Unity.Profiling;
using Stopwatch = System.Diagnostics.Stopwatch;

/// <summary>
/// 言葉の判定（ロジック）。Vosk を、与えられた言葉だけに限定して動かし、発話の終わりごとに認識した文を返す。
/// 声量は知らない。認識は別スレッドで行い、結果はメインスレッドで取り出す。
/// </summary>
public class VoskKeywordRecognizer
{
    private static readonly ProfilerMarker FeedAudio = new ProfilerMarker("VoiceLatency.FeedAudio");
    // 奇数は計測中、偶数は停止中。切り替え前の計測値を混ぜない。
#if UNITY_EDITOR
    private static int _latencyVersion;

    /// <summary>エディタのメニューからメインスレッドで切り替える。</summary>
    public static void SetLatencyMeasurementEnabled(bool enabled)
    {
        if (IsLatencyMeasurementEnabled != enabled)
            Interlocked.Increment(ref _latencyVersion);
    }

    internal static int LatencySession
    {
        get
        {
            int version = Volatile.Read(ref _latencyVersion);
            return (version & 1) != 0 ? version : 0;
        }
    }
#else
    internal static int LatencySession => 0;
#endif
    public static bool IsLatencyMeasurementEnabled => LatencySession != 0;

    private const int VoskRate = 16000;
    private const int MaxQueuedBlocks = 500;
    private const string UnknownWord = "[unk]";

    [Serializable]
    private class RecognitionJson
    {
        public string text;
    }

    private readonly string _modelPath;
    private readonly string[] _words;
    private volatile float _voiceThresholdDbfs;
    private readonly int _endSilenceSamples;

    // 音声と計測値を同じキューに入れ、結果との対応を保つ。
    private readonly BlockingCollection<(short[] Pcm, long CaptureTicks, long EnqueueTicks, int Session)> _input =
        new BlockingCollection<(short[], long, long, int)>(new ConcurrentQueue<(short[], long, long, int)>(), MaxQueuedBlocks);
    private readonly ConcurrentQueue<(string Text, LatencySample Timing)> _utterances = new();

    internal struct LatencySample
    {
        public int Session;
        public long LastVoiceTicks;
        public long PublishedTicks;
        public double SilenceMs;
        public double CaptureMs;
        public double QueueMs;
        public double AcceptMs;
        public double FinalMs;
        public double PeakQueueMs;
        public double PeakCaptureMs;
        public int PeakBlocks;
        public bool NativeEnd;
    }

    private static readonly ProfilerMarker AcceptAudio = new ProfilerMarker("VoiceLatency.VoskAccept");
    private static readonly ProfilerMarker FinalizeAudio = new ProfilerMarker("VoiceLatency.VoskFinalize");

    internal static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    private readonly ConcurrentQueue<string> _messages = new ConcurrentQueue<string>();
    private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();

    private Thread _worker;
    private volatile bool _isDisposed;
    private volatile bool _isReady;
    private volatile bool _isStopped;
    private volatile bool _isDiscardRequested;
    private bool _hasReportedOverflow;

    // 入力のリサンプル状態（メインスレッドだけが使う）
    private double _resamplePosition;
    private float _previousMono;

    /// <summary>モデルを読み込んで認識を始められたか。</summary>
    public bool IsReady => _isReady;

    /// <summary>声が出ているとみなす音量（dBFS）を変える。認識の途中でも使える。</summary>
    public void SetVoiceThreshold(float voiceThresholdDbfs)
    {
        _voiceThresholdDbfs = voiceThresholdDbfs;
    }

    /// <summary>止まったか（失敗または停止後）。</summary>
    public bool IsStopped => _isStopped;

    /// <param name="modelPath">Vosk モデルのフォルダ。</param>
    /// <param name="words">限定する言葉（対応表の言い方）。</param>
    /// <param name="voiceThresholdDbfs">声が出ているとみなす音量。</param>
    /// <param name="endSilenceSeconds">発話の終わりとみなす無音の長さ。</param>
    public VoskKeywordRecognizer(string modelPath, IReadOnlyList<string> words,
        float voiceThresholdDbfs, float endSilenceSeconds)
    {
        _modelPath = modelPath;
        _words = new string[words.Count];
        for (int i = 0; i < words.Count; i++)
        {
            _words[i] = words[i];
        }

        _voiceThresholdDbfs = voiceThresholdDbfs;
        _endSilenceSamples = Mathf.Max(1, Mathf.RoundToInt(endSilenceSeconds * VoskRate));
    }

    /// <summary>認識の別スレッドを始める。</summary>
    public void Start()
    {
        if (_worker != null)
        {
            return;
        }

        _worker = new Thread(RunRecognition) { IsBackground = true, Name = "VoskKeywordRecognizer" };
        _worker.Start();
    }

    /// <summary>約20ms分の波形（マイクの形式のまま）を渡す。メインスレッドから呼ぶ。</summary>
    public void Feed(float[] samples, int sampleRate, int channels)
    {
        Feed(samples, sampleRate, channels, IsLatencyMeasurementEnabled ? Stopwatch.GetTimestamp() : 0);
    }

    internal void Feed(float[] samples, int sampleRate, int channels, long captureTicks)
    {
        int session = LatencySession;
        bool measure = session != 0 && captureTicks != 0;
        using var profile = measure ? FeedAudio.Auto() : default;
        if (_isDisposed || IsStopped || samples == null || sampleRate <= 0 || channels <= 0)
        {
            return;
        }

        short[] pcm = ConvertToPcm16(samples, sampleRate, channels);
        if (pcm.Length == 0)
        {
            return;
        }

        bool added;
        try
        {
            added = _input.TryAdd((pcm, measure ? captureTicks : 0, measure ? Stopwatch.GetTimestamp() : 0, measure ? session : 0));
        }
        catch (InvalidOperationException)
        {
            return;
        }

        if (!added && !_hasReportedOverflow)
        {
            _hasReportedOverflow = true;
            _messages.Enqueue("認識が追いつかず、音声を捨てています");
        }
    }

    /// <summary>未処理の音声と認識途中の内容を捨てる。マイクの取り直しのあとに呼ぶ。メインスレッドから呼ぶ。</summary>
    public void DiscardPending()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDiscardRequested = true;
        while (_input.TryTake(out _))
        {
        }
    }

    /// <summary>認識した文（単語ごとに空白で区切られた形）を1件取り出す。</summary>
    public bool TryDequeueUtterance(out string text)
    {
        return TryDequeueUtterance(out text, out _);
    }

    internal bool TryDequeueUtterance(out string text, out LatencySample timing)
    {
        bool found = _utterances.TryDequeue(out var result);
        text = result.Text;
        timing = result.Timing;
        return found;
    }

    /// <summary>警告・エラーの文を1件取り出す。</summary>
    public bool TryDequeueMessage(out string message)
    {
        return _messages.TryDequeue(out message);
    }

    /// <summary>止める。認識スレッドは自分で後片付けをする。</summary>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _cancellation.Cancel();
        try
        {
            _input.CompleteAdding();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void RunRecognition()
    {
        IntPtr model = IntPtr.Zero;
        IntPtr recognizer = IntPtr.Zero;
        try
        {
            if (!File.Exists(Path.Combine(_modelPath, "graph", "HCLr.fst")) ||
                !File.Exists(Path.Combine(_modelPath, "graph", "Gr.fst")) ||
                File.Exists(Path.Combine(_modelPath, "graph", "HCLG.fst")))
            {
                throw new InvalidOperationException("モデルが見つからないか、言葉の限定に対応していません: " + _modelPath);
            }

            VoskNative.vosk_set_log_level(-1);
            model = VoskNative.vosk_model_new(_modelPath);
            if (model == IntPtr.Zero)
            {
                throw new InvalidOperationException("Vosk のモデルを読み込めません: " + _modelPath);
            }

            string grammar = BuildGrammar(model);
            recognizer = VoskNative.vosk_recognizer_new_grm(model, VoskRate, grammar);
            if (recognizer == IntPtr.Zero)
            {
                throw new InvalidOperationException("Vosk の認識器を作れません");
            }

            _isReady = true;
            long processed = 0;
            long lastVoice = -1;
            long lastVoiceTicks = 0;
            double peakQueueMs = 0;
            double peakCaptureMs = 0;
            int peakBlocks = 0;
            int measurementSession = 0;
            foreach (var block in _input.GetConsumingEnumerable(_cancellation.Token))
            {
                short[] pcm = block.Pcm;
                if (_isDiscardRequested)
                {
                    // 認識途中の内容を確定させて捨てる（結果は使わない）。
                    _isDiscardRequested = false;
                    VoskNative.vosk_recognizer_final_result(recognizer);
                    lastVoice = -1;
                    lastVoiceTicks = 0;
                    peakQueueMs = 0;
                    peakCaptureMs = 0;
                    peakBlocks = 0;
                }

                int session = LatencySession;
                bool measure = session != 0 && block.Session == session;
                int blockSession = measure ? session : 0;
                if (measurementSession != blockSession)
                {
                    measurementSession = blockSession;
                    lastVoiceTicks = 0;
                    peakQueueMs = 0;
                    peakCaptureMs = 0;
                    peakBlocks = 0;
                }

                double captureMs = 0;
                double queueMs = 0;
                if (measure)
                {
                    long processingTicks = Stopwatch.GetTimestamp();
                    captureMs = Milliseconds(block.EnqueueTicks - block.CaptureTicks);
                    queueMs = Milliseconds(processingTicks - block.EnqueueTicks);
                    peakCaptureMs = Math.Max(peakCaptureMs, captureMs);
                    peakQueueMs = Math.Max(peakQueueMs, queueMs);
                    peakBlocks = Math.Max(peakBlocks, _input.Count + 1);
                }

                processed += pcm.Length;
                if (ToDbfs(pcm) >= _voiceThresholdDbfs)
                {
                    lastVoice = processed;
                    lastVoiceTicks = measure ? block.CaptureTicks : 0;
                }

                long acceptStart = measure ? Stopwatch.GetTimestamp() : 0;
                int accepted;
                using (measure ? AcceptAudio.Auto() : default(ProfilerMarker.AutoScope))
                    accepted = VoskNative.vosk_recognizer_accept_waveform_s(recognizer, pcm, pcm.Length);
                double acceptMs = measure ? Milliseconds(Stopwatch.GetTimestamp() - acceptStart) : 0;
                if (accepted < 0)
                {
                    throw new InvalidOperationException("Vosk が音声を処理できませんでした");
                }

                // Vosk 自身の終わり判定、または声が途切れてから設定の秒数で確定する。
                bool isSilenceEnd = lastVoice >= 0 && processed - lastVoice >= _endSilenceSamples;
                if (accepted == 1 || isSilenceEnd)
                {
                    var timing = measure ? new LatencySample
                    {
                        Session = session,
                        LastVoiceTicks = lastVoiceTicks,
                        SilenceMs = lastVoice >= 0 ? (processed - lastVoice) * 1000.0 / VoskRate : -1,
                        CaptureMs = captureMs,
                        QueueMs = queueMs,
                        AcceptMs = acceptMs,
                        PeakQueueMs = peakQueueMs,
                        PeakCaptureMs = peakCaptureMs,
                        PeakBlocks = peakBlocks,
                        NativeEnd = accepted == 1
                    } : default;
                    long finalStart = measure ? Stopwatch.GetTimestamp() : 0;
                    using (measure ? FinalizeAudio.Auto() : default(ProfilerMarker.AutoScope))
                        Publish(VoskNative.vosk_recognizer_final_result(recognizer), timing, finalStart);
                    lastVoice = -1;
                    lastVoiceTicks = 0;
                    peakQueueMs = 0;
                    peakCaptureMs = 0;
                    peakBlocks = 0;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (DllNotFoundException exception)
        {
            _messages.Enqueue("libvosk.dll が見つかりません。DLLの配置とPlugin設定を確認してください: " + exception.Message);
        }
        catch (Exception exception)
        {
            _messages.Enqueue("音声認識を始められません: " + exception.Message);
        }
        finally
        {
            _isReady = false;
            _isStopped = true;
            if (recognizer != IntPtr.Zero)
            {
                VoskNative.vosk_recognizer_free(recognizer);
            }

            if (model != IntPtr.Zero)
            {
                VoskNative.vosk_model_free(model);
            }
        }
    }

    private void Publish(IntPtr resultPointer, LatencySample timing, long finalStart)
    {
        string json = resultPointer == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(resultPointer);
        if (string.IsNullOrEmpty(json))
        {
            return;
        }

        RecognitionJson result = JsonUtility.FromJson<RecognitionJson>(json);
        string text = result?.text?.Trim() ?? "";
        // 声は出たが言葉が認識されなかった場合も、言葉不問の声量条件のために未知語として届ける。
        if (text.Length == 0) text = UnknownWord;
        {
            if (timing.Session != 0 && timing.Session == LatencySession)
            {
                timing.PublishedTicks = Stopwatch.GetTimestamp();
                timing.FinalMs = Milliseconds(timing.PublishedTicks - finalStart);
            }
            else
            {
                timing = default;
            }
            _utterances.Enqueue((text, timing));
        }
    }

    /// <summary>限定する言葉から Vosk の文法（JSON）を作る。モデルの語彙にない言い方は警告して外す。</summary>
    /// <summary>認識時と同じ単語分割で、指定の語彙を使えるか検証する。</summary>
    public static bool CanRecognizePhrase(IntPtr model, string word)
    {
        string normalized = RemoveIgnoredCharacters(word);
        return model != IntPtr.Zero && normalized.Length != 0 && TokenizePhrase(model, normalized) != null;
    }

    private string BuildGrammar(IntPtr model)
    {
        if (VoskNative.vosk_model_find_word(model, UnknownWord) <= 0)
        {
            throw new InvalidOperationException("モデルの語彙に " + UnknownWord + " がありません");
        }

        var phrases = new List<string>();
        foreach (string word in _words)
        {
            string normalized = RemoveIgnoredCharacters(word);
            string tokenized = normalized.Length == 0 ? null : TokenizePhrase(model, normalized);
            if (tokenized == null)
            {
                _messages.Enqueue("モデルの語彙にない言い方なので外しました: " + word);
                continue;
            }

            if (!phrases.Contains(tokenized))
            {
                phrases.Add(tokenized);
            }
        }

        if (phrases.Count == 0)
        {
            throw new InvalidOperationException("使える言葉がありません（対応表の言い方がモデルの語彙にありません）");
        }

        phrases.Add(UnknownWord);
        for (int i = 0; i < phrases.Count; i++)
        {
            phrases[i] = phrases[i].Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        return "[\"" + string.Join("\",\"", phrases) + "\"]";
    }

    /// <summary>モデルの語彙に合わせて、最も少ない単語数で空白区切りにする。作れなければ null。</summary>
    private static string TokenizePhrase(IntPtr model, string phrase)
    {
        var best = new string[phrase.Length + 1];
        var counts = new int[phrase.Length + 1];
        best[phrase.Length] = "";
        for (int start = phrase.Length - 1; start >= 0; start--)
        {
            counts[start] = int.MaxValue;
            for (int end = phrase.Length; end > start; end--)
            {
                if (best[end] == null ||
                    VoskNative.vosk_model_find_word(model, phrase.Substring(start, end - start)) <= 0)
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

    private static string RemoveIgnoredCharacters(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c) || c == '！' || c == '!')
            {
                continue;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static float ToDbfs(short[] pcm)
    {
        double sum = 0.0;
        for (int i = 0; i < pcm.Length; i++)
        {
            double value = pcm[i] / 32768.0;
            sum += value * value;
        }

        double meanSquare = sum / pcm.Length;
        return meanSquare <= 1e-12 ? -80f : (float)(10.0 * Math.Log10(meanSquare));
    }

    /// <summary>チャンネルを平均し、16kHz・16bitに直す（線形補間）。</summary>
    private short[] ConvertToPcm16(float[] samples, int sampleRate, int channels)
    {
        int frames = samples.Length / channels;
        if (frames <= 0)
        {
            return Array.Empty<short>();
        }

        double step = sampleRate / (double)VoskRate;
        var output = new short[(int)(frames / step) + 2];
        int count = 0;
        double position = _resamplePosition;
        while (position < frames - 1)
        {
            int index = (int)Math.Floor(position);
            double fraction = position - index;
            float a = index >= 0 ? MonoAt(samples, index, channels) : _previousMono;
            float b = MonoAt(samples, index + 1, channels);
            float value = (float)(a + (b - a) * fraction);
            output[count++] = (short)Mathf.Clamp(Mathf.RoundToInt(value * 32767f), short.MinValue, short.MaxValue);
            position += step;
        }

        _resamplePosition = position - frames;
        _previousMono = MonoAt(samples, frames - 1, channels);

        if (count == output.Length)
        {
            return output;
        }

        var trimmed = new short[count];
        Array.Copy(output, trimmed, count);
        return trimmed;
    }

    private static float MonoAt(float[] samples, int frame, int channels)
    {
        float sum = 0f;
        int offset = frame * channels;
        for (int c = 0; c < channels; c++)
        {
            sum += samples[offset + c];
        }

        return sum / channels;
    }
}
