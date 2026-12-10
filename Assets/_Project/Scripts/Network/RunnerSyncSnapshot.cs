using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>列の全状態。配列の順序が先頭からの並び順を表す。</summary>
public sealed class RunnerSyncSnapshot
{
    private const byte FormatVersion = 4;
    public const int BufferSize = 1024;
    private const int MaxProgress = 255;
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    public struct Member
    {
        public ulong ClientId;
        public int JoinNumber;
        public Color Color;
        public FixedString64Bytes PlayerName;
        public FixedString64Bytes CallWord;
    }

    public ulong Revision { get; }
    public float Distance { get; }
    public bool IsStopped { get; }
    public bool IsStarted { get; }
    public ulong OpenedObstacleMask { get; }
    public IReadOnlyList<Member> Members { get; }

    /// <summary>未突破で進捗が1以上のギミックの(番号, 進捗)。</summary>
    public IReadOnlyList<(int id, int current)> GimmickProgress { get; }
    public ulong RoundId { get; }
    public RunnerGameSync.Phase GamePhase { get; }
    public float MonsterGap { get; }
    public float MonsterElapsed { get; }
    public float MonsterSpeed { get; }
    public bool HasCaught { get; }

    public RunnerSyncSnapshot(ulong revision, float distance, bool stopped, bool started, Member[] members, ulong openedObstacleMask = 0,
        ulong roundId = 0, RunnerGameSync.Phase gamePhase = RunnerGameSync.Phase.Waiting,
        float monsterGap = 0f, float monsterElapsed = 0f, float monsterSpeed = 0f, bool hasCaught = false,
        IReadOnlyList<(int id, int current)> gimmickProgress = null)
    {
        GimmickProgress = gimmickProgress ?? Array.Empty<(int, int)>();
        Revision = revision;
        Distance = distance;
        IsStopped = stopped;
        IsStarted = started;
        OpenedObstacleMask = openedObstacleMask;
        Members = Array.AsReadOnly(members);
        RoundId = roundId;
        GamePhase = roundId == 0 ? (started ? RunnerGameSync.Phase.Playing : RunnerGameSync.Phase.Waiting) : gamePhase;
        MonsterGap = monsterGap;
        MonsterElapsed = monsterElapsed;
        MonsterSpeed = monsterSpeed;
        HasCaught = hasCaught;
    }

    public void Write(ref FastBufferWriter writer)
    {
        writer.WriteValueSafe(FormatVersion);
        writer.WriteValueSafe(Revision);
        writer.WriteValueSafe(Distance);
        writer.WriteValueSafe((byte)(IsStopped ? 1 : 0));
        writer.WriteValueSafe((byte)(IsStarted ? 1 : 0));
        writer.WriteValueSafe(OpenedObstacleMask);
        writer.WriteValueSafe((byte)GimmickProgress.Count);
        foreach ((int id, int current) in GimmickProgress)
        {
            writer.WriteValueSafe((byte)id);
            writer.WriteValueSafe((byte)Math.Min(current, MaxProgress));
        }
        writer.WriteValueSafe(RoundId);
        writer.WriteValueSafe((byte)GamePhase);
        writer.WriteValueSafe(MonsterGap);
        writer.WriteValueSafe(MonsterElapsed);
        writer.WriteValueSafe(MonsterSpeed);
        writer.WriteValueSafe((byte)(HasCaught ? 1 : 0));
        writer.WriteValueSafe(Members.Count);
        foreach (Member member in Members)
        {
            writer.WriteValueSafe(member.ClientId);
            writer.WriteValueSafe(member.JoinNumber);
            writer.WriteValueSafe(member.Color.r);
            writer.WriteValueSafe(member.Color.g);
            writer.WriteValueSafe(member.Color.b);
            writer.WriteValueSafe(member.Color.a);
            WriteString(ref writer, member.PlayerName);
            WriteString(ref writer, member.CallWord);
        }
    }

