using System.Collections.Generic;
using UnityEngine;

/// <summary>言葉の条件。指定の言葉を言ったときだけ満たす。</summary>
public class WordCondition : GimmickCondition
{
    [Tooltip("言う言葉（仮: ひらけ）")]
    [SerializeField] private string _word = "ひらけ";

    /// <summary>言う言葉。</summary>
    public string Word => _word;

    /// <summary>言葉を差し替える。ランダム配置で、生成直後(Awakeより前)に使う。</summary>
    public void SetWord(string word)
    {
        _word = word;
    }

    public override bool IsSatisfied(in GimmickContext context, out string reason)
    {
        if (GimmickText.Normalize(context.Text) != GimmickText.Normalize(_word))
        {
            reason = "言葉が違います(「" + context.Text + "」)";
            return false;
        }

        reason = null;
        return true;
    }

    public override void CollectRecognitionWords(List<string> words)
    {
        words.Add(_word);
    }

    public override bool Validate(IReadOnlyList<Color> colors, out string error)
    {
        error = GimmickText.Normalize(_word).Length == 0 ? "言葉が空です" : null;
        return error == null;
    }
}
