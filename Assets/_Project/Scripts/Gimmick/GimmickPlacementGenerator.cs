using System;
using System.Collections.Generic;

/// <summary>
/// ギミックの配置を抽選する（Unityに依存しない）。同じ設定・人数・固定配置・シードなら同じ計画になる。
/// 突破できない配置を作らないよう、担当色は参加者がいる色(colorSlots)だけから選び、位置は区間・最低間隔・固定配置を守る。
/// </summary>
public static class GimmickPlacementGenerator
{
    private const int MaxGimmicks = 64;
    private const int PositionTries = 200;

    /// <summary>抽選する。失敗したら理由を error に入れる。</summary>
    public static bool TryGenerate(GimmickPlacementRules rules, IReadOnlyList<int> colorSlots,
        IReadOnlyList<(int id, float position)> fixedGimmicks, int seed, ulong roundId, int signature,
        out GimmickPlacementPlan plan, out string error)
    {
        plan = null;
        if (!TryValidate(rules, colorSlots, fixedGimmicks, out float start, out int capacity, out int maxByEntries,
                out List<float> grid, out error))
        {
            return false;
        }

        int upper = Math.Min(Math.Min(rules.MaxCount, capacity), maxByEntries);
        if (upper < rules.MinCount)
        {
            error = "最低 " + rules.MinCount + " 個を置けません(置ける最大 " + upper + " 個。区間・最低間隔・候補の最大数・固定配置を確認してください)";
            return false;
        }

        var random = new GimmickRandom(seed);
        int count = random.Range(rules.MinCount, upper + 1);
        List<float> positions = ChoosePositions(rules, fixedGimmicks, count, start, grid, random);
        if (positions == null)
        {
            error = "位置を決められません(区間 " + rules.SectionStart + "〜" + rules.SectionEnd + "m)";
            return false;
        }

        positions.Sort();
        var usedIds = new HashSet<int>();
        foreach (var fixedGimmick in fixedGimmicks) usedIds.Add(fixedGimmick.id);
        var entryCounts = new int[rules.Entries.Count];
        var items = new GimmickPlacement[count];
        int nextId = 0;
        for (int i = 0; i < count; i++)
        {
            int entryIndex = ChooseEntry(rules, entryCounts, random);
            if (entryIndex < 0)
            {
                error = "候補の最大数が足りず、" + (i + 1) + " 個目を決められません";
                return false;
            }

            entryCounts[entryIndex]++;
            GimmickEntryRule entry = rules.Entries[entryIndex];
            int wordIndex = entry.WordCount > 0 ? random.Range(0, entry.WordCount) : -1;
            int colorSlot = entry.UsePlayerColor ? colorSlots[random.Range(0, colorSlots.Count)] : -1;
            while (usedIds.Contains(nextId)) nextId++;
            usedIds.Add(nextId);
            items[i] = new GimmickPlacement(nextId, entryIndex, wordIndex, colorSlot, positions[i]);
        }

        plan = new GimmickPlacementPlan(roundId, seed, signature, items);
        error = null;
        return true;
    }

