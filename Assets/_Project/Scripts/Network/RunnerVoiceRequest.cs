using System;
using System.Text;
using Unity.Netcode;

/// <summary>発話要求。話者IDはデータに含めず、NGOの送信元から特定する。</summary>
public static class RunnerVoiceRequest
{
    private const byte FormatVersion = 3;
    private const int MaxWordBytes = 192;
    public const int BufferSize = 1 + sizeof(ulong) * 2 + sizeof(float) + sizeof(ushort) + MaxWordBytes;
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    /// <summary>声量(0〜1)を 0〜1 に収める。</summary>
    public static float ClampPassion(float passion) => Math.Min(1f, Math.Max(0f, passion));

    public static bool IsValid(ulong sequence, string word) => IsValid(sequence, word, 0f);

    public static bool IsValid(ulong sequence, string word, float passion)
    {
        if (sequence == 0 || string.IsNullOrWhiteSpace(word) || float.IsNaN(passion) || float.IsInfinity(passion)) return false;
        foreach (char c in word) if (char.IsControl(c)) return false;
        try
        {
            return StrictUtf8.GetByteCount(word) <= MaxWordBytes;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public static bool TryWrite(ref FastBufferWriter writer, ulong sequence, string word, float passion) =>
        TryWrite(ref writer, 0, sequence, word, passion);

    public static bool TryWrite(ref FastBufferWriter writer, ulong roundId, ulong sequence, string word, float passion)
    {
        if (!IsValid(sequence, word, passion)) return false;
        byte[] bytes = StrictUtf8.GetBytes(word);
        if (!writer.TryBeginWrite(1 + sizeof(ulong) * 2 + sizeof(float) + sizeof(ushort) + bytes.Length)) return false;
        writer.WriteValueSafe(FormatVersion);
        writer.WriteValueSafe(roundId);
        writer.WriteValueSafe(sequence);
        writer.WriteValueSafe(ClampPassion(passion));
        writer.WriteValueSafe((ushort)bytes.Length);
        foreach (byte value in bytes) writer.WriteValueSafe(value);
        return true;
    }

    public static bool TryRead(ref FastBufferReader reader, out ulong sequence, out string word, out float passion) =>
        TryRead(ref reader, out _, out sequence, out word, out passion);

    public static bool TryRead(ref FastBufferReader reader, out ulong roundId, out ulong sequence, out string word, out float passion)
    {
        roundId = 0;
        sequence = 0;
        word = null;
        passion = 0f;
        if (reader.Length > BufferSize || !reader.TryBeginRead(1 + sizeof(ulong) * 2 + sizeof(float) + sizeof(ushort))) return false;
        try
        {
            reader.ReadValueSafe(out byte version);
            reader.ReadValueSafe(out ulong round);
            reader.ReadValueSafe(out ulong number);
            reader.ReadValueSafe(out float level);
            reader.ReadValueSafe(out ushort length);
            if (version != FormatVersion || number == 0 || length == 0 || length > MaxWordBytes ||
                reader.Length - reader.Position != length || !reader.TryBeginRead(length)) return false;
            var bytes = new byte[length];
            for (int i = 0; i < bytes.Length; i++) reader.ReadValueSafe(out bytes[i]);
            string value = StrictUtf8.GetString(bytes);
            if (!IsValid(number, value, level)) return false;
            roundId = round;
            sequence = number;
            word = value;
            passion = ClampPassion(level);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}
