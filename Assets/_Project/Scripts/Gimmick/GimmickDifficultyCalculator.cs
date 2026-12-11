using System;

/// <summary>進行量から難易度と抽選重みを計算する。</summary>
public static class GimmickDifficultyCalculator
{
    // ランダムは0〜1の進行率、エンドレスは距離などの進行量を渡せる。
    public static float CalculateDifficulty(GimmickDifficultyProfile profile, float progression) =>
        Math.Min(profile.Limit, profile.Initial + profile.Rise * Math.Max(0f, progression));

    public static float CalculateProgress(float position, float start, float goal) =>
        Math.Max(0f, Math.Min(1f, (position - start) / (goal - start)));

    public static double CalculateWeight(float baseWeight, int gimmickDifficulty, float currentDifficulty)
    {
        if (baseWeight <= 0f || gimmickDifficulty > currentDifficulty) return 0d;
        double difference = (double)currentDifficulty - gimmickDifficulty;
        return baseWeight / (1d + difference * difference);
    }
}
