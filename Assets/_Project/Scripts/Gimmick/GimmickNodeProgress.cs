/// <summary>条件の表示・同期に使う値。番号はルートからの深さ優先順で固定する。</summary>
public readonly struct GimmickNodeProgress
{
    public const int MaxNodes = 32;
    public const int MaxCount = ushort.MaxValue;
    public int NodeId { get; }
    public int Current { get; }
    public bool IsActive { get; }
    public bool IsComplete { get; }
    public float Elapsed { get; }
    public int SpeakerCount { get; }

    /// <summary>発話済みの担当色の番号(0〜3)をビットで表した値。</summary>
    public int SpokenMask { get; }

    public bool HasProgress => Current > 0 || IsActive || IsComplete || Elapsed > 0f || SpeakerCount > 0;

    public GimmickNodeProgress(int nodeId, int current, bool isActive, bool isComplete, float elapsed, int speakerCount,
        int spokenMask = 0)
    {
        NodeId = nodeId;
        Current = current;
        IsActive = isActive;
        IsComplete = isComplete;
        Elapsed = elapsed;
        SpeakerCount = speakerCount;
        SpokenMask = spokenMask;
    }
}
