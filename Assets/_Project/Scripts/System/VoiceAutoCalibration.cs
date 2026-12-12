using System;
using System.Collections.Generic;

/// <summary>
/// マイクテストの音量ブロックから、通常発声と大声を区別できる声量範囲と発話検出しきい値を求める。
/// UI・マイク操作・保存は担当しない。
/// </summary>
public sealed class VoiceAutoCalibration
{
    private const float MinDbfs = -60f;
    private const float MaxDbfs = 0f;
    private const float MinVoiceDifferenceDb = 6f;
    private const float NoiseMarginDb = 3f;
    // 既存の設定画面で調整可能な発話検出しきい値の範囲。
    private const float ThresholdMinDbfs = -60f;
    private const float ThresholdMaxDbfs = -10f;
    private const float NormalTarget = 0.45f;
    private const float LoudTarget = 0.95f;
    private const float NormalEffectThreshold = 40f;
    // 既存のマイク入力は約20ms単位。4秒の各区間の8割以上と、0.3秒以上の有効発声が必要。
    private const int MinPhaseSamples = 160;
    private const int MinVoicedSamples = 15;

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
        out float minDbfs, out float maxDbfs, out float thresholdDbfs,
        out string failureReason, out string diagnostics)
    {
        minDbfs = maxDbfs = thresholdDbfs = 0f;
        failureReason = string.Empty;
        diagnostics = GetDiagnostics() + $" / 変更前の発話検出しきい値={voiceThresholdDbfs:0.0} dBFS";

        if (!IsFinite(loudThresholdPercent) ||
            loudThresholdPercent <= NormalEffectThreshold || loudThresholdPercent > 100f)
        {
            failureReason = "声量判定の設定を確認してください";
            return false;
        }
        if (_quiet.Count < MinPhaseSamples || _normal.Count < MinPhaseSamples || _loud.Count < MinPhaseSamples)
        {
            failureReason = "マイク入力が不足しています";
            return false;
        }

        float quiet = Percentile65(_quiet);
        // 調整前の発話検出しきい値には依存せず、環境音との差で発声候補を選ぶ。
        float minValidVoice = quiet + NoiseMarginDb;
        bool normalOk = TryGetVoiceLevel(_normal, minValidVoice, out float normal, out int normalCount);
        bool loudOk = TryGetVoiceLevel(_loud, minValidVoice, out float loud, out int loudCount);
        diagnostics += $" / 環境音={quiet:0.0} dBFS / 発声候補下限={minValidVoice:0.0} dBFS"
            + $" / 普通の声の有効ブロック={normalCount}/{_normal.Count}（必要{MinVoicedSamples}）"
            + $" / 大声の有効ブロック={loudCount}/{_loud.Count}"
            + (normalOk ? $" / 普通の声={normal:0.0} dBFS" : " / 普通の声=測定不足")
            + (loudOk ? $" / 大声={loud:0.0} dBFS" : " / 大声=測定不足");
        if (!normalOk)
        {
            failureReason = "普段の声が十分に取れませんでした";
            return false;
        }
        if (!loudOk)
        {
            failureReason = "大きな声が十分に取れませんでした";
            return false;
        }
        if (loud - normal < MinVoiceDifferenceDb)
        {
            failureReason = "普通の声と大声の差が不足しています";
            return false;
        }

        // 発話検出しきい値は環境音と通常発声の中間を基準とする。
        // 設定画面の許容範囲に収めた後も、環境音より高く普通の声より低いことが必要。
        float threshold = Math.Max(ThresholdMinDbfs, Math.Min(ThresholdMaxDbfs, (quiet + normal) * 0.5f));
        diagnostics += $" / 新しい発話検出しきい値候補={threshold:0.0} dBFS";
        if (threshold <= quiet || threshold >= normal)
        {
            failureReason = "環境音と普通の声を区別できません";
            return false;
        }

        // 普通の声で白い波紋、大声で大声判定となるように0〜100%の範囲を逆算する。
        float span = (loud - normal) / (LoudTarget - NormalTarget);
        float targetMin = normal - span * NormalTarget;
        float min = Math.Max(MinDbfs, targetMin);
        float max = Math.Min(MaxDbfs, normal + span * (1f - NormalTarget));
        if (min > targetMin && normal > min)
        {
            // 最小値を下限で丸めた場合は、通常発声が低すぎる判定にならないよう最大値を補正する。
            // 大声は必要に応じて100%で飽和させる。
            max = Math.Min(max, Math.Max(min + VoiceAbilityInput.MinRangeGapDb, min + (normal - min) / NormalTarget));
        }
        if (max - min < VoiceAbilityInput.MinRangeGapDb - 0.001f)
        {
            failureReason = "声量の設定範囲が不足しています";
            return false;
        }

        // スライダーの範囲に収めた後も、通常発声・大声・環境音を分離できることを確認する。
        float quietPercent = ToPercent(quiet, min, max);
        float normalPercent = ToPercent(normal, min, max);
        float loudPercent = ToPercent(loud, min, max);
        diagnostics += $" / 設定範囲候補={min:0.0}〜{max:0.0} dBFS"
            + $" / パッション 環境音={quietPercent:0}% 普通={normalPercent:0}% 大声={loudPercent:0}%";
        if (quietPercent >= NormalEffectThreshold || normalPercent < NormalEffectThreshold ||
            normalPercent >= loudThresholdPercent || loudPercent < loudThresholdPercent)
        {
            failureReason = "声量を区別できません。マイクや環境を確認してください";
            return false;
        }

        minDbfs = min;
        maxDbfs = max;
        thresholdDbfs = threshold;
        return true;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static void AddSample(List<float> values, float dbfs)
    {
        if (IsFinite(dbfs) && dbfs >= -80f && dbfs <= 0f) values.Add(dbfs);
    }

    /// <summary>測定途中を含む入力の概要。失敗原因の切り分けに使う。</summary>
    public string GetDiagnostics()
        => $"環境音[{Describe(_quiet)}] / 普通の声[{Describe(_normal)}] / 大声[{Describe(_loud)}]";

    private static string Describe(List<float> values)
    {
        if (values.Count == 0) return "0ブロック";
        float peak = -80f;
        foreach (float value in values) peak = Math.Max(peak, value);
        return $"{values.Count}ブロック, P65={Percentile65(values):0.0} dBFS, 最大={peak:0.0} dBFS";
    }

    private static bool TryGetVoiceLevel(List<float> values, float minimum, out float level, out int voicedCount)
    {
        var voiced = new List<float>();
        foreach (float value in values)
            if (value >= minimum) voiced.Add(value);

        voicedCount = voiced.Count;
        if (voicedCount < MinVoicedSamples)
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
