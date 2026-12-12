using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>ギミック個体の元条件を保持し、ホスト確定の参加者一覧から同じ補正を生成する。</summary>
internal sealed class GimmickRosterAdjustment
{
    private sealed class Original
    {
        internal readonly GimmickConditionNode Node;
        internal readonly PeopleRequirement PeopleMode;
        internal readonly int People;
        internal readonly GimmickSpeechCondition Speech;
        internal readonly Color Color;
        internal readonly string Key;
        internal readonly GimmickRoleCondition Role;
        internal readonly int RoleSize;

        internal Original(GimmickConditionNode node)
        {
            Node = node;
            PeopleMode = node.PeopleMode;
            People = node.ConfiguredPeople;
            Speech = node as GimmickSpeechCondition;
            if (Speech != null)
            {
                Color = Speech.RequiredColor;
                Key = Speech.SpeakerKey;
            }
            Role = node as GimmickRoleCondition;
            RoleSize = Role != null ? Role.MaxMembers : 0;
        }

        internal bool SetPeople(PeopleRequirement mode, int people)
        {
            if (Node.PeopleMode == mode && Node.ConfiguredPeople == people) return false;
            Node.ConfigurePeople(mode, people);
            return true;
        }

        internal bool SetSpeaker(Color color, string key)
        {
            if (Speech == null || (Speech.RequiredColor == color && Speech.SpeakerKey == key)) return false;
            Speech.ConfigureSpeech(Speech.Word, Speech.Speaker, color, key, Speech.Volume, Speech.Position);
            return true;
        }
    }

    private Gimmick _gimmick;
    private Original[] _originals;
    private ColorCondition[] _legacy;
    private Color[] _legacyColors;
    private ulong[] _lastIds = Array.Empty<ulong>();

    internal bool Apply(Gimmick gimmick, IReadOnlyList<RunnerSyncSnapshot.Member> members)
    {
        if (gimmick == null || gimmick.IsResolved || members == null || members.Count < 2) return false;
        var roster = members.OrderBy(member => member.JoinNumber).ToArray();
        var ids = roster.Select(member => member.ClientId).ToArray();
        if (_lastIds.SequenceEqual(ids)) return false;
        // Applyは退出後にだけ呼ばれる。初回も以前の話者集合から減った状態として扱う。
        bool rosterReduced = _lastIds.Length == 0 || ids.Length < _lastIds.Length;
        _lastIds = ids;
        if (_originals == null)
        {
            _gimmick = gimmick;
            _originals = gimmick.GetConditionNodes().Select(node => new Original(node)).ToArray();
            _legacy = gimmick.HasConditionTree ? Array.Empty<ColorCondition>() : gimmick.GetComponents<ColorCondition>();
            _legacyColors = _legacy.Select(condition => condition.RequiredColor).ToArray();
        }

        // 現存する担当色を優先し、欠けた色にはまだ使われていない担当者を割り当てる。
        // 参加順と元のノード順で決定するため、ホスト・ゲスト・遅延生成で同じ結果になる。
        var requestedColors = _originals
            .Where(item => item.Speech != null && item.Speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color)
            .Select(item => item.Color).Concat(_legacyColors).ToArray();
        var requestedKeys = _originals
            .Where(item => item.Speech != null && item.Speech.Speaker == GimmickSpeechCondition.SpeakerMode.CallWord)
            .Select(item => item.Key).ToArray();
        var used = new HashSet<int>();
        foreach (Color color in requestedColors)
        {
            int index = Array.FindIndex(roster, member => GimmickSpeechCondition.SameColor(color, member.Color));
            if (index >= 0) used.Add(index);
        }
        foreach (string key in requestedKeys)
        {
            int index = Array.FindIndex(roster, member => MatchesKey(member, key));
            if (index >= 0) used.Add(index);
        }
        int next = 0;
        int Allocate()
        {
            for (int i = 0; i < roster.Length; i++)
                if (used.Add(i)) return i;
            return next++ % roster.Length;
        }

        var colors = new Dictionary<string, Color>();
        foreach (Color color in requestedColors)
        {
            string key = ColorUtility.ToHtmlStringRGB(color);
            if (colors.ContainsKey(key)) continue;
            int index = Array.FindIndex(roster, member => GimmickSpeechCondition.SameColor(color, member.Color));
            colors.Add(key, index >= 0 ? color : roster[Allocate()].Color);
        }
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in requestedKeys)
        {
            string normalized = GimmickText.Normalize(key);
            if (keys.ContainsKey(normalized)) continue;
            int index = Array.FindIndex(roster, member => MatchesKey(member, key));
            keys.Add(normalized, index >= 0 ? key : roster[Allocate()].CallWord.ToString());
        }

