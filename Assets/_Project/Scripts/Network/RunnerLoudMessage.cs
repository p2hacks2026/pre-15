using Unity.Netcode;

/// <summary>
/// 発声演出の通知。音声は含めず、種類と強さを1バイトに丸めて送る。
/// 0は演出なし、1〜127は通常発声(白い波紋)、128〜255は大声(共鳴対象)。
/// </summary>
public static class RunnerLoudMessage
{
    private const byte FormatVersion = 2;
    private const byte LoudLevelMin = 128;
    public const int BufferSize = 32;

    /// <summary>大声の強さ(0〜1)を128〜255に丸める。大声でないなら0。</summary>
    public static byte Encode(bool isLoud, float intensity) =>
        isLoud ? (byte)(LoudLevelMin + UnityEngine.Mathf.RoundToInt(UnityEngine.Mathf.Clamp01(intensity) * 127f)) : (byte)0;

    /// <summary>通常発声の強さ(0〜1)を1〜127に丸める。</summary>
    public static byte EncodeNormal(float intensity) =>
        (byte)(1 + UnityEngine.Mathf.RoundToInt(UnityEngine.Mathf.Clamp01(intensity) * 126f));

    public static bool IsLoud(byte level) => level >= LoudLevelMin;
    public static bool IsNormal(byte level) => level != 0 && !IsLoud(level);

    /// <summary>種類ごとの強さ(0〜1)に戻す。</summary>
    public static float Decode(byte level) =>
        level == 0 ? 0f : IsLoud(level) ? (level - LoudLevelMin) / 127f : (level - 1) / 126f;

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
