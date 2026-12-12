using Unity.Netcode;

/// <summary>ホストが確定した本人向けの発話結果。認識文字列は本人側だけに保持する。</summary>
public readonly struct RunnerVoiceFeedback
{
    public enum Kind : byte
    {
        Recognized, NoTarget, Accepted, Completed, Rejected,
        TooQuiet, TooLoud, WrongSpeaker, WrongPosition, WrongTiming, WrongWord, AlreadySpoken, WrongOrder
    }

    private const byte Version = 1;
    public const int BufferSize = sizeof(byte) * 2 + sizeof(ulong) * 2 + sizeof(int);
    public ulong RoundId { get; }
    public ulong Sequence { get; }
    public int GimmickId { get; }
    public Kind Result { get; }
    public bool IsClearFailure => (byte)Result >= (byte)Kind.TooQuiet && (byte)Result <= (byte)Kind.WrongOrder;

    public RunnerVoiceFeedback(ulong roundId, ulong sequence, int gimmickId, Kind result)
    {
        RoundId = roundId;
        Sequence = sequence;
        GimmickId = gimmickId;
        Result = result;
    }

    internal static Kind ClassifyFailure(string reason, bool isLoud)
    {
        if (reason == GimmickSpeechCondition.VolumeMismatchReason) return isLoud ? Kind.TooLoud : Kind.TooQuiet;
        if (reason == "担当色が違います" || reason == "担当者が違います" || reason == "担当する役割が違います")
            return Kind.WrongSpeaker;
        if (reason == "列の位置が違います") return Kind.WrongPosition;
        if (reason == "発話受付時間外です") return Kind.WrongTiming;
        if (reason == "発話順序が違います") return Kind.WrongOrder;
        if (reason == "言葉が違います") return Kind.WrongWord;
        if (reason == "この受付では発話済みです") return Kind.AlreadySpoken;
        if (reason != null && reason.StartsWith("大声が必要です")) return Kind.TooQuiet;
        if (reason != null && reason.StartsWith("声が大きすぎます")) return Kind.TooLoud;
        return Kind.Rejected;
    }

    public void Write(ref FastBufferWriter writer)
    {
        writer.WriteValueSafe(Version);
        writer.WriteValueSafe(RoundId);
        writer.WriteValueSafe(Sequence);
        writer.WriteValueSafe(GimmickId);
        writer.WriteValueSafe((byte)Result);
    }

    public static bool TryRead(ref FastBufferReader reader, out RunnerVoiceFeedback feedback)
    {
        feedback = default;
        if (reader.Length - reader.Position != BufferSize || !reader.TryBeginRead(BufferSize)) return false;
        reader.ReadValueSafe(out byte version);
        reader.ReadValueSafe(out ulong round);
        reader.ReadValueSafe(out ulong sequence);
        reader.ReadValueSafe(out int gimmick);
        reader.ReadValueSafe(out byte result);
        if (version != Version || sequence == 0 || gimmick < -1 || gimmick >= 64 ||
            result < (byte)Kind.NoTarget || result > (byte)Kind.WrongOrder) return false;
        feedback = new RunnerVoiceFeedback(round, sequence, gimmick, (Kind)result);
        return true;
    }
}
