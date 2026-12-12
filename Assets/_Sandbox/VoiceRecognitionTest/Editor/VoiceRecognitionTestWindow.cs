using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/// <summary>#162の比較実測用。既存の音声遅延ログだけを取得し、本番の認識処理は変更しない。</summary>
public sealed class VoiceRecognitionTestWindow : EditorWindow
{
    private const string MenuPath = "Tools/P2HACKS/音声認識検証";
    private const string LatencyPrefix = "[音声遅延] ";
    private const string VoicePrefix = "[音声] ";
    private const string RecognitionKind = "認識";
    private const string NotificationKind = "通知";
    private const string PreparationWarningKind = "準備時警告";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly string[] PhaseLabels = { "改善前 (Baseline)", "改善後 (Improved)" };
    private static readonly string[] PhaseValues = { "baseline", "improved" };

    private static readonly string[] LogKeys =
    {
        "word", "total", "silence", "capture", "queue", "accept", "final", "main",
        "peakCapture", "peakQueue", "peakBlocks", "end", "frame", "round", "client",
        "seq", "submitted", "localDispatch", "changed", "judge", "rev", "mask", "leader",
        "judgeToSend", "send", "apply", "candidateSeq", "sendToApplyCandidate",
        "recognitionId", "splitCount", "partIndex", "partCount", "dbfs", "passion", "partDelay"
    };

    private static readonly string[] MetricKeys =
    {
        "total", "silence", "capture", "queue", "accept", "final", "main",
        "peakCapture", "peakQueue", "frame", "localDispatch", "judge",
        "judgeToSend", "send", "apply", "sendToApplyCandidate"
    };

    private static readonly string[] MetricLabels =
    {
        "発話終了から認識取得", "無音待機", "音声入力処理", "キュー待機", "Vosk処理",
        "認識確定", "メインスレッド待機", "最大音声入力処理", "最大キュー待機",
        "フレーム時間", "発話通知・送信処理", "ホスト判定", "判定から状態送信",
        "状態送信", "状態反映", "送信から状態反映 (候補)"
    };

    // wordには空白区切りの認識結果が入るので、次のキーまでを値とする。
    private static readonly Regex LogFieldPattern = new Regex(
        @"(?:^| )(?<key>[A-Za-z][A-Za-z0-9]*)=(?<value>.*?)(?= [A-Za-z][A-Za-z0-9]*=|$)",
        RegexOptions.CultureInvariant);

    private static readonly string[] CsvHeaders =
    {
        "row_type", "phase", "expected_word", "planned_attempts", "actual_attempts",
        "condition", "started_at", "stopped_at", "event_at", "event_type", "exact_match",
        "metric", "value", "valid_samples", "mean_ms", "median_ms", "p95_ms", "max_ms"
    };

    [Serializable]
    private sealed class LogEntry
    {
        public string Timestamp;
        public string Kind;
        public string Raw;
        public string[] Fields;

        public string Get(string key)
        {
            int index = Array.IndexOf(LogKeys, key);
            return index >= 0 && Fields != null && index < Fields.Length
                ? Fields[index] ?? "" : "";
        }
    }

    private struct MetricStats
    {
        public int Count;
        public double Mean;
        public double Median;
        public double P95;
        public double Max;
    }

    [SerializeField] private int _phase;
    [SerializeField] private string _expectedWord = "";
    [SerializeField] private int _plannedAttempts = 20;
    [SerializeField] private string _condition = "単発・ソロ・普通の声・発話間隔2秒";
    [SerializeField] private int _sessionPhase;
    [SerializeField] private string _sessionWord = "";
    [SerializeField] private int _sessionPlanned;
    [SerializeField] private string _sessionCondition = "";
    [SerializeField] private int _actualAttempts;
    [SerializeField] private string _startedAt = "";
    [SerializeField] private string _stoppedAt = "";
    [SerializeField] private bool _hasExported;
    [SerializeField] private List<LogEntry> _entries = new List<LogEntry>();
    [SerializeField] private List<LogEntry> _preparationWarnings = new List<LogEntry>();

    private bool _isMeasuring;
    private bool _previousMeasurementEnabled;
    private Vector2 _scroll;
    private string _message = "";

    [MenuItem(MenuPath)]
    public static void OpenWindow()
    {
        GetWindow<VoiceRecognitionTestWindow>("Voice Recognition Test");
    }

    private void OnEnable()
    {
        Application.logMessageReceived += HandleLog;
        EditorApplication.playModeStateChanged += HandlePlayModeChanged;
        EditorApplication.update += CheckMeasurementState;
    }

