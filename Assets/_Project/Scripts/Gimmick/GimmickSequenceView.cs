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
}
