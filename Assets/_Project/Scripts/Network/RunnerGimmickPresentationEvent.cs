using Unity.Netcode;

/// <summary>スナップショットから漏れる一度きりの演出通知。条件の判定結果は変更しない。</summary>
public readonly struct RunnerGimmickPresentationEvent
{
    private const byte FormatVersion = 1;
    public const int BufferSize = 20;

    public ulong RoundId { get; }
    public ulong Sequence { get; }
    public int GimmickId { get; }
    public GimmickPresentationPhase Phase { get; }
    public int NodeId { get; }

    public RunnerGimmickPresentationEvent(ulong roundId, ulong sequence, int gimmickId,
        GimmickPresentationPhase phase, int nodeId)
    {
        RoundId = roundId;
        Sequence = sequence;
        GimmickId = gimmickId;
        Phase = phase;
        NodeId = nodeId;
    }

    public void Write(ref FastBufferWriter writer)
    {
        writer.WriteValueSafe(FormatVersion);
        writer.WriteValueSafe(RoundId);
        writer.WriteValueSafe(Sequence);
        writer.WriteValueSafe((byte)GimmickId);
        writer.WriteValueSafe((byte)Phase);
        writer.WriteValueSafe((byte)(NodeId + 1));
    }

    public static bool TryRead(ref FastBufferReader reader, out RunnerGimmickPresentationEvent value)
    {
        value = default;
        if (reader.Length != BufferSize || !reader.TryBeginRead(BufferSize)) return false;
        reader.ReadValueSafe(out byte version);
        reader.ReadValueSafe(out ulong round);
        reader.ReadValueSafe(out ulong sequence);
        reader.ReadValueSafe(out byte id);
        reader.ReadValueSafe(out byte phase);
        reader.ReadValueSafe(out byte node);
        if (version != FormatVersion || sequence == 0 || id >= 64 ||
            phase > (byte)GimmickPresentationPhase.ConditionCompleted ||
            node > GimmickNodeProgress.MaxNodes ||
            (phase != (byte)GimmickPresentationPhase.ConditionCompleted && node != 0)) return false;
        value = new RunnerGimmickPresentationEvent(round, sequence, id, (GimmickPresentationPhase)phase, node - 1);
        return reader.Position == reader.Length;
    }
}
