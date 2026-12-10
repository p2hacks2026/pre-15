/// <summary>抽選で決まったギミック1個の配置（データ）。</summary>
public readonly struct GimmickPlacement
{
    /// <summary>通信時のギミック番号（0〜63）。</summary>
    public int Id { get; }

    /// <summary>設定の候補（GimmickSpawnEntry）の番号。</summary>
    public int EntryIndex { get; }

    /// <summary>候補の言葉の番号。言葉を上書きしないときは -1。</summary>
    public int WordIndex { get; }

    /// <summary>担当色の番号（色表の番号）。色を指定しないときは -1。</summary>
    public int ColorSlot { get; }

    /// <summary>道上の位置（ステージ原点からのm）。</summary>
    public float TrackPosition { get; }

    public GimmickPlacement(int id, int entryIndex, int wordIndex, int colorSlot, float trackPosition)
    {
        Id = id;
        EntryIndex = entryIndex;
        WordIndex = wordIndex;
        ColorSlot = colorSlot;
        TrackPosition = trackPosition;
    }
}