    public static bool TryRead(ref FastBufferReader reader, int capacity, out RunnerSyncSnapshot snapshot)
    {
        snapshot = null;
        if (reader.Length > BufferSize || capacity < 2 || capacity > 4) return false;
        try
        {
            reader.ReadValueSafe(out byte version);
            if (version != FormatVersion) return false;
            reader.ReadValueSafe(out ulong revision);
            reader.ReadValueSafe(out float distance);
            reader.ReadValueSafe(out byte stoppedValue);
            reader.ReadValueSafe(out byte startedValue);
            if (stoppedValue > 1 || startedValue > 1) return false;
            bool stopped = stoppedValue == 1;
            bool started = startedValue == 1;
            reader.ReadValueSafe(out ulong openedObstacleMask);
            if (!started && openedObstacleMask != 0) return false;
            reader.ReadValueSafe(out byte progressCount);
            if (progressCount > 64 || (!started && progressCount != 0)) return false;
            var progress = new List<(int, int)>(progressCount);
            ulong progressIds = 0;
            for (int i = 0; i < progressCount; i++)
            {
                reader.ReadValueSafe(out byte progressId);
                reader.ReadValueSafe(out byte progressValue);
                if (progressId > 63 || progressValue == 0 || (progressIds & (1UL << progressId)) != 0 ||
                    (openedObstacleMask & (1UL << progressId)) != 0) return false;
                progressIds |= 1UL << progressId;
                progress.Add((progressId, progressValue));
            }
            reader.ReadValueSafe(out ulong roundId);
            reader.ReadValueSafe(out byte phaseValue);
            reader.ReadValueSafe(out float monsterGap);
            reader.ReadValueSafe(out float monsterElapsed);
            reader.ReadValueSafe(out float monsterSpeed);
            reader.ReadValueSafe(out byte caughtValue);
            if (phaseValue > (byte)RunnerGameSync.Phase.Failed || caughtValue > 1 ||
                !IsFinite(monsterGap) || monsterGap < 0f ||
                !IsFinite(monsterElapsed) || monsterElapsed < 0f ||
                !IsFinite(monsterSpeed) || monsterSpeed < 0f) return false;
            var phase = (RunnerGameSync.Phase)phaseValue;
            bool finished = phase == RunnerGameSync.Phase.Cleared || phase == RunnerGameSync.Phase.Failed;
            if (started != (phase != RunnerGameSync.Phase.Waiting) ||
                (finished && !stopped) || (caughtValue == 1 && phase != RunnerGameSync.Phase.Failed) ||
                (phase == RunnerGameSync.Phase.Waiting && monsterElapsed != 0f) ||
                (roundId == 0 && (finished || monsterGap != 0f || monsterElapsed != 0f ||
                    monsterSpeed != 0f || caughtValue != 0))) return false;
            reader.ReadValueSafe(out int count);
            if (revision == 0 || !IsFinite(distance) || distance < 0f || count < 1 || count > capacity ||
                (started && count < 2) || (!started && (!stopped || distance != 0f))) return false;

            var members = new Member[count];
            var ids = new HashSet<ulong>();
            var numbers = new HashSet<int>();
            var names = new HashSet<string>();
            var words = new HashSet<string>();
            for (int i = 0; i < count; i++)
            {
                reader.ReadValueSafe(out ulong clientId);
                reader.ReadValueSafe(out int joinNumber);
                reader.ReadValueSafe(out float r);
                reader.ReadValueSafe(out float g);
                reader.ReadValueSafe(out float b);
                reader.ReadValueSafe(out float a);
                if (!TryReadString(ref reader, out FixedString64Bytes name) ||
                    !TryReadString(ref reader, out FixedString64Bytes word)) return false;
                if (joinNumber < 1 || !ids.Add(clientId) || !numbers.Add(joinNumber) ||
                    !IsColorChannel(r) || !IsColorChannel(g) || !IsColorChannel(b) || !IsColorChannel(a) ||
                    name.Length == 0 || word.Length == 0 || !names.Add(name.ToString()) || !words.Add(word.ToString())) return false;
                members[i] = new Member
                {
                    ClientId = clientId, JoinNumber = joinNumber,
                    Color = new Color(r, g, b, a), PlayerName = name, CallWord = word
                };
            }
            if (!ids.Contains(NetworkManager.ServerClientId) || reader.Position != reader.Length) return false;
            snapshot = new RunnerSyncSnapshot(revision, distance, stopped, started, members, openedObstacleMask,
                roundId, phase, monsterGap, monsterElapsed, monsterSpeed, caughtValue == 1, progress);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // 文字列長を先に確認し、不正な長さを固定長バッファへ渡さない。
    private static void WriteString(ref FastBufferWriter writer, FixedString64Bytes value)
    {
        writer.WriteValueSafe((byte)value.Length);
        for (int i = 0; i < value.Length; i++) writer.WriteValueSafe(value[i]);
    }

    private static bool TryReadString(ref FastBufferReader reader, out FixedString64Bytes value)
    {
        value = default;
        reader.ReadValueSafe(out byte length);
        if (length == 0 || length > 61 || !reader.TryBeginRead(length)) return false;
        var bytes = new byte[length];
        for (int i = 0; i < length; i++) reader.ReadValueSafe(out bytes[i]);
        string text = StrictUtf8.GetString(bytes);
        if (string.IsNullOrWhiteSpace(text) || text.IndexOf('\0') >= 0) return false;
        value = new FixedString64Bytes(text);
        return true;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool IsColorChannel(float value) => IsFinite(value) && value >= 0f && value <= 1f;
}
