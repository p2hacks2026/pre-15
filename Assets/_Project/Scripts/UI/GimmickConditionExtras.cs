using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ギミック条件パネルの下に、順序・分岐の手順と残り時間のバーを出す(#158)。
/// 判定には関与せず、確定・同期済みの進捗だけを読む。間隔・全体の制限と減少の猶予は
/// 同期されないため、進捗の増減を受け取った時刻から表示用に数える(判定はホスト側)。
/// </summary>
public sealed class GimmickConditionExtras : MonoBehaviour
{
    private const int MaxRows = 4;
    private const float RowHeight = 0.16f;
    private static readonly Color BarBack = new Color(0.23f, 0.24f, 0.27f, 1f);
    private static readonly Color BarNormal = Color.white;
    private static readonly Color BarWarn = new Color(1f, 0.75f, 0.35f);
    private static readonly Color BarOk = new Color(0.44f, 0.9f, 0.6f);

    private struct Row
    {
        public GameObject Root;
        public TMP_Text Label;
        public RectTransform Fill;
        public Image FillImage;
        public TMP_Text Value;
    }

    private struct Track
    {
        public int Signature;
        public float First;
        public float Last;
    }

    private readonly Row[] _rows = new Row[MaxRows];
    private readonly Dictionary<int, Track> _tracks = new();
    private readonly StringBuilder _text = new StringBuilder();
    private GameObject _railRoot;
    private TMP_Text _rail;
    private Gimmick _gimmick;
    private VoiceAbilityInput _voice;
    private LeaderSwitch _leader;
    private LocalPlayerMarker _marker;
    private float _nextMarkerSearch;
    private Color? _localColor;
    private GimmickSpeechCondition _currentLeaf;
    private int _rowCount;
    private int _tickIndex;
    private IReadOnlyList<GimmickConditionNode> _nodes;
    private IReadOnlyList<GimmickNodeProgress> _progress;
    private readonly Dictionary<int, bool> _previousChecks = new();
    private readonly Dictionary<int, int> _checkOffsets = new();
    private readonly Dictionary<int, float> _checkAnimations = new();
    private readonly List<int> _finishedChecks = new();
    private bool _hasRailSnapshot;
    private bool _railHadReaction;
    private float _reactionScale = 1.3f;
    private float _reactionAngle = 15f;
    private float _reactionSeconds = 0.6f;

    internal void ConfigureReaction(float scale, float angle, float duration)
    {
        _reactionScale = scale;
        _reactionAngle = angle;
        _reactionSeconds = duration;
    }

    /// <summary>パネルの下側に表示用のUIを作る。文字のフォントは fontSource に合わせる。</summary>
    public static GimmickConditionExtras Create(RectTransform panel, TMP_Text fontSource)
    {
        var root = new GameObject("ConditionExtras", typeof(RectTransform));
        var rect = (RectTransform)root.transform;
        rect.SetParent(panel, false);
        rect.anchorMin = new Vector2(0.04f, -0.62f);
        rect.anchorMax = new Vector2(0.96f, -0.02f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var extras = root.AddComponent<GimmickConditionExtras>();
        extras.Build(rect, fontSource);
        return extras;
    }

    private void Build(RectTransform root, TMP_Text fontSource)
    {
        _railRoot = new GameObject("Rail", typeof(RectTransform), typeof(Image));
        var railRect = (RectTransform)_railRoot.transform;
        railRect.SetParent(root, false);
        railRect.anchorMin = new Vector2(0f, 1f - 0.34f);
        railRect.anchorMax = Vector2.one;
        railRect.offsetMin = railRect.offsetMax = Vector2.zero;
        var back = _railRoot.GetComponent<Image>();
        back.color = new Color(0.03f, 0.03f, 0.06f, 0.82f);
        back.raycastTarget = false;
        _rail = CreateText("Text", railRect, fontSource, 15f, 30f, TextAlignmentOptions.Center);
        _rail.rectTransform.offsetMin = new Vector2(10f, 4f);
        _rail.rectTransform.offsetMax = new Vector2(-10f, -4f);
        _rail.textWrappingMode = TextWrappingModes.Normal;

        for (int i = 0; i < MaxRows; i++)
        {
            var row = new GameObject("Row" + i, typeof(RectTransform));
            var rowRect = (RectTransform)row.transform;
            rowRect.SetParent(root, false);
            float top = 1f - 0.36f - RowHeight * i;
            rowRect.anchorMin = new Vector2(0f, top - RowHeight);
            rowRect.anchorMax = new Vector2(1f, top);
            rowRect.offsetMin = rowRect.offsetMax = Vector2.zero;
            var label = CreateText("Label", rowRect, fontSource, 12f, 24f, TextAlignmentOptions.MidlineLeft);
            SetAnchors(label.rectTransform, 0f, 0f, 0.36f, 1f);
            var barBack = new GameObject("Bar", typeof(RectTransform), typeof(Image));
            var barRect = (RectTransform)barBack.transform;
            barRect.SetParent(rowRect, false);
            SetAnchors(barRect, 0.38f, 0.32f, 0.80f, 0.68f);
            var barImage = barBack.GetComponent<Image>();
            barImage.color = BarBack;
            barImage.raycastTarget = false;
            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            var fillRect = (RectTransform)fill.transform;
            fillRect.SetParent(barRect, false);
            SetAnchors(fillRect, 0f, 0f, 1f, 1f);
            var fillImage = fill.GetComponent<Image>();
            fillImage.raycastTarget = false;
            var value = CreateText("Value", rowRect, fontSource, 12f, 24f, TextAlignmentOptions.MidlineRight);
            SetAnchors(value.rectTransform, 0.81f, 0f, 1f, 1f);
            _rows[i] = new Row { Root = row, Label = label, Fill = fillRect, FillImage = fillImage, Value = value };
            row.SetActive(false);
        }
        _railRoot.SetActive(false);
    }

    private static TMP_Text CreateText(string name, RectTransform parent, TMP_Text fontSource,
        float min, float max, TextAlignmentOptions alignment)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        SetAnchors(rect, 0f, 0f, 1f, 1f);
        var text = go.GetComponent<TextMeshProUGUI>();
        if (fontSource != null) text.font = fontSource.font;
        text.richText = true;
        text.alignment = alignment;
        text.enableAutoSizing = true;
        text.fontSizeMin = min;
        text.fontSizeMax = max;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private static void SetAnchors(RectTransform rect, float x0, float y0, float x1, float y1)
    {
        rect.anchorMin = new Vector2(x0, y0);
        rect.anchorMax = new Vector2(x1, y1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    /// <summary>表示中のギミックを切り替える。時間の計測を最初からやり直す。</summary>
    public void Bind(Gimmick gimmick)
    {
        if (_gimmick == gimmick) return;
        _gimmick = gimmick;
        _tracks.Clear();
        Hide();
    }

    public void Hide()
    {
        if (_railHadReaction && _rail != null && _rail.gameObject.activeInHierarchy)
            _rail.ForceMeshUpdate();
        _previousChecks.Clear();
        _checkOffsets.Clear();
        _checkAnimations.Clear();
        _finishedChecks.Clear();
        _hasRailSnapshot = false;
        _railHadReaction = false;
        if (_railRoot != null) _railRoot.SetActive(false);
        for (int i = 0; i < MaxRows; i++)
            if (_rows[i].Root != null) _rows[i].Root.SetActive(false);
        _rowCount = 0;
    }

    /// <summary>条件の木から、いま表示する発話条件を選ぶ。未達成のうち最初のもの、なければ最後。</summary>
    public static bool FindCurrentLeaf(Gimmick gimmick, out GimmickSpeechCondition leaf,
        out GimmickNodeProgress state, out bool isCompound)
    {
        leaf = null;
        state = default;
        isCompound = false;
        if (gimmick == null || !gimmick.HasConditionTree) return false;
        var nodes = gimmick.GetConditionNodes();
        if (nodes.Count == 0) return false;
        var progress = gimmick.GetNodeProgress();
        isCompound = nodes.Count > 1;
        int lastLeaf = -1;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Children.Count != 0 || !(nodes[i] is GimmickSpeechCondition speech)) continue;
            lastLeaf = i;
            var value = i < progress.Count ? progress[i] : default;
            bool open = !value.IsComplete || speech.RequiresMaintenance;
            if (open && !gimmick.IsResolved)
            {
                leaf = speech;
                state = value;
                return true;
            }
        }
        if (lastLeaf < 0) return false;
        leaf = (GimmickSpeechCondition)nodes[lastLeaf];
        state = lastLeaf < progress.Count ? progress[lastLeaf] : default;
        return true;
    }

    /// <summary>自分の担当色。見つからなければ null。</summary>
    public Color? LocalColor => _localColor;

    private void RefreshLocalColor()
    {
        if (Time.unscaledTime < _nextMarkerSearch) return;
        _nextMarkerSearch = Time.unscaledTime + 0.5f;
        if (_marker == null || !_marker.gameObject.activeInHierarchy)
            _marker = FindAnyObjectByType<LocalPlayerMarker>();
        if (_leader == null) _leader = FindAnyObjectByType<LeaderSwitch>();
        var member = _marker != null ? _marker.GetComponentInParent<RunnerMember>() : null;
        var identity = member != null && _leader != null ? _leader.GetIdentity(member) : null;
        _localColor = identity != null ? identity.Color : (Color?)null;
    }

    /// <summary>毎フレーム呼ぶ。手順と時間の表示を更新する。</summary>
    public void Tick(Gimmick gimmick, Func<Color, string> describeColor)
    {
        if (gimmick == null || gimmick.IsResolved || !gimmick.HasConditionTree) { Hide(); return; }
        Bind(gimmick);
        _nodes = gimmick.GetConditionNodes();
        _progress = gimmick.GetNodeProgress();
        if (_nodes.Count == 0) { Hide(); return; }
        RefreshLocalColor();
        FindCurrentLeaf(gimmick, out _currentLeaf, out _, out _);
        if (_voice == null) _voice = FindAnyObjectByType<VoiceAbilityInput>();
        float now = Time.unscaledTime;
        int index = 0;
        UpdateTrack(_nodes[0], ref index, now);

        bool compound = _nodes.Count > 1;
        if (_railRoot != null) _railRoot.SetActive(compound);
        if (compound)
        {
            _text.Clear();
            _checkOffsets.Clear();
            _tickIndex = 0;
            AppendRail(_nodes[0], true, describeColor);
            string rail = _text.ToString();
            if (_rail.text != rail) _rail.text = rail;
            _hasRailSnapshot = true;
            UpdateRailReaction(now);
        }

        _rowCount = 0;
        _tickIndex = 0;
        CollectRows(_nodes[0], now);
        for (int i = 0; i < MaxRows; i++)
            if (_rows[i].Root != null && i >= _rowCount) _rows[i].Root.SetActive(false);
        // 手順の枠が無いときは、時間の行を上へ詰める。
        float offset = compound ? 0f : 0.34f;
        for (int i = 0; i < MaxRows; i++)
        {
            if (_rows[i].Root == null) continue;
            var rect = (RectTransform)_rows[i].Root.transform;
            float top = 1f - 0.36f - RowHeight * i + offset;
            rect.anchorMin = new Vector2(0f, top - RowHeight);
            rect.anchorMax = new Vector2(1f, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }

    // 進捗の増減から、最初の有効な発話・直近の有効な発話の時刻を記録する。
    private int UpdateTrack(GimmickConditionNode node, ref int index, float now)
    {
        int id = index++;
        int signature = 0;
        if (id < _progress.Count)
            signature = _progress[id].Current + (_progress[id].IsComplete ? 1000 : 0);
        foreach (var child in node.Children) signature += UpdateTrack(child, ref index, now);
        _tracks.TryGetValue(id, out Track track);
        if (signature == 0) track = new Track { Signature = 0, First = -1f, Last = -1f };
        else if (signature > track.Signature || track.First < 0f)
        {
            if (track.First < 0f || track.Signature == 0) track.First = now;
            track.Last = now;
            track.Signature = signature;
        }
        else track.Signature = signature;
        _tracks[id] = track;
        return signature;
    }

    private void AppendRail(GimmickConditionNode node, bool isRoot, Func<Color, string> describeColor)
    {
        int id = _tickIndex++;
        var state = id < _progress.Count ? _progress[id] : default;
        if (node.Children.Count == 0)
        {
            AppendChip(id, node, state, describeColor);
            return;
        }
        string separator = node is GimmickOrCondition ? "  または  " :
            node is GimmickParallelCondition ? "  と同時に  " : "  ・  ";
        bool wrap = !isRoot && node.Children.Count > 1;
        if (wrap) _text.Append("[ ");
        bool first = true;
        foreach (var child in node.Children)
        {
            if (!first) _text.Append(separator);
            first = false;
            AppendRail(child, false, describeColor);
        }
        if (wrap) _text.Append(" ]");
    }

    private void AppendChip(int id, GimmickConditionNode node, GimmickNodeProgress state, Func<Color, string> describeColor)
    {
        var speech = node as GimmickSpeechCondition;
        bool done = state.IsComplete;
        bool current = !done && IsCurrentLeaf(node);
        _previousChecks.TryGetValue(id, out bool wasDone);
        _previousChecks[id] = done;
        if (!done) _checkAnimations.Remove(id);
        if (done)
        {
            _text.Append("<alpha=#88>");
            _checkOffsets[id] = _text.Length;
            _text.Append("✓ ");
            if (_hasRailSnapshot && !wasDone && _reactionSeconds > 0f)
                _checkAnimations[id] = Time.unscaledTime;
        }
        else if (current) _text.Append("<b>▶ ");
        else _text.Append("<alpha=#B0>－ ");
        string word = speech != null && speech.Word.Length > 0 ? speech.Word : "発話";
        _text.Append(word);
        if (speech != null)
        {
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color && describeColor != null)
            {
                _text.Append(" (<color=#").Append(ColorUtility.ToHtmlStringRGB(Color.Lerp(speech.RequiredColor, Color.white, 0.4f)))
                    .Append(">").Append(describeColor(speech.RequiredColor)).Append("</color>");
                if (IsMine(speech)) _text.Append(" あなた");
                _text.Append(")");
            }
            else if (speech is GimmickRoleCondition role) _text.Append(" (").Append(role.Role).Append(")");
            if (speech.Position == GimmickSpeechCondition.PositionMode.Leader) _text.Append(" 先頭");
            if (speech.Position == GimmickSpeechCondition.PositionMode.NonLeader) _text.Append(" 先頭以外");
            if (speech.Volume == VolumeRequirement.Loud) _text.Append(" 大声");
        }
        if (!done && node.RequiredCount > 1 && !(node is GimmickDecayCondition))
            _text.Append(" ").Append(state.Current).Append("/").Append(node.RequiredCount);
        if (!done && node.HasPeopleCondition && _gimmick != null)
            _text.Append(" ").Append(state.SpeakerCount).Append("/").Append(node.RequiredPeople(_gimmick.ParticipantCount)).Append("人");
        _text.Append(current ? "</b>" : "").Append("<alpha=#FF>");
    }

    // リッチテキストの並び・行間は変えず、対応するチェック記号の頂点だけを動かす。
    private void UpdateRailReaction(float now)
    {
        if (_rail == null || (!_railHadReaction && _checkAnimations.Count == 0)) return;
        _rail.ForceMeshUpdate();
        _finishedChecks.Clear();
        foreach (var pair in _checkAnimations)
        {
            float elapsed = now - pair.Value;
            if (_reactionSeconds <= 0f || elapsed >= _reactionSeconds ||
                !_checkOffsets.TryGetValue(pair.Key, out int offset))
            {
                _finishedChecks.Add(pair.Key);
                continue;
            }
            UiIconReaction.Sample(elapsed / _reactionSeconds, _reactionScale, _reactionAngle,
                out float factor, out float rotation);
            var info = _rail.textInfo;
            for (int i = 0; i < info.characterCount; i++)
            {
                var glyph = info.characterInfo[i];
                if (glyph.index != offset || !glyph.isVisible) continue;
                var vertices = info.meshInfo[glyph.materialReferenceIndex].vertices;
                int first = glyph.vertexIndex;
                Vector3 center = (vertices[first] + vertices[first + 2]) * 0.5f;
                Quaternion turn = Quaternion.Euler(0f, 0f, rotation);
                for (int corner = 0; corner < 4; corner++)
                    vertices[first + corner] = center + turn * ((vertices[first + corner] - center) * factor);
                break;
            }
        }
        foreach (int id in _finishedChecks) _checkAnimations.Remove(id);
        _rail.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices);
        _railHadReaction = _checkAnimations.Count > 0;
    }

    private bool IsMine(GimmickSpeechCondition speech) =>
        _localColor.HasValue && GimmickSpeechCondition.SameColor(speech.RequiredColor, _localColor.Value);

    private bool IsCurrentLeaf(GimmickConditionNode node) => ReferenceEquals(_currentLeaf, node);

    // 時間に関わる条件を、最大 MaxRows 本まで並べる。
    private void CollectRows(GimmickConditionNode node, float now)
    {
        int id = _tickIndex++;
        var state = id < _progress.Count ? _progress[id] : default;
        _tracks.TryGetValue(id, out Track track);
        bool started = track.First >= 0f;
        if (node is GimmickParallelCondition parallel && !state.IsComplete && parallel.HoldSeconds > 0f && state.Elapsed > 0f)
            AddRow("同時成立", state.Elapsed / parallel.HoldSeconds,
                state.Elapsed.ToString("0.0") + "/" + parallel.HoldSeconds.ToString("0.0") + "秒", BarOk);
        if (node is GimmickSequenceCondition sequence && !state.IsComplete && started && sequence.MaxInputIntervalSeconds > 0f)
            AddRemaining("次の言葉まで", sequence.MaxInputIntervalSeconds - (now - track.Last), sequence.MaxInputIntervalSeconds);
        if (node is GimmickSpeechCondition speech && node.Children.Count == 0)
        {
            if (node is GimmickDecayCondition decay)
            {
                float ratio = decay.GetProgressRatio(state.Current);
                if (!state.IsComplete || decay.RequiresMaintenance)
                    AddRow("達成度", ratio, Mathf.RoundToInt(ratio * 100f) + "%", ratio >= 1f ? BarOk : BarNormal);
                if (state.Current > 0 && started && (!state.IsComplete || decay.RequiresMaintenance))
                {
                    float left = decay.DelaySeconds - (now - track.Last);
                    if (left > 0f) AddRemaining("減り始めまで", left, decay.DelaySeconds, BarOk);
                    else AddRow("▼ 減少中", 0f, "", BarWarn);
                }
            }
            else if (state.HasTiming && !state.IsComplete)
            {
                if (node is GimmickTimingCondition timing)
                {
                    float total = state.IsInitialWait ? timing.InitialDelaySeconds :
                        state.IsAccepting ? timing.WindowSeconds : timing.PeriodSeconds - timing.WindowSeconds;
                    AddRemaining(state.IsInitialWait ? "最初の待機" : state.IsAccepting ? "受付中" : "受付まで",
                        state.TimingRemaining, total, state.IsAccepting ? BarOk : BarWarn);
                }
                else if (node is GimmickSimultaneousCondition simultaneous)
                    AddRemaining("同時の受付", state.TimingRemaining, simultaneous.WindowSeconds, BarWarn);
            }
            if (!state.IsComplete && started && state.Current > 0 && !(node is GimmickDecayCondition))
            {
                float interval = node.MaxInputIntervalSeconds;
                if (interval <= 0f && node.RequiresContinuousInput && node.RequiredCount != 1 && _voice != null)
                    interval = _voice.MaxGimmickIntervalSeconds;
                if (interval > 0f) AddRemaining("間隔", interval - (now - track.Last), interval, BarWarn);
                if (node.TimeLimitSeconds > 0f)
                    AddRemaining("全体", node.TimeLimitSeconds - (now - track.First), node.TimeLimitSeconds);
            }
        }
        foreach (var child in node.Children) CollectRows(child, now);
    }

    private void AddRemaining(string label, float remaining, float total, Color? color = null)
    {
        remaining = Mathf.Max(0f, remaining);
        AddRow(label, total > 0f ? remaining / total : 0f, remaining.ToString("0.0") + "秒", color ?? BarNormal);
    }

    private void AddRow(string label, float ratio, string value, Color color)
    {
        if (_rowCount >= MaxRows) return;
        var row = _rows[_rowCount++];
        row.Root.SetActive(true);
        row.Label.text = label;
        row.Value.text = value;
        row.FillImage.color = color;
        row.Fill.anchorMax = new Vector2(Mathf.Clamp01(ratio), 1f);
    }
}
