using UnityEngine;

/// <summary>
/// 設定画面で変えた値の保存（データ）。端末ごとに PlayerPrefs へ残す。通信では共有しない。
/// </summary>
public static class UserSettingsStore
{
    private const string VoiceThresholdKey = "settings.voiceThresholdDbfs";
    private const string MasterVolumeKey = "settings.masterVolume";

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
