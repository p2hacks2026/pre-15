using System.Collections.Generic;
using UnityEngine;

/// <summary>担当色の条件。言った人の担当色が一致したときだけ満たす。</summary>
public class ColorCondition : GimmickCondition
{
    // 担当色が同じとみなす色の差
    private const float ColorTolerance = 0.01f;

    [Tooltip("担当色。LeaderSwitch の色表の色と同じにする")]
    [SerializeField] private Color _requiredColor = new Color(0.9f, 0.2f, 0.2f);

    /// <summary>担当色。</summary>
    public Color RequiredColor => _requiredColor;

    /// <summary>担当色を差し替える。ランダム配置で、生成直後(Awakeより前)に使う。</summary>
    public void SetRequiredColor(Color color)
    {
        _requiredColor = color;
    }

    public override bool IsSatisfied(in GimmickContext context, out string reason)
    {
        RunnerIdentity identity = context.LeaderSwitch != null ? context.LeaderSwitch.GetIdentity(context.Speaker) : null;
        if (identity == null || !IsSameColor(identity.Color, _requiredColor))
        {
            reason = "言った人が担当色ではありません";
            return false;
        }

        reason = null;
        return true;
    }

    public override bool Validate(IReadOnlyList<Color> colors, out string error)
    {
        foreach (Color color in colors)
        {
            if (IsSameColor(color, _requiredColor))
            {
                error = null;
                return true;
            }
        }

        error = "担当色のプレイヤーがいません。色を LeaderSwitch の色表に合わせてください";
        return false;
    }

    private static bool IsSameColor(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) < ColorTolerance
            && Mathf.Abs(a.g - b.g) < ColorTolerance
            && Mathf.Abs(a.b - b.b) < ColorTolerance;
    }
}