    /// <summary>区間の中央に1個ずつ置き、種類・言葉・色は既存の重み付き抽選で決める。</summary>
    public static bool TryGenerateAtPositions(GimmickPlacementRules rules, IReadOnlyList<int> colorSlots,
        StageLayout layout, int seed, ulong roundId, int signature,
        out GimmickPlacementPlan plan, out string error)
    {
        plan = null;
        error = "区間配置の設定が不正です";
        if (layout == null || rules == null || rules.Entries == null ||
            colorSlots == null || colorSlots.Count < 2 || colorSlots.Count > 4 ||
            layout.SectionCount > MaxGimmicks || rules.Entries.Count == 0 || rules.Entries.Count > 256 ||
            !(rules.MinSpacing > 0f) || float.IsInfinity(rules.MinSpacing)) return false;
        if (rules.DifficultyProfile != null &&
            (!rules.DifficultyProfile.Validate(out error) || float.IsNaN(rules.ProgressStart) ||
             float.IsInfinity(rules.ProgressStart) || rules.ProgressStart >= layout.ExitTrackPosition))
        {
            error = error ?? "難易度計算の開始位置が不正です";
            return false;
        }
        if (layout.SectionLength < rules.MinSpacing ||
            layout.Positions[0] < rules.SectionStart || layout.Positions[layout.SectionCount - 1] > rules.SectionEnd)
        {
            error = "区間長・開始位置・終了位置が必要な配置間隔を満たしません";
            return false;
        }
        foreach (GimmickEntryRule entry in rules.Entries)
        {
            if (float.IsNaN(entry.Weight) || float.IsInfinity(entry.Weight) || entry.Weight < 0f ||
                entry.MaxCount < 0 || entry.WordCount < 0 || entry.WordCount > 128 || entry.Difficulty < 1 || entry.Difficulty > 10 ||
                float.IsNaN(entry.StopDistance) || float.IsInfinity(entry.StopDistance) || entry.StopDistance < 0f)
                return false;
            if (entry.Weight <= 0f) continue;
            if (entry.StopDistance >= layout.SectionLength || entry.StopDistance >= layout.Positions[0])
            {
                error = "停止距離に対してギミックの配置間隔が不足しています";
                return false;
            }
        }
        var random = new GimmickRandom(seed);
        var entryCounts = new int[rules.Entries.Count];
        var items = new GimmickPlacement[layout.SectionCount];
        for (int i = 0; i < items.Length; i++)
        {
            float currentDifficulty = rules.DifficultyProfile == null ? 0f :
                GimmickDifficultyCalculator.CalculateDifficulty(rules.DifficultyProfile,
                    GimmickDifficultyCalculator.CalculateProgress(layout.Positions[i], rules.ProgressStart, layout.ExitTrackPosition));
            int entryIndex = rules.DifficultyProfile == null ? ChooseEntry(rules, entryCounts, random) :
                ChooseDifficultyEntry(rules, entryCounts, random, currentDifficulty);
            if (entryIndex < 0)
            {
                error = "区間 " + (i + 1) + " の出現可能なギミックが不足しています" +
                    (rules.DifficultyProfile == null ? "" : "（難易度 " + currentDifficulty.ToString("F2") + "）");
                return false;
            }
            entryCounts[entryIndex]++;
            GimmickEntryRule entry = rules.Entries[entryIndex];
            int wordIndex = entry.WordCount > 0 ? random.Range(0, entry.WordCount) : -1;
            int colorSlot = entry.UsePlayerColor ? colorSlots[random.Range(0, colorSlots.Count)] : -1;
            items[i] = new GimmickPlacement(i, entryIndex, wordIndex, colorSlot, layout.Positions[i]);
        }
        plan = new GimmickPlacementPlan(roundId, seed, signature, items, layout);
        error = null;
        return true;
    }

    private static bool TryValidate(GimmickPlacementRules rules, IReadOnlyList<int> colorSlots,
        IReadOnlyList<(int id, float position)> fixedGimmicks, out float start, out int capacity,
        out int maxByEntries, out List<float> grid, out string error)
    {
        start = 0f;
        capacity = 0;
        maxByEntries = 0;
        grid = null;
        if (rules == null || rules.Entries == null || rules.Entries.Count == 0)
        {
            error = "出現候補が登録されていません";
            return false;
        }

        if (colorSlots == null || colorSlots.Count < 2 || colorSlots.Count > 4)
        {
            error = "参加人数が不正です(" + (colorSlots != null ? colorSlots.Count : 0) + ")";
            return false;
        }

        float totalWeight = 0f;
        float maxStop = 0f;
        bool isUnlimited = false;
        foreach (GimmickEntryRule entry in rules.Entries)
        {
            if (float.IsNaN(entry.Weight) || float.IsInfinity(entry.Weight) || entry.Weight < 0f ||
                entry.MaxCount < 0 || entry.WordCount < 0 || entry.StopDistance < 0f)
            {
                error = "候補の設定(重み・最大数)が不正です";
                return false;
            }

            if (entry.Weight <= 0f) continue;
            totalWeight += entry.Weight;
            maxStop = Math.Max(maxStop, entry.StopDistance);
            if (entry.MaxCount == 0) isUnlimited = true;
            else maxByEntries += entry.MaxCount;
        }

        if (totalWeight <= 0f)
        {
            error = "出現の重みの合計が0です";
            return false;
        }

        if (isUnlimited) maxByEntries = MaxGimmicks;

        if (rules.MinCount < 0 || rules.MaxCount < rules.MinCount)
        {
            error = "配置数の範囲が不正です(" + rules.MinCount + "〜" + rules.MaxCount + ")";
            return false;
        }

        if (float.IsNaN(rules.MinSpacing) || rules.MinSpacing <= maxStop)
        {
            error = "最低間隔(" + rules.MinSpacing + "m)は、停止距離(" + maxStop + "m)より大きくしてください";
            return false;
        }

        // 位置は停止距離より手前には置けない(列の先頭が出発地点より後ろになるため)。
        start = Math.Max(rules.SectionStart, maxStop);
        if (float.IsNaN(rules.SectionEnd) || rules.SectionEnd < start)
        {
            error = "配置できる区間がありません(" + rules.SectionStart + "〜" + rules.SectionEnd + "m)";
            return false;
        }

        grid = BuildGrid(rules, fixedGimmicks, start);
        capacity = Math.Min(grid.Count, MaxGimmicks - fixedGimmicks.Count);
        if (capacity < rules.MinCount)
        {
            error = "区間 " + start + "〜" + rules.SectionEnd + "m に最低間隔 " + rules.MinSpacing + "m で " +
                rules.MinCount + " 個は置けません(最大 " + capacity + " 個)";
            return false;
        }

        error = null;
        return true;
    }

