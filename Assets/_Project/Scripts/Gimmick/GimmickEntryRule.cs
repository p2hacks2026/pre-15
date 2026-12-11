/// <summary>抽選に使う候補1種の条件（Unityに依存しない）。</summary>
public readonly struct GimmickEntryRule
{
    /// <summary>出現の重み（0なら出ない）。</summary>
    public float Weight { get; }
    public int Difficulty { get; }

    /// <summary>1回のプレイでの最大数。0は無制限。</summary>
    public int MaxCount { get; }

    /// <summary>候補の言葉の数。0なら言葉を上書きしない。</summary>
    public int WordCount { get; }

    /// <summary>担当色を抽選するか。</summary>
    public bool UsePlayerColor { get; }

    /// <summary>このギミックが止まる距離（m）。</summary>
    public float StopDistance { get; }

    public GimmickEntryRule(float weight, int maxCount, int wordCount, bool usePlayerColor, float stopDistance)
        : this(weight, maxCount, wordCount, usePlayerColor, stopDistance, 1) { }

    public GimmickEntryRule(float weight, int maxCount, int wordCount, bool usePlayerColor, float stopDistance, int difficulty)
    {
        Weight = weight;
        Difficulty = difficulty;
        MaxCount = maxCount;
        WordCount = wordCount;
        UsePlayerColor = usePlayerColor;
        StopDistance = stopDistance;
    }
}
