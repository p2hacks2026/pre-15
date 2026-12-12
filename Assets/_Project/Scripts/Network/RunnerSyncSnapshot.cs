using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>列の全状態。配列の順序が先頭からの並び順を表す。</summary>
public sealed class RunnerSyncSnapshot
{
    private const byte FormatVersion = 15;
    // 最大32条件の残り時間・回数色と4人分の名前を収容する。
    public const int BufferSize = 1400;
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    public struct Member
    {
        public ulong ClientId;
        public int JoinNumber;
        public Color Color;
        public FixedString64Bytes PlayerName;
        public FixedString64Bytes CallWord;
        public byte RunMotion;
    }

    public GameRuleSettings RuleSettings { get; }
    public ulong Revision { get; }
    public float Distance { get; }
    public bool IsStopped { get; }
    public bool IsStarted { get; }
    public ulong OpenedObstacleMask { get; }
    public IReadOnlyList<Member> Members { get; }

    /// <summary>待機中または突破直後のギミックの条件別進捗。番号は深さ優先順で固定する。</summary>
    public IReadOnlyList<(int id, GimmickNodeProgress progress)> GimmickProgress { get; }
    public ulong RoundId { get; }
    public RunnerGameSync.Phase GamePhase { get; }
    public float MonsterGap { get; }
    public float MonsterElapsed { get; }
    public float MonsterSpeed { get; }
    public bool HasCaught { get; }
    public float MonsterArrivalTime { get; }
    public byte StartVoiceCount { get; }
    public byte StartVoiceMask { get; }
    public byte GoalDoorState { get; }
    public byte GoalVoiceCount { get; }
    public byte GoalVoiceMask { get; }

    public RunnerSyncSnapshot(ulong revision, float distance, bool stopped, bool started, Member[] members, ulong openedObstacleMask = 0,
        ulong roundId = 0, RunnerGameSync.Phase gamePhase = RunnerGameSync.Phase.Waiting,
        float monsterGap = 0f, float monsterElapsed = 0f, float monsterSpeed = 0f, bool hasCaught = false,
        IReadOnlyList<(int id, GimmickNodeProgress progress)> gimmickProgress = null, float monsterArrivalTime = 0f,
        GameRuleSettings? ruleSettings = null, byte startVoiceCount = 0, byte startVoiceMask = 0,
        byte goalDoorState = 0, byte goalVoiceCount = 0, byte goalVoiceMask = 0)
    {
        RuleSettings = ruleSettings ?? GameRuleSettings.CreateDefault();
        GimmickProgress = gimmickProgress ?? Array.Empty<(int, GimmickNodeProgress)>();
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
        MonsterArrivalTime = monsterArrivalTime;
        StartVoiceCount = startVoiceCount;
        StartVoiceMask = startVoiceMask;
        GoalDoorState = goalDoorState;
        GoalVoiceCount = goalVoiceCount;
        GoalVoiceMask = goalVoiceMask;
    }

