using System;
using System.Collections.Generic;

/// <summary>1ラウンドの区間構成。位置はステージ原点からの距離。</summary>
public sealed class StageLayout
{
    public int SectionCount { get; }
    public float SectionLength { get; }
    public float StartMargin { get; }
    public float EndMargin { get; }
    public float PanelLength { get; }
    public int PanelCount { get; }
    public float TotalLength => PanelCount * PanelLength;
    public float ExitTrackPosition { get; }
    public IReadOnlyList<float> Positions { get; }

    internal StageLayout(int sectionCount, float sectionLength, float startMargin, float endMargin,
        float panelLength, int panelCount, float exitTrackPosition, float[] positions)
    {
        SectionCount = sectionCount;
        SectionLength = sectionLength;
        StartMargin = startMargin;
        EndMargin = endMargin;
        PanelLength = panelLength;
        PanelCount = panelCount;
        ExitTrackPosition = exitTrackPosition;
        Positions = Array.AsReadOnly(positions);
    }
}
