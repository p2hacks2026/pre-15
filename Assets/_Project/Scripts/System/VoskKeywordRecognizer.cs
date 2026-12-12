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
/// 連続した認識語の分離時は対応する音声区間の声量も求める。認識は別スレッドで行う。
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
    private const int MaxSegmentSamples = 15 * VoskRate;
    private const int MaxSplitTokens = 128;
    private const int MaxSplitParts = 16;

    [Serializable]
    private class RecognitionJson
    {
        public string text;
        public RecognitionWord[] result;
    }

    [Serializable]
    private class RecognitionWord
    {
        public string word;
        public float start;
        public float end;
    }

    internal readonly struct UtterancePart
    {
        public readonly string Text;
        public readonly float Dbfs;
        public readonly long EndTicks;

        public UtterancePart(string text, float dbfs, long endTicks)
        {
            Text = text;
            Dbfs = dbfs;
            EndTicks = endTicks;
        }
    }

    private readonly struct AudioBlock
    {
        public readonly long Start;
        public readonly long End;
        public readonly long EndTicks;
        public readonly float Dbfs;
        public readonly bool IsVoiced;

        public AudioBlock(long start, long end, long endTicks, float dbfs, bool isVoiced)
        {
            Start = start;
            End = end;
            EndTicks = endTicks;
            Dbfs = dbfs;
            IsVoiced = isVoiced;
        }
    }

    // 認識スレッド専用。Voskの時刻は入力したサンプルの通算位置に対応する。
    // 波形そのものは保存せず、20msごとの音量と録音時刻だけを保持する。
    private readonly HashSet<string> _recognitionWords = new HashSet<string>(StringComparer.Ordinal);
    private readonly Queue<AudioBlock> _segmentAudio = new Queue<AudioBlock>();
    private long _segmentStartSample;
    private long _segmentEndSample;
    private bool _segmentHasGap;
    private bool _canSplitWords;


    private readonly string _modelPath;
    private readonly string[] _words;
    private volatile float _voiceThresholdDbfs;
    private readonly int _endSilenceSamples;

    // 音声と計測値を同じキューに入れ、結果との対応を保つ。
    private readonly BlockingCollection<(short[] Pcm, long CaptureTicks, long EnqueueTicks, int Session,
        float Dbfs, bool IsVoiced, int Generation, long Sequence)> _input =
        new BlockingCollection<(short[], long, long, int, float, bool, int, long)>(
            new ConcurrentQueue<(short[], long, long, int, float, bool, int, long)>(), MaxQueuedBlocks);
    private readonly ConcurrentQueue<(string Text, LatencySample Timing, UtterancePart[] Parts, int Generation)> _utterances = new();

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
    private int _captureGeneration;
    private long _inputSequence;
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
        Feed(samples, sampleRate, channels, Stopwatch.GetTimestamp());
    }

    internal void Feed(float[] samples, int sampleRate, int channels, long captureTicks)
    {
        Feed(samples, sampleRate, channels, captureTicks, float.NaN);
    }

    internal void Feed(float[] samples, int sampleRate, int channels, long captureTicks, float dbfs)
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

        if (float.IsNaN(dbfs) || float.IsInfinity(dbfs)) dbfs = ToDbfs(pcm);
        bool isVoiced = dbfs >= _voiceThresholdDbfs;
        long sequence = ++_inputSequence;
        int generation = Volatile.Read(ref _captureGeneration);
        bool added;
        try
        {
            added = _input.TryAdd((pcm, captureTicks, measure ? Stopwatch.GetTimestamp() : 0,
                measure ? session : 0, dbfs, isVoiced, generation, sequence));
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

        // 再取得前の認識結果が遅れて届いても、新しいマイクの発話として使わない。
        Interlocked.Increment(ref _captureGeneration);
        while (_input.TryTake(out _))
        {
        }
        while (_utterances.TryDequeue(out _))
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
        return TryDequeueUtterance(out text, out timing, out _);
    }

    internal bool TryDequeueUtterance(out string text, out LatencySample timing, out UtterancePart[] parts)
    {
        while (_utterances.TryDequeue(out var result))
        {
            if (result.Generation != Volatile.Read(ref _captureGeneration)) continue;
            text = result.Text;
            timing = result.Timing;
            parts = result.Parts;
            return true;
        }
        text = null;
        timing = default;
        parts = null;
        return false;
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

            try
            {
                VoskNative.vosk_recognizer_set_words(recognizer, 1);
                _canSplitWords = true;
            }
            catch (EntryPointNotFoundException)
            {
                _messages.Enqueue("Voskの単語時刻取得に対応していないため、連続発話を分離しません");
            }

            _isReady = true;
            long processed = 0;
            long lastSequence = 0;
            int generation = 0;
            long lastVoice = -1;
            long lastVoiceTicks = 0;
            double peakQueueMs = 0;
            double peakCaptureMs = 0;
            int peakBlocks = 0;
            int measurementSession = 0;
            foreach (var block in _input.GetConsumingEnumerable(_cancellation.Token))
            {
                if (block.Generation != Volatile.Read(ref _captureGeneration)) continue;
                short[] pcm = block.Pcm;
                if (generation != block.Generation)
                {
                    // Voskは確定済みの音声も通算時刻に含める。履歴だけを次の区間へ進める。
                    if (processed > _segmentStartSample)
                        VoskNative.vosk_recognizer_final_result(recognizer);
                    generation = block.Generation;
                    ResetSegment(processed);
                    lastSequence = 0;
                    lastVoice = -1;
                    lastVoiceTicks = 0;
                    peakQueueMs = 0;
                    peakCaptureMs = 0;
                    peakBlocks = 0;
                }

                if (lastSequence != 0 && block.Sequence != lastSequence + 1)
                    _segmentHasGap = true;
                lastSequence = block.Sequence;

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

                long blockStart = processed;
                processed += pcm.Length;
                if (_canSplitWords)
                    RememberAudio(blockStart, processed, block.CaptureTicks, block.Dbfs, block.IsVoiced);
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
                        Publish(VoskNative.vosk_recognizer_final_result(recognizer), timing, finalStart, generation);
                    ResetSegment(processed);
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

    private void Publish(IntPtr resultPointer, LatencySample timing, long finalStart, int generation)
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
        UtterancePart[] parts = null;
        if (_canSplitWords) TrySplitUtterance(result, out parts);
        if (generation != Volatile.Read(ref _captureGeneration)) return;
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
            _utterances.Enqueue((text, timing, parts, generation));
        }
    }

    private void ResetSegment(long processed)
    {
        _segmentAudio.Clear();
        _segmentStartSample = processed;
        _segmentEndSample = processed;
        _segmentHasGap = false;
    }

    private void RememberAudio(long start, long end, long endTicks, float dbfs, bool isVoiced)
    {
        _segmentEndSample = end;
        _segmentAudio.Enqueue(new AudioBlock(start, end, endTicks, dbfs, isVoiced));
        // 長時間声が途切れない場合にもメモリ使用量を制限する。
        while (_segmentAudio.Count > 0 && _segmentAudio.Peek().End <= end - MaxSegmentSamples)
            _segmentAudio.Dequeue();
    }

    /// <summary>登録語彙による分割が一意で、全語の個別の音量を取得できた場合だけ分離する。</summary>
    private bool TrySplitUtterance(RecognitionJson result, out UtterancePart[] parts)
    {
        parts = null;
        if (_segmentHasGap || result?.result == null) return false;
        RecognitionWord[] tokens = result.result;
        int count = tokens.Length;
        if (count < 2 || count > MaxSplitTokens) return false;

        string fullWord = RemoveIgnoredCharacters(result.text);
        if (fullWord.Length == 0 || _recognitionWords.Contains(fullWord)) return false;

        // 日本語の単語分割に対応しつつ、Voskが返した単語境界より細かくは分けない。
        var words = new string[count];
        var fullText = new System.Text.StringBuilder();
        double previousEnd = -1;
        for (int i = 0; i < count; i++)
        {
            RecognitionWord token = tokens[i];
            if (token == null || string.IsNullOrEmpty(token.word) ||
                token.word.Contains(UnknownWord) ||
                float.IsNaN(token.start) || float.IsInfinity(token.start) ||
                float.IsNaN(token.end) || float.IsInfinity(token.end) ||
                token.start < 0f || token.end <= token.start || token.start < previousEnd)
                return false;

            words[i] = RemoveIgnoredCharacters(token.word);
            if (words[i].Length == 0) return false;
            fullText.Append(words[i]);
            previousEnd = token.end;
        }
        if (!string.Equals(fullText.ToString(), fullWord, StringComparison.Ordinal)) return false;

        // 末尾から分割方法を数える。2通り以上は曖昧として扱い、推測で選ばない。
        var ways = new int[count + 1];
        var next = new int[count];
        ways[count] = 1;
        for (int start = count - 1; start >= 0; start--)
        {
            var candidate = new System.Text.StringBuilder();
            for (int end = start + 1; end <= count; end++)
            {
                candidate.Append(words[end - 1]);
                if (ways[end] == 0 || !_recognitionWords.Contains(candidate.ToString())) continue;
                next[start] = end;
                ways[start] = Math.Min(2, ways[start] + ways[end]);
                if (ways[start] > 1) break;
            }
        }
        if (ways[0] != 1) return false;

        var split = new List<UtterancePart>();
        for (int start = 0; start < count;)
        {
            int end = next[start];
            if (end <= start || split.Count >= MaxSplitParts ||
                !TryMeasureSegment(tokens[start].start, tokens[end - 1].end, out float dbfs, out long endTicks))
                return false;
            if (split.Count > 0 && endTicks <= split[split.Count - 1].EndTicks) return false;

            var word = new System.Text.StringBuilder();
            for (int i = start; i < end; i++) word.Append(words[i]);
            split.Add(new UtterancePart(word.ToString(), dbfs, endTicks));
            start = end;
        }
        if (split.Count < 2) return false;
        parts = split.ToArray();
        return true;
    }

    /// <summary>元のマイクの音量を、認識語の区間に重なる音声ブロックで重み付けしてRMSを求める。</summary>
    private bool TryMeasureSegment(double start, double end, out float dbfs, out long endTicks)
    {
        dbfs = -80f;
        endTicks = 0;
        // Voskの時刻は推定値なので、末尾のフレーム丸めだけ最大30ms許容する。
        double startSample = start * VoskRate;
        double endSample = end * VoskRate;
        if (startSample < _segmentStartSample - 2 || endSample > _segmentEndSample + VoskRate * 0.03)
            return false;
        long first = Math.Max(_segmentStartSample, (long)Math.Round(startSample));
        long last = Math.Min(_segmentEndSample, (long)Math.Round(endSample));
        if (last <= first) return false;

        long coveredUntil = first;
        long voicedSamples = 0;
        double energy = 0;
        foreach (AudioBlock block in _segmentAudio)
        {
            if (block.End <= first) continue;
            if (block.Start >= last) break;
            long overlapStart = Math.Max(first, block.Start);
            long overlapEnd = Math.Min(last, block.End);
            if (overlapStart != coveredUntil || block.EndTicks <= 0) return false;
            long length = overlapEnd - overlapStart;
            coveredUntil = overlapEnd;
            if (block.IsVoiced)
            {
                // VoiceMeterと同じく閾値以上のブロックの音量を使う。
                energy += Math.Pow(10.0, block.Dbfs / 10.0) * length;
                voicedSamples += length;
            }
            if (coveredUntil == last)
            {
                endTicks = block.EndTicks -
                    (long)((block.End - last) * (double)Stopwatch.Frequency / VoskRate);
                break;
            }
        }

        // 未計測、欠落、閾値を超えた音声のない語では回数を推測して増やさない。
        if (coveredUntil != last || voicedSamples == 0 || energy <= 0 || endTicks <= 0) return false;
        dbfs = (float)Math.Max(-80.0, 10.0 * Math.Log10(energy / voicedSamples));
        return !float.IsNaN(dbfs) && !float.IsInfinity(dbfs);
    }

    /// <summary>認識時と同じ単語分割で、指定の語彙を使えるか検証する。</summary>
    public static bool CanRecognizePhrase(IntPtr model, string word)
    {
        string normalized = RemoveIgnoredCharacters(word);
        return model != IntPtr.Zero && normalized.Length != 0 && TokenizePhrase(model, normalized) != null;
    }

    /// <summary>限定する言葉から Vosk の文法（JSON）を作る。モデルの語彙にない言い方は警告して外す。</summary>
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

            _recognitionWords.Add(normalized);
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
