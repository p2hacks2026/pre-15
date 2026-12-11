using System;
using System.Text;
using Unity.Netcode;

/// <summary>ギミックの配置計画とその受信確認(Ack)の読み書き。不正な値は読み取りに失敗させる。</summary>
public static class GimmickPlacementMessage
{
    private const byte FormatVersion = 1;
    private const int MaxItems = 64;
    private const int ItemSize = 8;
    private const int HeaderSize = 1 + sizeof(ulong) + sizeof(int) * 2 + 1;
    public const int PlanBufferSize = HeaderSize + MaxItems * ItemSize;
    private const int MaxReasonBytes = 120;
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
    public const int AckBufferSize = 1 + sizeof(ulong) + 1 + sizeof(ushort) + MaxReasonBytes;

    public static bool TryWritePlan(ref FastBufferWriter writer, GimmickPlacementPlan plan)
    {
        if (plan == null || plan.Items.Count > MaxItems || !writer.TryBeginWrite(HeaderSize + plan.Items.Count * ItemSize)) return false;
        writer.WriteValueSafe(FormatVersion);
        writer.WriteValueSafe(plan.RoundId);
        writer.WriteValueSafe(plan.Seed);
        writer.WriteValueSafe(plan.Signature);
        writer.WriteValueSafe((byte)plan.Items.Count);
        foreach (GimmickPlacement item in plan.Items)
        {
            if (item.Id < 0 || item.Id > 63 || item.EntryIndex < 0 || item.EntryIndex > 255 ||
                item.WordIndex < -1 || item.WordIndex > 127 || item.ColorSlot < -1 || item.ColorSlot > 127) return false;
            writer.WriteValueSafe((byte)item.Id);
            writer.WriteValueSafe((byte)item.EntryIndex);
            writer.WriteValueSafe((sbyte)item.WordIndex);
            writer.WriteValueSafe((sbyte)item.ColorSlot);
            writer.WriteValueSafe(item.TrackPosition);
        }

        return true;
    }

    public static bool TryReadPlan(ref FastBufferReader reader, out GimmickPlacementPlan plan)
    {
        plan = null;
        if (reader.Length > PlanBufferSize || !reader.TryBeginRead(HeaderSize)) return false;
        try
        {
            reader.ReadValueSafe(out byte version);
            reader.ReadValueSafe(out ulong roundId);
            reader.ReadValueSafe(out int seed);
            reader.ReadValueSafe(out int signature);
            reader.ReadValueSafe(out byte count);
            if (version != FormatVersion || roundId == 0 || count > MaxItems ||
                reader.Length - reader.Position != count * ItemSize || !reader.TryBeginRead(count * ItemSize)) return false;
            var items = new GimmickPlacement[count];
            for (int i = 0; i < count; i++)
            {
                reader.ReadValueSafe(out byte id);
                reader.ReadValueSafe(out byte entry);
                reader.ReadValueSafe(out sbyte word);
                reader.ReadValueSafe(out sbyte color);
                reader.ReadValueSafe(out float position);
                if (id > 63 || word < -1 || color < -1 || float.IsNaN(position) || float.IsInfinity(position) || position < 0f) return false;
                items[i] = new GimmickPlacement(id, entry, word, color, position);
            }

            plan = new GimmickPlacementPlan(roundId, seed, signature, items);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    /// <summary>受信確認。ok が false のときは、拒否した理由(短い文)を添える。</summary>
    public static bool TryWriteAck(ref FastBufferWriter writer, ulong roundId, bool ok, string reason)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(ok || string.IsNullOrEmpty(reason) ? "" : reason);
        if (bytes.Length > MaxReasonBytes) Array.Resize(ref bytes, MaxReasonBytes);
        // 途中で切れた文字は読み取り側で弾かれるため、切り詰めは文字境界に合わせる。
        while (bytes.Length > 0 && (bytes[bytes.Length - 1] & 0xC0) == 0x80) Array.Resize(ref bytes, bytes.Length - 1);
        if (roundId == 0 || !writer.TryBeginWrite(1 + sizeof(ulong) + 1 + sizeof(ushort) + bytes.Length)) return false;
        writer.WriteValueSafe(FormatVersion);
        writer.WriteValueSafe(roundId);
        writer.WriteValueSafe((byte)(ok ? 1 : 0));
        writer.WriteValueSafe((ushort)bytes.Length);
        foreach (byte value in bytes) writer.WriteValueSafe(value);
        return true;
    }

    public static bool TryReadAck(ref FastBufferReader reader, out ulong roundId, out bool ok, out string reason)
    {
        roundId = 0;
        ok = false;
        reason = null;
        if (reader.Length > AckBufferSize || !reader.TryBeginRead(1 + sizeof(ulong) + 1 + sizeof(ushort))) return false;
        try
        {
            reader.ReadValueSafe(out byte version);
            reader.ReadValueSafe(out ulong round);
            reader.ReadValueSafe(out byte okValue);
            reader.ReadValueSafe(out ushort length);
            if (version != FormatVersion || round == 0 || okValue > 1 || length > MaxReasonBytes ||
                reader.Length - reader.Position != length || !reader.TryBeginRead(length)) return false;
            var bytes = new byte[length];
            for (int i = 0; i < bytes.Length; i++) reader.ReadValueSafe(out bytes[i]);
            reason = StrictUtf8.GetString(bytes);
            roundId = round;
            ok = okValue == 1;
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
