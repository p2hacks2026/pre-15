/// <summary>条件の表示・同期に使う値。番号はルートからの深さ優先順で固定する。</summary>
public readonly struct GimmickNodeProgress
{
    public const int MaxNodes = 32;
    public const int MaxCount = ushort.MaxValue;
    // HUDの回数アイコン10個。各3bitで0=不明、1〜4=担当色番号+1を保持する。
    public const int MaxCountColorSlots = 10;
    public int NodeId { get; }
    public int Current { get; }
    public bool IsActive { get; }
    public bool IsComplete { get; }
    public float Elapsed { get; }
    public int SpeakerCount { get; }

    /// <summary>発話済みの担当色の番号(0〜3)をビットで表した値。</summary>
    public int SpokenMask { get; }
    public uint CountColors { get; }

    public bool HasTiming { get; }
    public bool IsAccepting { get; }
    public bool IsInitialWait { get; }
    public float TimingRemaining { get; }
    public float SecondsUntilNextAcceptance => HasTiming && !IsAccepting ? TimingRemaining : 0f;

    /// <summary>指定した回数枠の担当色番号。不明なら-1。</summary>
    public int GetCountColorIndex(int slot) => DecodeCountColor(CountColors, slot);

    public static int DecodeCountColor(uint colors, int slot) =>
        slot >= 0 && slot < MaxCountColorSlots ? (int)((colors >> (slot * 3)) & 7u) - 1 : -1;

    internal static uint SetCountColor(uint colors, int slot, int index)
    {
        if (slot < 0 || slot >= MaxCountColorSlots) return colors;
        int shift = slot * 3;
        uint value = index >= 0 && index < 4 ? (uint)(index + 1) : 0u;
        return (colors & ~(7u << shift)) | (value << shift);
    }

    internal static uint TrimCountColors(uint colors, int count)
    {
        int slots = System.Math.Max(0, System.Math.Min(count, MaxCountColorSlots));
        return colors & ((1u << (slots * 3)) - 1u);
    }

    internal static bool ValidateCountColors(uint colors, int count, int capacity)
    {
        if (colors != TrimCountColors(colors, count)) return false;
        for (int i = 0; i < MaxCountColorSlots; i++)
            if (DecodeCountColor(colors, i) >= capacity) return false;
        return true;
    }

    public bool HasProgress => HasTiming || Current > 0 || IsActive || IsComplete || Elapsed > 0f || SpeakerCount > 0;

    public GimmickNodeProgress(int nodeId, int current, bool isActive, bool isComplete, float elapsed, int speakerCount,
        int spokenMask = 0, bool hasTiming = false, bool isAccepting = false,
        bool isInitialWait = false, float timingRemaining = 0f, uint countColors = 0)
    {
        NodeId = nodeId;
        Current = current;
        IsActive = isActive;
        IsComplete = isComplete;
        Elapsed = elapsed;
        SpeakerCount = speakerCount;
        SpokenMask = spokenMask;
        CountColors = countColors;
        HasTiming = hasTiming;
        IsAccepting = isAccepting;
        IsInitialWait = isInitialWait;
        TimingRemaining = timingRemaining;
    }
}
