using UnityEditor;

/// <summary>音声遅延の検証を端末ごとに切り替える。シーンやビルドには設定を保存しない。</summary>
[InitializeOnLoad]
public static class VoiceLatencyMenu
{
    private const string MenuPath = "Tools/P2HACKS/音声遅延計測";
    private const string PreferenceKey = "P2HACKS.pre-15.VoiceLatencyMeasurement";

    static VoiceLatencyMenu()
    {
        VoskKeywordRecognizer.SetLatencyMeasurementEnabled(EditorPrefs.GetBool(PreferenceKey, false));
    }

    [MenuItem(MenuPath)]
    private static void Toggle()
    {
        bool enabled = !VoskKeywordRecognizer.IsLatencyMeasurementEnabled;
        EditorPrefs.SetBool(PreferenceKey, enabled);
        VoskKeywordRecognizer.SetLatencyMeasurementEnabled(enabled);
        Menu.SetChecked(MenuPath, enabled);
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateToggle()
    {
        Menu.SetChecked(MenuPath, VoskKeywordRecognizer.IsLatencyMeasurementEnabled);
        return true;
    }
}
