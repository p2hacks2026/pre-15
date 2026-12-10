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

    public bool HasProgress => Current > 0 || IsActive || IsComplete || Elapsed > 0f || SpeakerCount > 0;

    public GimmickNodeProgress(int nodeId, int current, bool isActive, bool isComplete, float elapsed, int speakerCount)
    {
        NodeId = nodeId;
        Current = current;
        IsActive = isActive;
        IsComplete = isComplete;
        Elapsed = elapsed;
        SpeakerCount = speakerCount;
    }
}
