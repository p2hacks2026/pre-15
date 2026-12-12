using UnityEngine;

/// <summary>
/// 設定画面で変えた値の保存（データ）。端末ごとに PlayerPrefs へ残す。通信では共有しない。
/// </summary>
public static class UserSettingsStore
{
    private const string VoiceThresholdKey = "settings.voiceThresholdDbfs";
    private const string VoiceRangeMinKey = "settings.voiceRangeMinDbfs";
    private const string VoiceRangeMaxKey = "settings.voiceRangeMaxDbfs";
    private const string MasterVolumeKey = "settings.masterVolume";
    private const string RunMotionKey = "settings.runMotion";
    public const int RunMotionCount = 4;

    /// <summary>保存した「声として拾い始める音量（dBFS）」。なければ defaultValue。</summary>
    public static float LoadVoiceThresholdDbfs(float defaultValue)
    {
        return PlayerPrefs.GetFloat(VoiceThresholdKey, defaultValue);
    }

    /// <summary>「声として拾い始める音量（dBFS）」を保存する。</summary>
    public static void SaveVoiceThresholdDbfs(float value)
    {
        PlayerPrefs.SetFloat(VoiceThresholdKey, value);
        PlayerPrefs.Save();
    }

    /// <summary>保存した声量の範囲（最小=0%、最大=100%、dBFS）。なければ既定値。</summary>
    public static void LoadVoiceRangeDbfs(float defaultMin, float defaultMax, out float min, out float max)
    {
        min = PlayerPrefs.GetFloat(VoiceRangeMinKey, defaultMin);
        max = PlayerPrefs.GetFloat(VoiceRangeMaxKey, defaultMax);
    }

    /// <summary>声量の範囲（最小=0%、最大=100%、dBFS）を保存する。</summary>
    public static void SaveVoiceRangeDbfs(float min, float max)
    {
        PlayerPrefs.SetFloat(VoiceRangeMinKey, min);
        PlayerPrefs.SetFloat(VoiceRangeMaxKey, max);
        PlayerPrefs.Save();
    }

    /// <summary>走行モーションの選択番号（0〜3）。未設定・不正値は0。</summary>
    public static int LoadRunMotion()
    {
        int index = PlayerPrefs.GetInt(RunMotionKey, 0);
        return index >= 0 && index < RunMotionCount ? index : 0;
    }

    /// <summary>本人の走行モーションを端末に保存する。</summary>
    public static void SaveRunMotion(int index)
    {
        if (index < 0 || index >= RunMotionCount) return;
        PlayerPrefs.SetInt(RunMotionKey, index);
        PlayerPrefs.Save();
    }

    /// <summary>保存した全体の音量（0〜1）。なければ defaultValue。</summary>
    public static float LoadMasterVolume(float defaultValue)
    {
        return Mathf.Clamp01(PlayerPrefs.GetFloat(MasterVolumeKey, defaultValue));
    }

    /// <summary>全体の音量（0〜1）を保存する。</summary>
    public static void SaveMasterVolume(float value)
    {
        PlayerPrefs.SetFloat(MasterVolumeKey, Mathf.Clamp01(value));
        PlayerPrefs.Save();
    }
}