    public void Write(ref FastBufferWriter writer)
    {
        writer.WriteValueSafe(FormatVersion);
        writer.WriteValueSafe((byte)RuleSettings.Mode);
        writer.WriteValueSafe((byte)RuleSettings.SectionCount);
        writer.WriteValueSafe((byte)RuleSettings.Difficulty);
        writer.WriteValueSafe((byte)RuleSettings.CallMode);
        writer.WriteValueSafe(Revision);
        writer.WriteValueSafe(Distance);
        writer.WriteValueSafe((byte)(IsStopped ? 1 : 0));
        writer.WriteValueSafe((byte)(IsStarted ? 1 : 0));
        writer.WriteValueSafe(OpenedObstacleMask);
        writer.WriteValueSafe((byte)GimmickProgress.Count);
        foreach ((int id, GimmickNodeProgress progress) in GimmickProgress)
        {
            writer.WriteValueSafe((byte)id);
            writer.WriteValueSafe((byte)progress.NodeId);
            writer.WriteValueSafe((ushort)progress.Current);
            writer.WriteValueSafe((byte)((progress.IsActive ? 1 : 0) | (progress.IsComplete ? 2 : 0) |
                (progress.HasTiming ? 4 : 0) | (progress.IsAccepting ? 8 : 0) | (progress.IsInitialWait ? 16 : 0) |
                (progress.CountColors != 0 ? 32 : 0)));
            writer.WriteValueSafe(progress.Elapsed);
            writer.WriteValueSafe((byte)progress.SpeakerCount);
            writer.WriteValueSafe((byte)progress.SpokenMask);
            if (progress.HasTiming) writer.WriteValueSafe(progress.TimingRemaining);
            if (progress.CountColors != 0) writer.WriteValueSafe(progress.CountColors);
        }
        writer.WriteValueSafe(RoundId);
        writer.WriteValueSafe((byte)GamePhase);
        writer.WriteValueSafe(MonsterGap);
        writer.WriteValueSafe(MonsterElapsed);
        writer.WriteValueSafe(MonsterSpeed);
        writer.WriteValueSafe((byte)(HasCaught ? 1 : 0));
        writer.WriteValueSafe(MonsterArrivalTime);
        writer.WriteValueSafe(StartVoiceCount);
        writer.WriteValueSafe(StartVoiceMask);
        writer.WriteValueSafe(GoalDoorState);
        writer.WriteValueSafe(GoalVoiceCount);
        writer.WriteValueSafe(GoalVoiceMask);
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
            writer.WriteValueSafe(member.RunMotion);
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
            reader.ReadValueSafe(out byte mode);
            reader.ReadValueSafe(out byte sections);
            reader.ReadValueSafe(out byte difficulty);
            reader.ReadValueSafe(out byte callMode);
            var settings = new GameRuleSettings((GameMode)mode, sections, (GameDifficulty)difficulty, (LeaderCallMode)callMode);
            if (!settings.IsValid()) return false;
            reader.ReadValueSafe(out ulong revision);
            reader.ReadValueSafe(out float distance);
            reader.ReadValueSafe(out byte stoppedValue);
            reader.ReadValueSafe(out byte startedValue);
            if (stoppedValue > 1 || startedValue > 1) return false;
            bool stopped = stoppedValue == 1;
            bool started = startedValue == 1;
            if (started && settings.Mode != GameMode.Random) return false;
            reader.ReadValueSafe(out ulong openedObstacleMask);
            if (!started && openedObstacleMask != 0) return false;
            reader.ReadValueSafe(out byte progressCount);
            if (progressCount > GimmickNodeProgress.MaxNodes || (!started && progressCount != 0)) return false;
            var progress = new List<(int, GimmickNodeProgress)>(progressCount);
            var progressIds = new HashSet<(int, int)>();
            ulong openedProgressMask = 0;
            ulong completedRootMask = 0;
            for (int i = 0; i < progressCount; i++)
            {
                reader.ReadValueSafe(out byte progressId);
                reader.ReadValueSafe(out byte nodeId);
                reader.ReadValueSafe(out ushort current);
                reader.ReadValueSafe(out byte flags);
                reader.ReadValueSafe(out float elapsed);
                reader.ReadValueSafe(out byte speakers);
                reader.ReadValueSafe(out byte spokenMask);
                bool hasTiming = (flags & 4) != 0;
                bool isAccepting = (flags & 8) != 0;
                bool isInitialWait = (flags & 16) != 0;
                float timingRemaining = 0f;
                if (hasTiming) reader.ReadValueSafe(out timingRemaining);
                uint countColors = 0;
                if ((flags & 32) != 0) reader.ReadValueSafe(out countColors);
                if (progressId > 63 || nodeId >= GimmickNodeProgress.MaxNodes || flags > 63 || (flags & 3) == 3 ||
                    (!hasTiming && (isAccepting || isInitialWait)) || (isAccepting && isInitialWait) ||
                    !IsFinite(timingRemaining) || timingRemaining < 0f ||
                    !IsFinite(elapsed) || elapsed < 0f || speakers > capacity ||
                    (spokenMask >> capacity) != 0 || BitCount(spokenMask) > speakers ||
                    !GimmickNodeProgress.ValidateCountColors(countColors, current, capacity) ||
                    !progressIds.Add((progressId, nodeId))) return false;
                var item = new GimmickNodeProgress(nodeId, current, (flags & 1) != 0, (flags & 2) != 0, elapsed, speakers, spokenMask,
                    hasTiming, isAccepting, isInitialWait, timingRemaining, countColors);
                if (!item.HasProgress) return false;
                progress.Add((progressId, item));
                // 突破済みの進捗は最終結果として受理する。ただしルート成立が必須。
                ulong bit = 1UL << progressId;
                if ((openedObstacleMask & bit) != 0)
                {
                    openedProgressMask |= bit;
                    if (nodeId == 0 && item.IsComplete) completedRootMask |= bit;
                }
            }
            if ((openedProgressMask & ~completedRootMask) != 0) return false;
            reader.ReadValueSafe(out ulong roundId);
            reader.ReadValueSafe(out byte phaseValue);
            reader.ReadValueSafe(out float monsterGap);
            reader.ReadValueSafe(out float monsterElapsed);
            reader.ReadValueSafe(out float monsterSpeed);
            reader.ReadValueSafe(out byte caughtValue);
            reader.ReadValueSafe(out float monsterArrivalTime);
            reader.ReadValueSafe(out byte startVoiceCount);
            reader.ReadValueSafe(out byte startVoiceMask);
            reader.ReadValueSafe(out byte goalDoorState);
            reader.ReadValueSafe(out byte goalVoiceCount);
            reader.ReadValueSafe(out byte goalVoiceMask);
            if ((goalVoiceMask >> capacity) != 0 || BitCount(goalVoiceMask) > goalVoiceCount || goalDoorState > (byte)ExitPoint.DoorPhase.Open ||
                (goalDoorState != (byte)ExitPoint.DoorPhase.WaitingVoice && goalVoiceCount != 0) ||
                (!started && goalDoorState != 0)) return false;

            if (phaseValue > (byte)RunnerGameSync.Phase.AwaitingVoice || caughtValue > 1 ||
                !IsFinite(monsterGap) || monsterGap < 0f ||
                !IsFinite(monsterElapsed) || monsterElapsed < 0f ||
                !IsFinite(monsterSpeed) || monsterSpeed < 0f ||
                !IsFinite(monsterArrivalTime) || monsterArrivalTime < 0f ||
                (caughtValue == 1 && monsterArrivalTime != 0f)) return false;
            var phase = (RunnerGameSync.Phase)phaseValue;
            bool finished = phase == RunnerGameSync.Phase.Cleared || phase == RunnerGameSync.Phase.Failed;
            bool awaitingVoice = phase == RunnerGameSync.Phase.AwaitingVoice;
            if (awaitingVoice && (roundId == 0 || !stopped || distance != 0f || monsterElapsed != 0f ||
                openedObstacleMask != 0 || progressCount != 0)) return false;
            if (!awaitingVoice && (startVoiceCount != 0 || startVoiceMask != 0)) return false;
            if (BitCount(startVoiceMask) != startVoiceCount) return false;
            if (started != (phase != RunnerGameSync.Phase.Waiting) ||
                (finished && !stopped) || (caughtValue == 1 && phase != RunnerGameSync.Phase.Failed) ||
                (phase == RunnerGameSync.Phase.Waiting && monsterElapsed != 0f) ||
                (roundId == 0 && (finished || monsterGap != 0f || monsterElapsed != 0f ||
                    monsterSpeed != 0f || monsterArrivalTime != 0f || caughtValue != 0))) return false;
            reader.ReadValueSafe(out int count);
            if (revision == 0 || !IsFinite(distance) || distance < 0f || count < 1 || count > capacity ||
                (started && count < 2) || (!started && (!stopped || distance != 0f)) ||
                (awaitingVoice && startVoiceCount >= count) || goalVoiceCount > count ||
                (awaitingVoice && goalDoorState != 0)) return false;

            if ((startVoiceMask >> count) != 0) return false;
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
                reader.ReadValueSafe(out byte runMotion);
                if (runMotion >= UserSettingsStore.RunMotionCount || joinNumber < 1 || !ids.Add(clientId) || !numbers.Add(joinNumber) ||
                    !IsColorChannel(r) || !IsColorChannel(g) || !IsColorChannel(b) || !IsColorChannel(a) ||
                    name.Length == 0 || word.Length == 0 || !names.Add(name.ToString()) || !words.Add(word.ToString())) return false;
                members[i] = new Member
                {
                    ClientId = clientId, JoinNumber = joinNumber,
                    Color = new Color(r, g, b, a), PlayerName = name, CallWord = word, RunMotion = runMotion
                };
            }
            if (!ids.Contains(NetworkManager.ServerClientId) || reader.Position != reader.Length) return false;
            snapshot = new RunnerSyncSnapshot(revision, distance, stopped, started, members, openedObstacleMask,
                roundId, phase, monsterGap, monsterElapsed, monsterSpeed, caughtValue == 1, progress, monsterArrivalTime, settings, startVoiceCount, startVoiceMask, goalDoorState, goalVoiceCount, goalVoiceMask);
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

    private static int BitCount(int value)
    {
        int count = 0;
        for (; value != 0; value &= value - 1) count++;
        return count;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool IsColorChannel(float value) => IsFinite(value) && value >= 0f && value <= 1f;
}
