using System;
using System.Collections.Generic;

/// <summary>
/// マイクテストの音量ブロックから、通常発声と大声を区別できる声量範囲を求める。
/// UI・マイク操作・保存は担当しない。
/// </summary>
public sealed class VoiceAutoCalibration
{
    private const float MinDbfs = -60f;
    private const float MaxDbfs = 0f;
    private const float MinVoiceDifferenceDb = 6f;
    private const float NoiseMarginDb = 6f;
    private const float NormalTarget = 0.45f;
    private const float LoudTarget = 0.95f;
    private const float NormalEffectThreshold = 40f;
    // 既存のマイク入力は約20ms単位。各測定区間の8割以上と、0.5秒以上の有効発声が必要。
    private const int MinQuietSamples = 40;
    private const int MinPhaseSamples = 120;
    private const int MinVoicedSamples = 25;

    private readonly List<float> _quiet = new List<float>();
    private readonly List<float> _normal = new List<float>();
    private readonly List<float> _loud = new List<float>();

    public void Reset()
    {
        _quiet.Clear();
        _normal.Clear();
        _loud.Clear();
    }

    public void AddQuietSample(float dbfs) => AddSample(_quiet, dbfs);
    public void AddNormalSample(float dbfs) => AddSample(_normal, dbfs);
    public void AddLoudSample(float dbfs) => AddSample(_loud, dbfs);

    public bool TryCalculate(float voiceThresholdDbfs, float loudThresholdPercent,
        out float minDbfs, out float maxDbfs, out string failureReason)
    {
        minDbfs = maxDbfs = 0f;
        failureReason = string.Empty;

        if (!IsFinite(voiceThresholdDbfs) || !IsFinite(loudThresholdPercent) ||
            loudThresholdPercent <= NormalEffectThreshold || loudThresholdPercent > 100f)
        {
            failureReason = "声量判定の設定を確認してください";
            return false;
        }
        if (_quiet.Count < MinQuietSamples || _normal.Count < MinPhaseSamples || _loud.Count < MinPhaseSamples)
        {
            failureReason = "マイク入力が不足しています";
            return false;
        }

        float quiet = Percentile65(_quiet);
        float minValidVoice = Math.Max(voiceThresholdDbfs, quiet + NoiseMarginDb);
        if (!TryGetVoiceLevel(_normal, minValidVoice, out float normal))
        {
            failureReason = "普段の声が十分に取れませんでした";
            return false;
        }
        if (!TryGetVoiceLevel(_loud, minValidVoice, out float loud))
        {
            failureReason = "大きな声が十分に取れませんでした";
            return false;
        }
        if (loud - normal < MinVoiceDifferenceDb)
        {
            failureReason = "普通の声と大声の差が不足しています";
            return false;
        }

        // 普通の声で白い波紋、大声で大声判定となるように0〜100%の範囲を逆算する。
        float span = (loud - normal) / (LoudTarget - NormalTarget);
        float min = Math.Max(MinDbfs, normal - span * NormalTarget);
        float max = Math.Min(MaxDbfs, normal + span * (1f - NormalTarget));
        if (max - min < VoiceAbilityInput.MinRangeGapDb)
        {
            failureReason = "声量の設定範囲が不足しています";
            return false;
        }

        // スライダーの範囲に収めた後も、通常発声・大声・環境音を分離できることを確認する。
        float quietPercent = ToPercent(quiet, min, max);
        float normalPercent = ToPercent(normal, min, max);
        float loudPercent = ToPercent(loud, min, max);
        if (quietPercent >= NormalEffectThreshold || normalPercent < NormalEffectThreshold ||
            normalPercent >= loudThresholdPercent || loudPercent < loudThresholdPercent)
        {
            failureReason = "声量を区別できません。マイクや環境を確認してください";
            return false;
        }

        minDbfs = min;
        maxDbfs = max;
        return true;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static void AddSample(List<float> values, float dbfs)
    {
        if (IsFinite(dbfs) && dbfs >= -80f && dbfs <= 0f) values.Add(dbfs);
    }

    private static bool TryGetVoiceLevel(List<float> values, float minimum, out float level)
    {
        var voiced = new List<float>();
        foreach (float value in values)
            if (value >= minimum) voiced.Add(value);

        if (voiced.Count < MinVoicedSamples)
        {
            level = 0f;
            return false;
        }

        level = Percentile65(voiced);
        return true;
    }

    private static float Percentile65(List<float> values)
    {
        var sorted = new List<float>(values);
        sorted.Sort();
        float index = (sorted.Count - 1) * 0.65f;
        int lower = (int)index;
        int upper = Math.Min(lower + 1, sorted.Count - 1);
        return sorted[lower] + (sorted[upper] - sorted[lower]) * (index - lower);
    }

    private static float ToPercent(float value, float min, float max)
        => Math.Max(0f, Math.Min(100f, (value - min) * 100f / (max - min)));
}
