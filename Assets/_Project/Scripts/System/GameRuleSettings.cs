using System;

/// <summary>プレイヤーが変更できるルーム設定。開発用設定は含めない。</summary>
public readonly struct GameRuleSettings : IEquatable<GameRuleSettings>
{
    public const int MinSectionCount = 5;
    public const int MaxSectionCount = 30;
    public const int DefaultSectionCount = 10;

    public GameMode Mode { get; }
    public int SectionCount { get; }
    public GameDifficulty Difficulty { get; }
    public LeaderCallMode CallMode { get; }

    public GameRuleSettings(GameMode mode, int sectionCount, GameDifficulty difficulty, LeaderCallMode callMode)
    {
        Mode = mode;
        SectionCount = sectionCount;
        Difficulty = difficulty;
        CallMode = callMode;
    }

    public static GameRuleSettings CreateDefault() =>
        new GameRuleSettings(GameMode.Random, DefaultSectionCount, GameDifficulty.Normal, LeaderCallMode.ColorAndName);

    public bool IsValid() =>
        Enum.IsDefined(typeof(GameMode), Mode) &&
        SectionCount >= MinSectionCount && SectionCount <= MaxSectionCount &&
        Enum.IsDefined(typeof(GameDifficulty), Difficulty) &&
        Enum.IsDefined(typeof(LeaderCallMode), CallMode);

    public bool Equals(GameRuleSettings other) =>
        Mode == other.Mode && SectionCount == other.SectionCount &&
        Difficulty == other.Difficulty && CallMode == other.CallMode;

    public override bool Equals(object obj) => obj is GameRuleSettings other && Equals(other);
    public override int GetHashCode() => ((int)Mode * 31 + SectionCount) * 31 * 31 + (int)Difficulty * 31 + (int)CallMode;
}