        bool changed = false;
        foreach (Original item in _originals)
        {
            if (item.Speech == null) continue;
            switch (item.Speech.Speaker)
            {
                case GimmickSpeechCondition.SpeakerMode.Color:
                    changed |= item.SetSpeaker(colors[ColorUtility.ToHtmlStringRGB(item.Color)], item.Key);
                    break;
                case GimmickSpeechCondition.SpeakerMode.CallWord:
                    changed |= item.SetSpeaker(item.Color, keys[GimmickText.Normalize(item.Key)]);
                    break;
            }
        }
        for (int i = 0; i < _legacy.Length; i++)
        {
            Color color = colors[ColorUtility.ToHtmlStringRGB(_legacyColors[i])];
            if (_legacy[i].RequiredColor == color) continue;
            _legacy[i].SetRequiredColor(color);
            changed = true;
        }

        // 「役割以外」の発話者を最低1人残す。役割の募集・発話上限も先に確定する。
        var roleSizes = new Dictionary<string, int>(StringComparer.Ordinal);
        var reserved = new HashSet<string>(_originals
            .Where(item => item.Speech != null && item.Speech.Speaker == GimmickSpeechCondition.SpeakerMode.ExceptRole)
            .Select(item => item.Key.Trim()), StringComparer.Ordinal);
        foreach (Original item in _originals)
        {
            if (item.Role == null) continue;
            int available = SpeechCapacity(item.Role, roster.Length, roleSizes);
            if (reserved.Contains(item.Role.Role)) available = Mathf.Min(available, roster.Length - 1);
            int size = Mathf.Clamp(item.RoleSize, 1, Mathf.Max(1, available));
            roleSizes[item.Role.Role] = size;
            if (item.Role.MaxMembers != size)
            {
                item.Role.ConfigureRole(item.Role.Role, size);
                changed = true;
            }
        }

