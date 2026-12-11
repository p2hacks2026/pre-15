using System.Collections.Generic;

/// <summary>抽選の設定（Unityに依存しない）。GimmickPlacementSettings から作る。</summary>
public sealed class GimmickPlacementRules
{
    public IReadOnlyList<GimmickEntryRule> Entries { get; }
    public int MinCount { get; }
    public int MaxCount { get; }

    /// <summary>置ける区間の始まり（道上のm）。</summary>
    public float SectionStart { get; }

    /// <summary>置ける区間の終わり（道上のm）。</summary>
    public float SectionEnd { get; }

    /// <summary>ギミック同士の最低間隔（m）。</summary>
    public float MinSpacing { get; }

    // nullなら従来の抽選を維持する（指定配置・旧検証環境）。
    public GimmickDifficultyProfile DifficultyProfile { get; }
    public float ProgressStart { get; }

    public GimmickPlacementRules(IReadOnlyList<GimmickEntryRule> entries, int minCount, int maxCount,
        float sectionStart, float sectionEnd, float minSpacing)
        : this(entries, minCount, maxCount, sectionStart, sectionEnd, minSpacing, null, 0f) { }

    public GimmickPlacementRules(IReadOnlyList<GimmickEntryRule> entries, int minCount, int maxCount,
        float sectionStart, float sectionEnd, float minSpacing, GimmickDifficultyProfile difficultyProfile, float progressStart)
    {
        Entries = entries;
        MinCount = minCount;
        MaxCount = maxCount;
        SectionStart = sectionStart;
        SectionEnd = sectionEnd;
        MinSpacing = minSpacing;
        DifficultyProfile = difficultyProfile;
        ProgressStart = progressStart;
    }
}
