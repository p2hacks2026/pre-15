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
        if (_label == null || _gimmick == null ||
            !(_gimmick.ConditionRoot is GimmickSequenceCondition)) return;

        var nodes = _gimmick.GetConditionNodes();
        if (ContainsOr(nodes) || ContainsRole(nodes))
        {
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

    // 扉と順序表示で共通の仮表示。同期済みの値だけから達成状況を描画する。
    internal static string DescribeOrTree(Gimmick gimmick)
    {
        var nodes = gimmick.GetConditionNodes();
        var progress = gimmick.GetNodeProgress();
        if (nodes.Count == 0) return "";
        var text = new StringBuilder();
        if (gimmick.IsResolved) text.AppendLine("突破済み");
        int index = 0;
        AppendNode(text, nodes[0], progress, gimmick, 0, ref index, true);
        return text.ToString();
    }

    private static void AppendNode(StringBuilder text, GimmickConditionNode node,
        IReadOnlyList<GimmickNodeProgress> progress, Gimmick gimmick, int depth, ref int index, bool isAvailable)
    {
        int participants = gimmick.ParticipantCount;
        int id = index++;
        var state = id < progress.Count ? progress[id] : default;
        if (text.Length > 0 && text[text.Length - 1] != '\n') text.AppendLine();
        text.Append(' ', depth * 2);
        text.Append(state.IsComplete ? "✓ " : isAvailable ? "・ " : "－ ");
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
        else text.Append(node is GimmickOrCondition ? "OR（いずれか）" :
            node is GimmickSequenceCondition ? "順序" : "AND（すべて）");
        if (node is GimmickRoleCondition role)
        {
            text.Append(" [").Append(role.Role).Append("] ")
                .Append(state.SpeakerCount).Append("/").Append(role.MaxMembers).Append("人 ")
                .Append(state.IsComplete ? "確定" : isAvailable ? "募集中" : "待機")
                .Append("：").Append(gimmick.DescribeRoleMembers(state.SpokenMask));
        }
        else if (node.Children.Count == 0 || node.RequiredCount != 1)
            text.Append(" ").Append(state.Current).Append("/").Append(node.RequiredCount == 0 ? "∞" : node.RequiredCount.ToString());
        if (node.HasPeopleCondition)
            text.Append(" ").Append(state.SpeakerCount).Append("/").Append(node.RequiredPeople(participants)).Append("人");
        bool isNext = isAvailable && !state.IsComplete;
        foreach (var child in node.Children)
        {
            bool childComplete = index < progress.Count && progress[index].IsComplete;
            AppendNode(text, child, progress, gimmick, depth + 1, ref index, isNext);
            if (node is GimmickSequenceCondition && !childComplete) isNext = false;
        }
    }
}
