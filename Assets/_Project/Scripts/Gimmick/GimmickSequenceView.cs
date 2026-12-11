using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

/// <summary>順序条件の仮表示。判定には関与せず、確定した進捗だけを参照する。</summary>
[RequireComponent(typeof(Gimmick))]
public sealed class GimmickSequenceView : MonoBehaviour
{
    [SerializeField] private TMP_Text _label;
    private Gimmick _gimmick;

    private void OnEnable()
    {
        _gimmick = GetComponent<Gimmick>();
        _gimmick.ProgressChanged += Refresh;
        _gimmick.ViewReset += Refresh;
        _gimmick.Resolved += OnResolved;
        Refresh();
    }

    private void OnDisable()
    {
        if (_gimmick == null) return;
        _gimmick.ProgressChanged -= Refresh;
        _gimmick.ViewReset -= Refresh;
        _gimmick.Resolved -= OnResolved;
    }

    private void OnResolved(Gimmick gimmick) => Refresh();

    public void Refresh()
    {
        if (_label == null || _gimmick == null) return;
        var nodes = _gimmick.GetConditionNodes();
        if (!(_gimmick.ConditionRoot is GimmickSequenceCondition) && !ContainsParallel(nodes) && !ContainsSimultaneous(nodes)) return;
        if (ContainsOr(nodes) || ContainsRole(nodes) || ContainsDecay(nodes) || ContainsTiming(nodes) || ContainsParallel(nodes) || ContainsSimultaneous(nodes))
        {
            if (ContainsRole(nodes) || ContainsDecay(nodes) || ContainsTiming(nodes) || ContainsParallel(nodes) || ContainsSimultaneous(nodes)) ConfigureRoleLabel(_label);
            _label.richText = true;
            _label.color = Color.white;
            _label.text = DescribeOrTree(_gimmick);
            return;
        }
        var progress = _gimmick.GetNodeProgress();
        var text = new StringBuilder();
        bool isNext = true;
        int step = 0;
        for (int i = 1; i < nodes.Count; i++)
        {
            if (!(nodes[i] is GimmickSpeechCondition speech)) continue;
            bool isDone = _gimmick.IsResolved || (i < progress.Count && progress[i].IsComplete);
            bool isCurrent = !isDone && isNext;
            if (!isDone) isNext = false;
            Color color = speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color
                ? speech.RequiredColor : Color.white;
            color.a = isDone ? 0.35f : isCurrent ? 1f : 0.7f;
            if (step > 0) text.AppendLine();
            step++;
            text.Append("<color=#").Append(ColorUtility.ToHtmlStringRGBA(color)).Append(">");
            if (isCurrent) text.Append("<b>▶ ");
            else if (isDone) text.Append("✓ ");
            text.Append(step).Append(". ").Append(speech.Word.Length > 0 ? speech.Word : "発話");
            if (speech.Position == GimmickSpeechCondition.PositionMode.Leader) text.Append(" (先頭)");
            if (isCurrent) text.Append("</b>");
            text.Append("</color>");
        }
        _label.richText = true;
        _label.color = Color.white;
        _label.text = text.ToString();
    }

    // 役割表示だけに適用する。繰り返し呼ばれても領域は拡大し続けない。
    internal static void ConfigureRoleLabel(TMP_Text label)
    {
        if (label == null) return;
        var rect = label.rectTransform;
        rect.sizeDelta = new Vector2(Mathf.Max(rect.sizeDelta.x, 6f),
            Mathf.Max(rect.sizeDelta.y, 4.5f));
        label.richText = true;
        label.enableAutoSizing = true;
        label.fontSizeMin = 2f;
        label.fontSizeMax = 6f;
        label.overflowMode = TextOverflowModes.Overflow;
    }

