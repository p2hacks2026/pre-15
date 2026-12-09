using System;
using Unity.Netcode;

/// <summary>ギミックの配置計画とその受信確認(Ack)の読み書き。不正な値は読み取りに失敗させる。</summary>
public static class GimmickPlacementMessage
{
    private const byte FormatVersion = 1;
    private const int MaxItems = 64;
    private const int ItemSize = 8;
    private const int HeaderSize = 1 + sizeof(ulong) + sizeof(int) * 2 + 1;
    public const int PlanBufferSize = HeaderSize + MaxItems * ItemSize;
    public const int AckBufferSize = 1 + sizeof(ulong);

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

    public static bool TryWriteAck(ref FastBufferWriter writer, ulong roundId)
    {
        if (roundId == 0 || !writer.TryBeginWrite(AckBufferSize)) return false;
        writer.WriteValueSafe(FormatVersion);
        writer.WriteValueSafe(roundId);
        return true;
    }

    public static bool TryReadAck(ref FastBufferReader reader, out ulong roundId)
    {
        roundId = 0;
        if (reader.Length != AckBufferSize || !reader.TryBeginRead(AckBufferSize)) return false;
        reader.ReadValueSafe(out byte version);
        reader.ReadValueSafe(out ulong round);
        if (version != FormatVersion || round == 0) return false;
        roundId = round;
        return true;
    }
}
