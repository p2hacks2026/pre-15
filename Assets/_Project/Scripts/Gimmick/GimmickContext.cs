/// <summary>条件判定に渡す1回の発話の情報（データ）。</summary>
public readonly struct GimmickContext
{
    /// <summary>認識した言葉。</summary>
    public string Text { get; }

    /// <summary>言った人。</summary>
    public RunnerMember Speaker { get; }

    /// <summary>先頭・担当色の確認に使う。</summary>
    public LeaderSwitch LeaderSwitch { get; }

    /// <summary>発話の声量(0〜1)。話者本人がロビーで設定した最小〜最大で換算した値。渡さないときは 0。</summary>
    public float Passion { get; }

    public GimmickContext(string text, RunnerMember speaker, LeaderSwitch leaderSwitch)
        : this(text, speaker, leaderSwitch, 0f)
    {
    }

    /// <summary>普通の声と大声の境目(声量%)。判定する端末の設定。</summary>
    public float LoudThresholdPercent { get; }

    public GimmickContext(string text, RunnerMember speaker, LeaderSwitch leaderSwitch, float passion)
        : this(text, speaker, leaderSwitch, passion, 75f)
    {
    }

    public GimmickContext(string text, RunnerMember speaker, LeaderSwitch leaderSwitch, float passion, float loudThresholdPercent)
    {
        LoudThresholdPercent = loudThresholdPercent;
        Text = text;
        Speaker = speaker;
        LeaderSwitch = leaderSwitch;
        Passion = passion;
    }
}
