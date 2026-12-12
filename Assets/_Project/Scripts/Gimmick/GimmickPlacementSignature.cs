using System;
using System.Globalization;

/// <summary>端末間のギミック設定を照合する。既存の計算順序とハッシュ形式を維持する。</summary>
internal static class GimmickPlacementSignature
{
    internal static int Compute(GimmickPlacementSettings settings)
    {
        unchecked
        {
            int hash = 17;
            foreach (GameDifficulty difficulty in Enum.GetValues(typeof(GameDifficulty)))
            {
                var profile = settings.GetDifficultyProfile(difficulty);
                if (profile == null) { hash = hash * 31; continue; }
                hash = hash * 31 + HashFloat(profile.Initial);
                hash = hash * 31 + HashFloat(profile.Rise);
                hash = hash * 31 + HashFloat(profile.Limit);
            }
            hash = hash * 31 + settings.Entries.Count;
            foreach (GimmickSpawnEntry entry in settings.Entries)
            {
                hash = hash * 31 + entry.Difficulty;
                hash = hash * 31 + HashFloat(entry.Weight);
                hash = hash * 31 + entry.MaxCount;
                hash = hash * 31 + entry.Words.Count;
                hash = hash * 31 + (entry.UsePlayerColor ? 1 : 0);
                foreach (string word in entry.Words) hash = hash * 31 + StableHash(GimmickText.Normalize(word));
                hash = hash * 31 + (entry.PrefabWord != null ? StableHash(GimmickText.Normalize(entry.PrefabWord)) : 0);
                hash = hash * 31 + entry.WordNodeId;
                hash = hash * 31 + entry.ColorNodeId;
                if (entry.Prefab != null && entry.Prefab.HasConditionTree)
                {
                    var nodes = entry.Prefab.GetConditionNodes();
                    hash = hash * 31 + nodes.Count;
                    foreach (var node in nodes)
                    {
                        hash = hash * 31 + StableHash(node.GetType().FullName);
                        hash = hash * 31 + node.Children.Count;
                        hash = hash * 31 + node.RequiredCount;
                        hash = hash * 31 + (node.RequiresContinuousInput ? 1 : 0);
                        hash = hash * 31 + HashFloat(node.TimeLimitSeconds);
                        if (node is GimmickRoleCondition role)
                        {
                            hash = hash * 31 + StableHash(role.Role);
                            hash = hash * 31 + role.MaxMembers;
                        }
                        if (node is GimmickDecayCondition decay)
                        {
                            hash = hash * 31 + decay.IncreaseAmount;
                            hash = hash * 31 + HashFloat(decay.DecayPerSecond);
                            hash = hash * 31 + HashFloat(decay.DelaySeconds);
                            hash = hash * 31 + (decay.RequiresMaintenance ? 1 : 0);
                        }
                        if (node is GimmickParallelCondition parallel)
                            hash = hash * 31 + HashFloat(parallel.HoldSeconds);
                        if (node is GimmickSimultaneousCondition simultaneous)
                            hash = hash * 31 + HashFloat(simultaneous.WindowSeconds);
                        if (node is GimmickTimingCondition timing)
                        {
                            hash = hash * 31 + HashFloat(timing.PeriodSeconds);
                            hash = hash * 31 + HashFloat(timing.WindowSeconds);
                            hash = hash * 31 + HashFloat(timing.InitialDelaySeconds);
                        }
                        if (node is GimmickSpeechCondition speech)
                        {
                            hash = hash * 31 + StableHash(GimmickText.Normalize(speech.Word));
                            hash = hash * 31 + (int)speech.Speaker;
                            hash = hash * 31 + (int)speech.Volume;
                            hash = hash * 31 + (int)speech.Position;
                            hash = hash * 31 + StableHash(speech.SpeakerKey);
                            hash = hash * 31 + HashFloat(speech.RequiredColor.r);
                            hash = hash * 31 + HashFloat(speech.RequiredColor.g);
                            hash = hash * 31 + HashFloat(speech.RequiredColor.b);
                        }
                    }
                }
            }

            return hash;
        }
    }

    private static int HashFloat(float value) => StableHash(value.ToString("R", CultureInfo.InvariantCulture));

    // 端末・実行ごとに変わらないハッシュ（FNV-1a）。string.GetHashCode は使わない。
    private static int StableHash(string text)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in text)
            {
                hash = (hash ^ c) * 16777619;
            }

            return (int)hash;
        }
    }
}
