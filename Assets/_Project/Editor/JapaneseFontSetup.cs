using System;
using System.IO;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;

public sealed class JapaneseFontSetup : EditorWindow
{
    private const string SettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";
    private const string FontPath = "Assets/_ThirdParty/Fonts/NotoSansJP/NotoSansJP-Regular SDF.asset";
    private const string LiberationGuid = "8f586378b4e144a9851e7b34d9b748ee";
    private const string IntegrationFolder = "Assets/_Sandbox/IntegrationPlayTest";

    private static readonly PropertyInfo PersistenceProperty =
        typeof(TMP_FontAsset).GetProperty("dynamicDataPersistence", BindingFlags.Public | BindingFlags.Instance);

    [MenuItem("Tools/Japanese Font Setup")]
    private static void ShowWindow()
    {
        GetWindow<JapaneseFontSetup>("Japanese Font Setup");
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("日本語フォントの共通設定を適用する一時ツールです。シーン・Prefabは変更しません。", MessageType.Info);
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null)
        {
            EditorGUILayout.HelpBox("既存の日本語フォントを読み込めません。", MessageType.Error);
            return;
        }

        using (new EditorGUI.DisabledScope(true))
            EditorGUILayout.ObjectField("Font Asset", font, typeof(TMP_FontAsset), false);

