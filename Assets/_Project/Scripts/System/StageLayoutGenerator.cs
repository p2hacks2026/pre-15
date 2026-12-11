using System;

/// <summary>有限ステージの区間計算。ソロ指定配置では1〜64区間も許可する。</summary>
public static class StageLayoutGenerator
{
    public static bool TryGenerate(int sectionCount, float sectionLength, float startMargin,
        float endMargin, float panelLength, out StageLayout layout, out string error)
    {
        layout = null;
        error = "区間数・区間長・余白・パネル長が不正です";
        if (sectionCount < 1 || sectionCount > 64 || !IsPositive(sectionLength) ||
            !IsPositive(startMargin) || !IsPositive(endMargin) || !IsPositive(panelLength)) return false;
        double nominal = (double)startMargin + sectionCount * (double)sectionLength + endMargin;
        double panels = Math.Ceiling(nominal / panelLength);
        if (panels < 1 || panels > 4096 || nominal > 100000) return false;
        float total = (float)panels * panelLength;
        if (!IsPositive(total) || total > 100000f) return false;
        float exit = startMargin + sectionCount * sectionLength + endMargin * 0.5f;
        if (!IsPositive(exit) || exit >= total) return false;
        var positions = new float[sectionCount];
        for (int i = 0; i < sectionCount; i++)
        {
            positions[i] = startMargin + (i + 0.5f) * sectionLength;
            if (positions[i] >= exit || (i > 0 && positions[i] <= positions[i - 1])) return false;
        }
        layout = new StageLayout(sectionCount, sectionLength, startMargin, endMargin, panelLength,
            (int)panels, exit, positions);
        error = null;
        return true;
    }

    private static bool IsPositive(float value) => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
}
