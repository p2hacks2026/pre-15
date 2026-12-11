/// <summary>ルームの設定を保持し、開始からロビーへ戻るまで確定値を維持する。</summary>
public sealed class GameRuleSettingsStore
{
    public GameRuleSettings Settings { get; private set; } = GameRuleSettings.CreateDefault();
    public bool IsLocked { get; private set; }

    public bool TryUpdate(GameRuleSettings settings)
    {
        if (IsLocked || !settings.IsValid()) return false;
        // エンドレス選択中はランダム専用の値を変更できない。
        if (settings.Mode == GameMode.Endless &&
            (settings.SectionCount != Settings.SectionCount || settings.Difficulty != Settings.Difficulty))
            return false;
        Settings = settings;
        return true;
    }

    public bool TryLock()
    {
        if (!Settings.IsValid() || Settings.Mode != GameMode.Random) return false;
        IsLocked = true;
        return true;
    }

    public void Unlock() => IsLocked = false;

    public void Reset()
    {
        Settings = GameRuleSettings.CreateDefault();
        IsLocked = false;
    }

    // 送信元とスナップショットを検証した通信側からのみ使用する。
    internal void ApplyHostSettings(GameRuleSettings settings, bool locked)
    {
        Settings = settings;
        IsLocked = locked;
    }
}