    private void OnDisable()
    {
        StopMeasurement();
        Application.logMessageReceived -= HandleLog;
        EditorApplication.playModeStateChanged -= HandlePlayModeChanged;
        EditorApplication.update -= CheckMeasurementState;
    }

    private void HandlePlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode)
            _preparationWarnings.Clear();

        if (state == PlayModeStateChange.ExitingPlayMode)
            StopMeasurement();

        Repaint();
    }

    private void CheckMeasurementState()
    {
        if (!_isMeasuring || VoskKeywordRecognizer.IsLatencyMeasurementEnabled) return;
        StopMeasurement();
        _message = "音声遅延計測が無効になったため、記録を終了しました。";
        Repaint();
    }

    private void OnGUI()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        EditorGUILayout.LabelField("音声認識検証 (#162)", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "実マイクで1種類の命令語を発話し、認識準備完了後に計測してください。" +
            "最後の発話の認識が終わるまで待ってから計測を終了します。疑似発話は認識回数に含めません。",
            MessageType.Info);

        using (new EditorGUI.DisabledScope(_isMeasuring))
        {
            _phase = EditorGUILayout.Popup("計測区分", _phase, PhaseLabels);
            _expectedWord = EditorGUILayout.TextField("検証キーワード", _expectedWord);
            _plannedAttempts = Mathf.Max(1, EditorGUILayout.IntField("予定発話回数", _plannedAttempts));
            EditorGUILayout.LabelField("発話条件 (役割・声量・間隔・マイク設定など)");
            _condition = EditorGUILayout.TextArea(_condition, GUILayout.MinHeight(42));
        }

        EditorGUILayout.BeginHorizontal();
        string normalized = NormalizeWord(_expectedWord);
        using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || _isMeasuring ||
            normalized.Length == 0 || normalized == "[unk]"))
        {
            if (GUILayout.Button("計測開始")) StartMeasurement();
        }
        using (new EditorGUI.DisabledScope(!_isMeasuring))
        {
            if (GUILayout.Button("計測終了")) StopMeasurement();
        }
        EditorGUILayout.EndHorizontal();

        if (_isMeasuring)
            EditorGUILayout.LabelField("計測中", EditorStyles.boldLabel);
        else if (!EditorApplication.isPlaying)
            EditorGUILayout.HelpBox("Playモードで計測できます。", MessageType.Info);

        if (!string.IsNullOrEmpty(_startedAt))
        {
            EditorGUILayout.Space();
            DrawResults();
            using (new EditorGUI.DisabledScope(_isMeasuring))
            {
                if (GUILayout.Button("CSV出力")) ExportCsv();
            }
        }

        if (!string.IsNullOrEmpty(_message))
            EditorGUILayout.HelpBox(_message, MessageType.Info);

        EditorGUILayout.EndScrollView();
    }

    private void StartMeasurement()
    {
        if (_isMeasuring || !EditorApplication.isPlaying ||
            NormalizeWord(_expectedWord).Length == 0 || NormalizeWord(_expectedWord) == "[unk]") return;

        if (!string.IsNullOrEmpty(_startedAt) && !_hasExported &&
            !EditorUtility.DisplayDialog("未出力の計測結果",
                "前回の計測結果を破棄して新しく計測しますか？", "開始する", "キャンセル"))
            return;

        _entries.Clear();
        _entries.AddRange(_preparationWarnings);
        _sessionPhase = _phase;
        _sessionWord = NormalizeWord(_expectedWord);
        _sessionPlanned = _plannedAttempts;
        _sessionCondition = _condition ?? "";
        _actualAttempts = 0;
        _startedAt = DateTimeOffset.Now.ToString("o", Invariant);
        _stoppedAt = "";
        _message = "";
        _hasExported = false;

        // セッションを更新し、計測開始前にキューへ入った古い計測値を混ぜない。
        _previousMeasurementEnabled = VoskKeywordRecognizer.IsLatencyMeasurementEnabled;
        VoskKeywordRecognizer.SetLatencyMeasurementEnabled(false);
        VoskKeywordRecognizer.SetLatencyMeasurementEnabled(true);
        _isMeasuring = true;
        Repaint();
    }

    private void StopMeasurement()
    {
        if (!_isMeasuring) return;
        _isMeasuring = false;
        _stoppedAt = DateTimeOffset.Now.ToString("o", Invariant);
        VoskKeywordRecognizer.SetLatencyMeasurementEnabled(_previousMeasurementEnabled);
        Repaint();
    }

    private void HandleLog(string condition, string stackTrace, LogType type)
    {
        if (!EditorApplication.isPlaying || string.IsNullOrEmpty(condition)) return;

        bool isVoiceWarning = (type == LogType.Warning || type == LogType.Error ||
            type == LogType.Exception) && condition.StartsWith(VoicePrefix, StringComparison.Ordinal);

        if (!_isMeasuring)
        {
            // ウィンドウを先に開いておけば、モデルの語彙除外など準備中の警告も残る。
            if (isVoiceWarning)
            {
                if (_preparationWarnings.Count >= 100) _preparationWarnings.RemoveAt(0);
                _preparationWarnings.Add(CreateEntry(PreparationWarningKind, condition));
            }
            return;
        }

        if (condition.StartsWith(LatencyPrefix, StringComparison.Ordinal))
        {
            string payload = condition.Substring(LatencyPrefix.Length);
            int separator = payload.IndexOf(' ');
            if (separator < 0) return;

            LogEntry entry = CreateEntry(payload.Substring(0, separator), condition);
            foreach (Match match in LogFieldPattern.Matches(payload.Substring(separator + 1)))
            {
                int index = Array.IndexOf(LogKeys, match.Groups["key"].Value);
                if (index < 0) continue;
                entry.Fields[index] = CanonicalValue(match.Groups["value"].Value);
            }
            _entries.Add(entry);
        }
        else if (isVoiceWarning)
        {
            _entries.Add(CreateEntry("計測中警告", condition));
        }
        else
        {
            return;
        }

        Repaint();
    }

    private static LogEntry CreateEntry(string kind, string raw)
    {
        return new LogEntry
        {
            Kind = kind,
            Raw = raw,
            Timestamp = DateTimeOffset.Now.ToString("o", Invariant),
            Fields = new string[LogKeys.Length]
        };
    }

    private static string NormalizeWord(string word)
    {
        return new string((word ?? "").Where(c => !char.IsWhiteSpace(c) && c != '!' && c != '！').ToArray());
    }

    private bool IsExpected(LogEntry entry)
    {
        return (entry.Kind == RecognitionKind || entry.Kind == NotificationKind) &&
            NormalizeWord(entry.Get("word")) == _sessionWord;
    }

    private static bool IsSplitResult(LogEntry entry) =>
        entry.Kind == RecognitionKind && int.TryParse(entry.Get("splitCount"), out int count) && count > 1;

    private static bool IsSplitNotification(LogEntry entry) =>
        entry.Kind == NotificationKind && int.TryParse(entry.Get("partCount"), out int count) && count > 1;

    private static bool TryParseNumber(string value, out double number)
    {
        return (double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out number) ||
                double.TryParse(value, NumberStyles.Float, Invariant, out number) ||
                double.TryParse(value.Replace(',', '.'), NumberStyles.Float, Invariant, out number)) &&
               !double.IsNaN(number) && !double.IsInfinity(number);
    }

    private static string CanonicalValue(string value)
    {
        // ms付きの数値を地域設定に依存しない表記へ変換する。-1は未計測のまま保存する。
        if (value.EndsWith("ms", StringComparison.Ordinal) &&
            TryParseNumber(value.Substring(0, value.Length - 2), out double number))
            return number.ToString("R", Invariant);

        return value;
    }

    private MetricStats GetStats(string key)
    {
        var values = new List<double>();
        foreach (LogEntry entry in _entries)
        {
            if (double.TryParse(entry.Get(key), NumberStyles.Float, Invariant, out double value) &&
                !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0)
                values.Add(value);
        }

        values.Sort();
        int count = values.Count;
        if (count == 0) return default;

        return new MetricStats
        {
            Count = count,
            Mean = values.Average(),
            Median = count % 2 == 0 ? (values[count / 2 - 1] + values[count / 2]) / 2.0 : values[count / 2],
            P95 = values[Mathf.Clamp((int)Math.Ceiling(count * 0.95) - 1, 0, count - 1)],
            Max = values[count - 1]
        };
    }

    private int RecognitionCount => _entries.Count(entry => entry.Kind == RecognitionKind);
    private int ExpectedCount => _entries.Count(entry => entry.Kind == RecognitionKind && IsExpected(entry));
    private int NotificationCount => _entries.Count(entry => entry.Kind == NotificationKind);
    private int ExpectedNotificationCount => _entries.Count(entry => entry.Kind == NotificationKind && IsExpected(entry));

    private void DrawResults()
    {
        int count = RecognitionCount;
        int correct = ExpectedCount;
        EditorGUILayout.LabelField("計測結果", EditorStyles.boldLabel);
        EditorGUILayout.LabelField(PhaseLabels[_sessionPhase] + " / " + _sessionWord);
        EditorGUILayout.LabelField("予定発話回数", _sessionPlanned.ToString(Invariant));
        using (new EditorGUI.DisabledScope(_isMeasuring))
        {
            EditorGUI.BeginChangeCheck();
            _actualAttempts = Mathf.Max(0, EditorGUILayout.IntField("実際の発話回数 (0 = 未記録)", _actualAttempts));
            if (EditorGUI.EndChangeCheck()) _hasExported = false;
        }

        EditorGUILayout.LabelField("認識結果の件数", count.ToString(Invariant));
        EditorGUILayout.LabelField("指定語と一致", correct.ToString(Invariant));
        EditorGUILayout.LabelField("その他の認識結果", (count - correct).ToString(Invariant));
        EditorGUILayout.LabelField("分離できた認識結果", _entries.Count(IsSplitResult).ToString(Invariant));
        EditorGUILayout.LabelField("分離後を含む通知件数", NotificationCount.ToString(Invariant));
        EditorGUILayout.LabelField("通知の指定語一致件数", ExpectedNotificationCount.ToString(Invariant));
        EditorGUILayout.LabelField("分離による通知件数", _entries.Count(IsSplitNotification).ToString(Invariant));
        if (_actualAttempts > 0 && NotificationCount > 0)
            EditorGUILayout.LabelField("通知の一致件数比 (実発話)", FormatRatio(ExpectedNotificationCount, _actualAttempts));
        EditorGUILayout.LabelField("予定回数に対する一致件数比", FormatRatio(correct, _sessionPlanned));
        if (_actualAttempts > 0)
            EditorGUILayout.LabelField("実発話回数に対する一致件数比", FormatRatio(correct, _actualAttempts));

        EditorGUILayout.HelpBox(
            "件数比は発話単位の成功率ではありません。重複・連結・未検出を含む連続発話では100%を超える場合があります。" +
            "遅延は既存ログの値で、未計測値(-1)は集計から除外します。",
            MessageType.Info);

        MetricStats total = GetStats("total");
        DrawStat("平均遅延", total.Count, total.Mean);
        DrawStat("中央値", total.Count, total.Median);
        DrawStat("P95", total.Count, total.P95);
        DrawStat("最大遅延", total.Count, total.Max);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("処理段階別の平均 (ms / 有効件数)", EditorStyles.boldLabel);
        for (int i = 0; i < MetricKeys.Length; i++)
        {
            MetricStats stats = GetStats(MetricKeys[i]);
            EditorGUILayout.LabelField(MetricLabels[i],
                stats.Count == 0 ? "未計測" : FormatNumber(stats.Mean) + " / " + stats.Count);
        }

        MetricStats partDelay = GetStats("partDelay");
        EditorGUILayout.LabelField("通知の遅延 (別指標)", partDelay.Count == 0 ? "未計測" :
            FormatNumber(partDelay.Mean) + " / " + partDelay.Count);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("直近の認識結果 (最大15件)", EditorStyles.boldLabel);
        foreach (LogEntry entry in _entries.Where(item => item.Kind == RecognitionKind).Reverse().Take(15))
            EditorGUILayout.LabelField(IsExpected(entry) ? "一致" : "その他",
                entry.Get("word") + " / " + entry.Get("total") + " ms");

        EditorGUILayout.LabelField("直近の通知 (最大15件)", EditorStyles.boldLabel);
        foreach (LogEntry entry in _entries.Where(item => item.Kind == NotificationKind).Reverse().Take(15))
            EditorGUILayout.LabelField(entry.Get("word"),
                entry.Get("dbfs") + " dBFS / passion=" + entry.Get("passion") +
                " / " + entry.Get("partIndex") + "/" + entry.Get("partCount"));

        int warnings = _entries.Count(entry => entry.Kind == PreparationWarningKind || entry.Kind == "計測中警告");
        if (warnings > 0)
            EditorGUILayout.HelpBox("音声関連の警告 " + warnings + " 件をCSVに含めます。", MessageType.Warning);
    }

    private static void DrawStat(string label, int count, double value)
    {
        EditorGUILayout.LabelField(label, count == 0 ? "未計測" : FormatNumber(value) + " ms");
    }

    private static string FormatNumber(double value) => value.ToString("0.0", Invariant);
    private static string FormatRatio(int correct, int attempts) =>
        attempts > 0 ? FormatNumber(correct * 100.0 / attempts) + "%" : "未記録";

    private void ExportCsv()
    {
        if (_isMeasuring || string.IsNullOrEmpty(_startedAt)) return;
        string filename = "VoiceRecognition_" + PhaseValues[_sessionPhase] + "_" +
            DateTime.Now.ToString("yyyyMMdd_HHmmss", Invariant);
        string path = EditorUtility.SaveFilePanel("音声認識計測結果の保存",
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), filename, "csv");
        if (string.IsNullOrEmpty(path)) return;

        try
        {
            var csv = new StringBuilder();
            AppendCsvLine(csv, CsvHeaders.Concat(LogKeys).Concat(new[] { "raw_log" }));
            int count = RecognitionCount;
            int correct = ExpectedCount;
            AppendRow(csv, "summary", metric: "recognition_count", value: count.ToString(Invariant));
            AppendRow(csv, "summary", metric: "expected_word_count", value: correct.ToString(Invariant));
            AppendRow(csv, "summary", metric: "other_result_count", value: (count - correct).ToString(Invariant));
            AppendRow(csv, "summary", metric: "split_result_count", value: _entries.Count(IsSplitResult).ToString(Invariant));
            AppendRow(csv, "summary", metric: "notification_count", value: NotificationCount.ToString(Invariant));
            AppendRow(csv, "summary", metric: "notification_expected_count", value: ExpectedNotificationCount.ToString(Invariant));
            AppendRow(csv, "summary", metric: "split_notification_count", value: _entries.Count(IsSplitNotification).ToString(Invariant));
            if (_actualAttempts > 0 && NotificationCount > 0)
                AppendRow(csv, "summary", metric: "notification_actual_match_count_ratio_percent",
                    value: FormatNumber(ExpectedNotificationCount * 100.0 / _actualAttempts));
            AppendRow(csv, "summary", metric: "partDelay", stats: GetStats("partDelay"));
            AppendRow(csv, "summary", metric: "planned_match_count_ratio_percent",
                value: FormatNumber(correct * 100.0 / _sessionPlanned));
            if (_actualAttempts > 0)
                AppendRow(csv, "summary", metric: "actual_match_count_ratio_percent",
                    value: FormatNumber(correct * 100.0 / _actualAttempts));

            foreach (string key in MetricKeys)
            {
                MetricStats stats = GetStats(key);
                AppendRow(csv, "summary", metric: key, stats: stats);
            }

            foreach (LogEntry entry in _entries)
                AppendRow(csv, "event", entry: entry);

            File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
            _hasExported = true;
            _message = "CSVを保存しました: " + path;
        }
        catch (Exception exception)
        {
            _message = "CSVを保存できませんでした: " + exception.Message;
        }
    }

    private void AppendRow(StringBuilder csv, string rowType, string metric = "", string value = "",
        MetricStats? stats = null, LogEntry entry = null)
    {
        bool hasValues = stats.HasValue && stats.Value.Count > 0;
        var cells = new List<string>
        {
            rowType, PhaseValues[_sessionPhase], _sessionWord, _sessionPlanned.ToString(Invariant),
            _actualAttempts > 0 ? _actualAttempts.ToString(Invariant) : "", _sessionCondition,
            _startedAt, _stoppedAt, entry?.Timestamp ?? "", entry?.Kind ?? "",
            entry != null && (entry.Kind == RecognitionKind || entry.Kind == NotificationKind) ?
                (IsExpected(entry) ? "1" : "0") : "",
            metric, value, stats.HasValue ? stats.Value.Count.ToString(Invariant) : "",
            hasValues ? FormatNumber(stats.Value.Mean) : "",
            hasValues ? FormatNumber(stats.Value.Median) : "",
            hasValues ? FormatNumber(stats.Value.P95) : "",
            hasValues ? FormatNumber(stats.Value.Max) : ""
        };
        foreach (string key in LogKeys) cells.Add(entry?.Get(key) ?? "");
        cells.Add(entry?.Raw ?? "");
        AppendCsvLine(csv, cells);
    }

    private static void AppendCsvLine(StringBuilder csv, IEnumerable<string> values)
    {
        csv.AppendLine(string.Join(",", values.Select(value =>
            "\"" + (value ?? "").Replace("\"", "\"\"") + "\"")));
    }
}
