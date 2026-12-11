using Unity.Netcode;

/// <summary>
/// 大声の強さの通知。音声は含めず、強さを1バイトに丸めて送る。
/// 0は大声ではない状態、1〜255は強さ(境目=1、声量100%=255)。
/// </summary>
public static class RunnerLoudMessage
{
    private const byte FormatVersion = 1;
    public const int BufferSize = 32;

    /// <summary>強さ(0〜1)を1〜255に丸める。大声でないなら0。</summary>
    public static byte Encode(bool isLoud, float intensity) =>
        isLoud ? (byte)(1 + UnityEngine.Mathf.RoundToInt(UnityEngine.Mathf.Clamp01(intensity) * 254f)) : (byte)0;

    /// <summary>丸めた値を強さ(0〜1)へ戻す。0は大声ではない。</summary>
    public static float Decode(byte level) => level == 0 ? 0f : (level - 1) / 254f;

    /// <summary>ゲスト→ホスト。話者はNGOの送信元から特定する。</summary>
    public static void WriteRequest(ref FastBufferWriter writer, ulong roundId, ulong sequence, byte level)
    {
        writer.WriteValueSafe(FormatVersion);
        writer.WriteValueSafe(roundId);
        writer.WriteValueSafe(sequence);
        writer.WriteValueSafe(level);
    }

    public static bool TryReadRequest(ref FastBufferReader reader, out ulong roundId, out ulong sequence, out byte level)
    {
        roundId = 0; sequence = 0; level = 0;
        if (reader.Length - reader.Position != 18 || !reader.TryBeginRead(18)) return false;
        reader.ReadValueSafe(out byte version);
        reader.ReadValueSafe(out roundId);
        reader.ReadValueSafe(out sequence);
        reader.ReadValueSafe(out level);
        return version == FormatVersion && sequence != 0;
    }

    /// <summary>ホスト→ゲスト。どの参加者の状態かを含める。</summary>
    public static void WriteState(ref FastBufferWriter writer, ulong roundId, ulong clientId, byte level)
    {
        writer.WriteValueSafe(FormatVersion);
        writer.WriteValueSafe(roundId);
        writer.WriteValueSafe(clientId);
        writer.WriteValueSafe(level);
    }

    public static bool TryReadState(ref FastBufferReader reader, out ulong roundId, out ulong clientId, out byte level)
    {
        roundId = 0; clientId = 0; level = 0;
        if (reader.Length - reader.Position != 18 || !reader.TryBeginRead(18)) return false;
        reader.ReadValueSafe(out byte version);
        reader.ReadValueSafe(out roundId);
        reader.ReadValueSafe(out clientId);
        reader.ReadValueSafe(out level);
        return version == FormatVersion;
    }
}