    // 区間の先頭から最低間隔で詰めた置き場所。固定配置に近い場所は飛ばす。
    private static List<float> BuildGrid(GimmickPlacementRules rules, IReadOnlyList<(int id, float position)> fixedGimmicks, float start)
    {
        var grid = new List<float>();
        float x = start;
        while (x <= rules.SectionEnd + 0.0001f)
        {
            float blockedUntil = x;
            foreach (var fixedGimmick in fixedGimmicks)
            {
                if (Math.Abs(fixedGimmick.position - x) < rules.MinSpacing)
                    blockedUntil = Math.Max(blockedUntil, fixedGimmick.position + rules.MinSpacing);
            }

            if (blockedUntil > x)
            {
                x = blockedUntil;
                continue;
            }

            grid.Add(x);
            x += rules.MinSpacing;
        }

        return grid;
    }

    private static List<float> ChoosePositions(GimmickPlacementRules rules, IReadOnlyList<(int id, float position)> fixedGimmicks,
        int count, float start, List<float> grid, GimmickRandom random)
    {
        var positions = new List<float>(count);
        for (int i = 0; i < count; i++)
        {
            bool isPlaced = false;
            for (int t = 0; t < PositionTries && !isPlaced; t++)
            {
                float x = (float)Math.Round(start + random.Value() * (rules.SectionEnd - start), 2);
                if (!IsFarEnough(x, positions, fixedGimmicks, rules.MinSpacing)) continue;
                positions.Add(x);
                isPlaced = true;
            }

            if (!isPlaced)
            {
                // ランダムで詰まったら、詰めた置き場所から重ならないよう選び直す。
                return ChooseFromGrid(grid, count, random);
            }
        }

        return positions;
    }

    private static List<float> ChooseFromGrid(List<float> grid, int count, GimmickRandom random)
    {
        if (count > grid.Count) return null;
        var pool = new List<float>(grid);
        var chosen = new List<float>(count);
        for (int i = 0; i < count; i++)
        {
            int index = random.Range(0, pool.Count);
            chosen.Add(pool[index]);
            pool.RemoveAt(index);
        }

        return chosen;
    }

    private static bool IsFarEnough(float x, List<float> positions, IReadOnlyList<(int id, float position)> fixedGimmicks, float spacing)
    {
        foreach (float other in positions)
        {
            if (Math.Abs(other - x) < spacing) return false;
        }

        foreach (var fixedGimmick in fixedGimmicks)
        {
            if (Math.Abs(fixedGimmick.position - x) < spacing) return false;
        }

        return true;
    }

    private static int ChooseEntry(GimmickPlacementRules rules, int[] counts, GimmickRandom random)
    {
        float total = 0f;
        for (int i = 0; i < rules.Entries.Count; i++)
        {
            if (IsAvailable(rules.Entries[i], counts[i])) total += rules.Entries[i].Weight;
        }

        if (total <= 0f) return -1;
        float pick = random.Value() * total;
        int last = -1;
        for (int i = 0; i < rules.Entries.Count; i++)
        {
            if (!IsAvailable(rules.Entries[i], counts[i])) continue;
            last = i;
            pick -= rules.Entries[i].Weight;
            if (pick < 0f) return i;
        }

        return last;
    }

    private static int ChooseDifficultyEntry(GimmickPlacementRules rules, int[] counts, GimmickRandom random, float difficulty)
    {
        double total = 0d;
        var weights = new double[rules.Entries.Count];
        for (int i = 0; i < weights.Length; i++)
        {
            GimmickEntryRule entry = rules.Entries[i];
            if (!IsAvailable(entry, counts[i])) continue;
            weights[i] = GimmickDifficultyCalculator.CalculateWeight(entry.Weight, entry.Difficulty, difficulty);
            total += weights[i];
        }
        if (total <= 0d) return -1;
        double pick = random.Value() * total;
        int last = -1;
        for (int i = 0; i < weights.Length; i++)
        {
            if (weights[i] <= 0d) continue;
            last = i;
            pick -= weights[i];
            if (pick < 0d) return i;
        }
        return last;
    }

    private static bool IsAvailable(GimmickEntryRule entry, int used) =>
        entry.Weight > 0f && (entry.MaxCount == 0 || used < entry.MaxCount);
}
