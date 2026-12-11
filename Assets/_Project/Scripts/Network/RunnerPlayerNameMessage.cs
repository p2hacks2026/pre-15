using System;
using System.Text;
using Unity.Netcode;

/// <summary>名前登録の要求・応答。送信元IDはNGOから取得する。</summary>
public static class RunnerPlayerNameMessage
{
    public const int BufferSize = 256;
    private const int MaxBytes = 240;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static void Write(ref FastBufferWriter writer, ulong requestId, bool success, string text)
    {
        byte[] bytes = Utf8.GetBytes(text ?? "");
        if (bytes.Length > MaxBytes) throw new ArgumentException("文字列が長すぎます");
        writer.WriteValueSafe(requestId);
        writer.WriteValueSafe((byte)(success ? 1 : 0));
        writer.WriteValueSafe((ushort)bytes.Length);
        foreach (byte value in bytes) writer.WriteValueSafe(value);
    }

    public static bool TryRead(ref FastBufferReader reader, out ulong requestId, out bool success, out string text)
    {
        requestId = 0; success = false; text = "";
        if (reader.Length > BufferSize || !reader.TryBeginRead(11)) return false;
        try
        {
            reader.ReadValueSafe(out requestId);
            reader.ReadValueSafe(out byte flag);
            reader.ReadValueSafe(out ushort length);
            if (requestId == 0 || flag > 1 || length > MaxBytes || reader.Length - reader.Position != length ||
                !reader.TryBeginRead(length)) return false;
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++) reader.ReadValueSafe(out bytes[i]);
            text = Utf8.GetString(bytes);
            success = flag == 1;
            return true;
        }
        catch (ArgumentException) { return false; }
        catch (OverflowException) { return false; }
    }
}