        // 末端の担当者の上限、グループで受理できる担当色の上限、残り人数を考慮する。
        foreach (Original item in _originals)
        {
            int available = item.Speech != null
                ? SpeechCapacity(item.Speech, roster.Length, roleSizes)
                : GroupCapacity(item.Node, roster, roleSizes);
            available = Mathf.Clamp(available, 1, roster.Length);
            int wanted = item.PeopleMode == PeopleRequirement.All ? roster.Length : item.People;
            var mode = item.PeopleMode == PeopleRequirement.All && available == roster.Length
                ? PeopleRequirement.All : PeopleRequirement.Specified;
            int people = mode == PeopleRequirement.All ? item.People : Mathf.Min(wanted, available);
            changed |= item.SetPeople(mode, people);

            // 数値が同じでも、複数話者・役割の対象集合が変われば旧話者の進捗を残さない。
            if (rosterReduced && (item.PeopleMode == PeopleRequirement.All || item.People > 1 ||
                item.Role != null || (item.Speech != null &&
                    (item.Speech.Speaker == GimmickSpeechCondition.SpeakerMode.Role ||
                     item.Speech.Speaker == GimmickSpeechCondition.SpeakerMode.ExceptRole))))
                changed = true;
        }
        if (gimmick.HasConditionTree && !GimmickRoleCondition.ValidateRoles(gimmick.ConditionRoot, roster.Length, out string error))
            Debug.LogWarning("[退出補正] ギミック " + gimmick.GimmickId + ": " + error, gimmick);
        return changed;
    }

    private static bool MatchesKey(RunnerSyncSnapshot.Member member, string key) =>
        GimmickText.Normalize(member.CallWord.ToString()) == GimmickText.Normalize(key) ||
        GimmickText.Normalize(member.PlayerName.ToString()) == GimmickText.Normalize(key);

    private static int SpeechCapacity(GimmickSpeechCondition speech, int count, Dictionary<string, int> roles)
    {
        int available = count;
        switch (speech.Speaker)
        {
            case GimmickSpeechCondition.SpeakerMode.Color:
            case GimmickSpeechCondition.SpeakerMode.CallWord:
                available = 1;
                break;
            case GimmickSpeechCondition.SpeakerMode.Role:
            case GimmickSpeechCondition.SpeakerMode.ExceptRole:
                if (roles.TryGetValue(speech.SpeakerKey.Trim(), out int assigned))
                    available = speech.Speaker == GimmickSpeechCondition.SpeakerMode.Role ? assigned : count - assigned;
                break;
        }
        if (speech.Position == GimmickSpeechCondition.PositionMode.Leader)
            available = Mathf.Min(available, 1);
        else if (speech.Position == GimmickSpeechCondition.PositionMode.NonLeader)
            available = Mathf.Min(available, count - 1);
        return available;
    }

    private static int GroupCapacity(GimmickConditionNode node, RunnerSyncSnapshot.Member[] roster,
        Dictionary<string, int> roles)
    {
        var fixedIds = new HashSet<ulong>();
        var dynamicGroups = new Dictionary<string, int>(StringComparer.Ordinal);
        bool unrestricted = false;
        void Collect(GimmickConditionNode current)
        {
            if (current is GimmickSpeechCondition speech)
            {
                switch (speech.Speaker)
                {
                    case GimmickSpeechCondition.SpeakerMode.Color:
                        foreach (var member in roster)
                            if (GimmickSpeechCondition.SameColor(member.Color, speech.RequiredColor))
                                fixedIds.Add(member.ClientId);
                        break;
                    case GimmickSpeechCondition.SpeakerMode.CallWord:
                        foreach (var member in roster)
                            if (MatchesKey(member, speech.SpeakerKey)) fixedIds.Add(member.ClientId);
                        break;
                    case GimmickSpeechCondition.SpeakerMode.Role:
                    case GimmickSpeechCondition.SpeakerMode.ExceptRole:
                        string key = speech.Speaker.ToString() + ":" + speech.SpeakerKey.Trim();
                        int capacity = SpeechCapacity(speech, roster.Length, roles);
                        if (!dynamicGroups.TryGetValue(key, out int old) || old < capacity)
                            dynamicGroups[key] = capacity;
                        break;
                    default:
                        unrestricted = true;
                        break;
                }
            }
            foreach (var child in current.Children) Collect(child);
        }
        Collect(node);
        return unrestricted ? roster.Length : Mathf.Min(roster.Length, fixedIds.Count + dynamicGroups.Values.Sum());
    }

    internal void Restore()
    {
        if (_gimmick == null || _originals == null) return;
        foreach (Original item in _originals)
        {
            item.SetPeople(item.PeopleMode, item.People);
            if (item.Speech != null) item.SetSpeaker(item.Color, item.Key);
            if (item.Role != null) item.Role.ConfigureRole(item.Role.Role, item.RoleSize);
        }
        for (int i = 0; i < _legacy.Length; i++)
            if (_legacy[i] != null) _legacy[i].SetRequiredColor(_legacyColors[i]);
        _lastIds = Array.Empty<ulong>();
    }
}