    internal static bool ContainsRole(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickRoleCondition) return true;
        return false;
    }

    internal static bool ContainsOr(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickOrCondition) return true;
        return false;
    }

    internal static bool ContainsDecay(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickDecayCondition) return true;
        return false;
    }

    internal static bool ContainsTiming(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickTimingCondition) return true;
        return false;
    }

    internal static bool ContainsParallel(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickParallelCondition) return true;
        return false;
    }

    internal static bool ContainsSimultaneous(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickSimultaneousCondition) return true;
        return false;
    }

    // 扉と順序表示で共通の仮表示。同期済みの値だけから達成状況を描画する。
    internal static string DescribeOrTree(Gimmick gimmick)
    {
        var nodes = gimmick.GetConditionNodes();
        var progress = gimmick.GetNodeProgress();
        if (nodes.Count == 0) return "";
        var text = new StringBuilder();
        if (gimmick.IsResolved) text.AppendLine("突破済み");
        int index = 0;
        AppendNode(text, nodes[0], progress, gimmick, 0, ref index, true, ContainsRole(nodes));
        return text.ToString();
    }

    private static void AppendNode(StringBuilder text, GimmickConditionNode node,
        IReadOnlyList<GimmickNodeProgress> progress, Gimmick gimmick, int depth, ref int index, bool isAvailable, bool compactRole)
    {
        int participants = gimmick.ParticipantCount;
        int id = index++;
        var state = id < progress.Count ? progress[id] : default;
        // 単純な順序の見出しは役割表示では省き、発話に使える行数を確保する。
        bool hideHeading = compactRole && depth == 0 && node is GimmickSequenceCondition &&
            node.RequiredCount == 1 && !node.HasPeopleCondition;
        int indent = compactRole ? Mathf.Max(0, depth - 1) * 2 : depth * 2;
        if (!hideHeading)
        {
            if (text.Length > 0 && text[text.Length - 1] != '\n') text.AppendLine();
            text.Append(' ', indent);
            text.Append(state.IsComplete ? "✓ " : isAvailable ? (compactRole ? "▶ " : "・ ") : "－ ");
        }
        if (node is GimmickSpeechCondition speech)
        {
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color)
                text.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(speech.RequiredColor)).Append(">");
            text.Append(speech.Word.Length > 0 ? speech.Word : "発話");
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color) text.Append("</color>");
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.CallWord ||
                speech.Speaker == GimmickSpeechCondition.SpeakerMode.Role ||
                speech.Speaker == GimmickSpeechCondition.SpeakerMode.ExceptRole)
                text.Append(" ").Append(speech.SpeakerKey)
                    .Append(speech.Speaker == GimmickSpeechCondition.SpeakerMode.ExceptRole ? "以外" : "");
            if (speech.Position != GimmickSpeechCondition.PositionMode.Any)
                text.Append(speech.Position == GimmickSpeechCondition.PositionMode.Leader ? " 先頭" : " 先頭以外");
            if (speech.Volume != VolumeRequirement.Any)
                text.Append(speech.Volume == VolumeRequirement.Loud ? " 大声" : " 普通の声");
        }
        else if (!hideHeading) text.Append(node is GimmickOrCondition ? "OR（いずれか）" :
            node is GimmickSequenceCondition ? "順序" : node is GimmickParallelCondition ? "並行（同時成立）" : "AND（すべて）");
        if (node is GimmickRoleCondition role)
        {
            text.AppendLine().Append(' ', indent).Append(role.Role).Append(" ")
                .Append(state.SpeakerCount).Append("/").Append(role.MaxMembers).Append("人 ")
                .Append(state.IsComplete ? "確定" : isAvailable ? "募集中" : "待機")
                .AppendLine().Append(' ', indent).Append("担当：")
                .Append(gimmick.DescribeRoleMembers(state.SpokenMask));
        }
        else if (node is GimmickDecayCondition decay)
        {
            float ratio = decay.GetProgressRatio(state.Current);
            int filled = Mathf.Clamp(Mathf.FloorToInt(ratio * 10f), 0, 10);
            string color = state.IsComplete ? "70D69A" : "FFC05A";
            text.AppendLine().Append(' ', indent)
                .Append("<color=#").Append(color).Append(">[")
                .Append('#', filled).Append('-', 10 - filled).Append("]</color> ")
                .Append(Mathf.RoundToInt(ratio * 100f)).Append("% ")
                .Append(state.IsComplete ? (decay.RequiresMaintenance ? "維持中" : "成立") : "未成立");
        }
        else if (!(node is GimmickSimultaneousCondition) && (node.Children.Count == 0 || node.RequiredCount != 1) &&
            (!compactRole || node.RequiredCount != 1))
            text.Append(" ").Append(state.Current).Append("/").Append(node.RequiredCount == 0 ? "∞" : node.RequiredCount.ToString());
        if (node is GimmickParallelCondition parallel)
        {
            float elapsed = Mathf.Min(state.Elapsed, parallel.HoldSeconds);
            int filled = parallel.HoldSeconds > 0f
                ? Mathf.Clamp(Mathf.FloorToInt(elapsed / parallel.HoldSeconds * 10f), 0, 10)
                : (state.IsComplete ? 10 : 0);
            text.AppendLine().Append(' ', indent)
                .Append("同時成立 [").Append('#', filled).Append('-', 10 - filled).Append("] ")
                .Append(elapsed.ToString("0.0#")).Append("/").Append(parallel.HoldSeconds.ToString("0.0#"))
                .Append("秒");
        }
        if (node is GimmickTimingCondition timing)
        {
            text.AppendLine().Append(' ', indent);
            if (state.IsComplete || gimmick.IsResolved) text.Append("成立");
            else if (!isAvailable) text.Append("順番待ち");
            else if (!state.HasTiming) text.Append("到達待ち");
            else
            {
                float duration = state.IsInitialWait ? timing.InitialDelaySeconds :
                    state.IsAccepting ? timing.WindowSeconds : timing.PeriodSeconds - timing.WindowSeconds;
                float ratio = duration > 0f ? Mathf.Clamp01(state.TimingRemaining / duration) : 0f;
                int filled = Mathf.Clamp(Mathf.CeilToInt(ratio * 10f), 0, 10);
                string color = state.IsAccepting ? "70D69A" : "FFC05A";
                text.Append("<color=#").Append(color).Append(">")
                    .Append(state.IsAccepting ? "受付中 " : "受付待ち ")
                    .Append('[').Append('#', filled).Append('-', 10 - filled).Append("]</color> ")
                    .Append(state.TimingRemaining.ToString("F1")).Append("秒");
            }
        }
        if (node is GimmickSimultaneousCondition simultaneous)
        {
            text.AppendLine().Append(' ', indent).Append("同時発話 ")
                .Append(state.SpeakerCount).Append("/").Append(node.RequiredPeople(participants)).Append("人");
            text.AppendLine().Append(' ', indent).Append("発話済み：")
                .Append(gimmick.DescribeRoleMembers(state.SpokenMask));
            text.AppendLine().Append(' ', indent);
            if (state.IsComplete || gimmick.IsResolved) text.Append("成立");
            else if (!isAvailable) text.Append("順番待ち");
            else if (!state.IsAccepting) text.Append("発話待ち ").Append(simultaneous.WindowSeconds.ToString("0.0#")).Append("秒以内");
            else
            {
                int filled = Mathf.Clamp(Mathf.CeilToInt(state.TimingRemaining / simultaneous.WindowSeconds * 10f), 0, 10);
                text.Append("<color=#FFC05A>[").Append('#', filled).Append('-', 10 - filled)
                    .Append("]</color> 残り ").Append(state.TimingRemaining.ToString("F1")).Append("秒");
            }
        }
        else if (node.HasPeopleCondition)
            text.Append(" ").Append(state.SpeakerCount).Append("/").Append(node.RequiredPeople(participants)).Append("人");
        bool isNext = isAvailable && !state.IsComplete;
        foreach (var child in node.Children)
        {
            bool childComplete = index < progress.Count && progress[index].IsComplete;
            AppendNode(text, child, progress, gimmick, depth + 1, ref index, isNext, compactRole);
            if (node is GimmickSequenceCondition && !childComplete) isNext = false;
        }
    }
}