        EditorGUILayout.LabelField("Atlas Population Mode", font.atlasPopulationMode.ToString());
        EditorGUILayout.LabelField("文字数", font.characterTable.Count.ToString());
        EditorGUILayout.LabelField("グリフ数", font.glyphTable.Count.ToString());
        EditorGUILayout.LabelField("アトラス数", font.atlasTextureCount.ToString());
        EditorGUILayout.LabelField("Dynamic Data", PersistenceProperty?.CanRead == true
            ? Convert.ToString(PersistenceProperty.GetValue(font))
            : "Session Only API 未検出");

        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("フォント設定の一括適用"))
                ApplyFontSettings();
            if (GUILayout.Button("フォント未指定・既定フォント参照の検出"))
                ScanFontReferences();
            if (GUILayout.Button("SDFの動的データをクリア"))
                ClearDynamicFontData();
        }

        EditorGUILayout.HelpBox("検出結果はConsoleに出力します。未指定のUIは共通設定が適用される場合があります。動的データのクリアは必要時のみ実行してください。", MessageType.Info);
    }

    private static void ApplyFontSettings()
    {
        var settings = AssetDatabase.LoadAssetAtPath<TMP_Settings>(SettingsPath);
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (settings == null || font == null)
        {
            Debug.LogError("[日本語フォント] TMP Settingsまたは日本語フォントが見つかりません。");
            return;
        }

        var serialized = new SerializedObject(settings);
        var defaultFont = serialized.FindProperty("m_defaultFontAsset");
        var fallbacks = serialized.FindProperty("m_fallbackFontAssets");
        if (defaultFont == null || fallbacks == null || !fallbacks.isArray)
        {
            Debug.LogError("[日本語フォント] TMP Settingsの構造が想定と異なります。変更を中止しました。");
            return;
        }

        if (!EditorUtility.DisplayDialog("日本語フォントの設定",
                "既存のTMP Settingsを変更します。既存のフォールバックとUIの個別設定は維持します。", "適用", "キャンセル"))
            return;

        defaultFont.objectReferenceValue = font;
        bool containsFont = false;
        for (int i = 0; i < fallbacks.arraySize; i++)
        {
            if (fallbacks.GetArrayElementAtIndex(i).objectReferenceValue == font)
                containsFont = true;
        }

        if (!containsFont)
        {
            int index = fallbacks.arraySize;
            fallbacks.InsertArrayElementAtIndex(index);
            fallbacks.GetArrayElementAtIndex(index).objectReferenceValue = font;
        }

        if (serialized.ApplyModifiedProperties())
            AssetDatabase.SaveAssetIfDirty(settings);

        Debug.Log("[日本語フォント] デフォルト・グローバルフォールバックを設定しました。", settings);
        TryEnableSessionOnly(font);
    }

    private static void TryEnableSessionOnly(TMP_FontAsset font)
    {
        // TMPのバージョンによって永続化設定が存在しないため、実行環境で確認する。
        if (font.atlasPopulationMode != AtlasPopulationMode.Dynamic ||
            PersistenceProperty == null || !PersistenceProperty.CanRead ||
            !PersistenceProperty.CanWrite || !PersistenceProperty.PropertyType.IsEnum ||
            !Enum.IsDefined(PersistenceProperty.PropertyType, "SessionOnly"))
        {
            Debug.Log("[日本語フォント] Session Onlyの設定は利用できません。SDFの差分は個別に確認してください。", font);
            return;
        }

        try
        {
            object value = Enum.Parse(PersistenceProperty.PropertyType, "SessionOnly");
            if (Equals(PersistenceProperty.GetValue(font), value))
            {
                Debug.Log("[日本語フォント] Dynamic Dataは既にSession Onlyです。", font);
                return;
            }

            Undo.RecordObject(font, "日本語フォントの動的データ設定");
            PersistenceProperty.SetValue(font, value);
            EditorUtility.SetDirty(font);
            AssetDatabase.SaveAssetIfDirty(font);
            Debug.Log("[日本語フォント] Dynamic DataをSession Onlyに設定しました。", font);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[日本語フォント] Session Onlyを設定できませんでした: " + exception.Message, font);
        }
    }

    private static void ScanFontReferences()
    {
        // YAMLを読み取るだけにし、他の担当者のシーン・Prefabを開いたり保存したりしない。
        string[] folders = { "Assets/_Project", IntegrationFolder };
        int count = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Scene", folders))
            count += ScanAsset(AssetDatabase.GUIDToAssetPath(guid));
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", folders))
            count += ScanAsset(AssetDatabase.GUIDToAssetPath(guid));

        Debug.Log($"[日本語フォント] 候補 {count} 件。未指定・LiberationSans参照は必ずしも文字欠落ではありません。Playモードで確認してください。");
    }

    private static int ScanAsset(string path)
    {
        int lineNumber = 0;
        int count = 0;
        try
        {
            foreach (string line in File.ReadLines(path))
            {
                lineNumber++;
                string field = line.TrimStart();
                if (!field.StartsWith("m_fontAsset:", StringComparison.Ordinal))
                    continue;
                if (!field.Contains("{fileID: 0}") && !field.Contains(LiberationGuid))
                    continue;

                Debug.Log($"[日本語フォント] 確認候補: {path}:{lineNumber} {field}",
                    AssetDatabase.LoadMainAssetAtPath(path));
                count++;
            }
        }
        catch (IOException exception)
        {
            Debug.LogWarning($"[日本語フォント] 読み取り不可: {path} ({exception.Message})");
        }

        return count;
    }

    private static void ClearDynamicFontData()
    {
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null || font.atlasPopulationMode != AtlasPopulationMode.Dynamic ||
            font.sourceFontFile == null)
        {
            Debug.LogError("[日本語フォント] 元フォントを持つDynamicアセットのみクリアできます。");
            return;
        }

        if (!EditorUtility.DisplayDialog("動的データのクリア",
                "既存の文字・グリフ・アトラスのみクリアし、字形情報を保持してSDFを保存します。表示中の文字が再生成される場合があります。必要な変更を退避し、フォントを表示しないシーンを開いてから実行してください。", "クリア", "キャンセル"))
            return;

        if (!DynamicFontAssetAutoClear.TryClearDynamicData(font))
        {
            Debug.LogWarning("[日本語フォント] 安全にクリアできないため、保存を中止しました。", font);
            return;
        }
        AssetDatabase.SaveAssetIfDirty(font);
        Debug.Log("[日本語フォント] 動的データをクリアしました。再表示で生成される差分はGitで確認してください。", font);
    }
}
