/// <summary>条件判定に渡す1回の発話の情報（データ）。</summary>
public readonly struct GimmickContext
{
    /// <summary>認識した言葉。</summary>
    public string Text { get; }

    /// <summary>言った人。</summary>
    public RunnerMember Speaker { get; }

    /// <summary>先頭・担当色の確認に使う。</summary>
    public LeaderSwitch LeaderSwitch { get; }

    public GimmickContext(string text, RunnerMember speaker, LeaderSwitch leaderSwitch)
    {
        Text = text;
        Speaker = speaker;
        LeaderSwitch = leaderSwitch;
    }
}
