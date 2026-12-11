using System;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;

// 共有日本語フォントの生成データだけを通常のアセット保存前にクリアする。
internal sealed class DynamicFontAssetAutoClear : AssetModificationProcessor
{
    private const string FontPath = "Assets/_ThirdParty/Fonts/NotoSansJP/NotoSansJP-Regular SDF.asset";

    // TMPの「Clear Dynamic Data」に対応する内部処理。字形調整テーブルを消す
    // ClearFontAssetDataにはフォールバックしない。
    private static readonly MethodInfo ClearDynamicDataMethod = typeof(TMP_FontAsset).GetMethod(
        "ClearCharacterAndGlyphTablesInternal",
        BindingFlags.Instance | BindingFlags.NonPublic,
        null, Type.EmptyTypes, null);

    private static bool _isClearing;
    private static bool _hasWarned;

    private static string[] OnWillSaveAssets(string[] paths)
    {
        if (_isClearing || EditorApplication.isPlayingOrWillChangePlaymode)
            return paths;

        foreach (string path in paths)
        {
            if (!string.Equals(path, FontPath, StringComparison.Ordinal))
                continue;

            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            TryClearDynamicData(font);
            break;
        }

        return paths;
    }

    internal static bool TryClearDynamicData(TMP_FontAsset font)
    {
        if (_isClearing || EditorApplication.isPlayingOrWillChangePlaymode ||
            font == null || AssetDatabase.GetAssetPath(font) != FontPath ||
            font.atlasPopulationMode != AtlasPopulationMode.Dynamic || font.sourceFontFile == null)
            return false;

        if (ClearDynamicDataMethod == null || ClearDynamicDataMethod.ReturnType != typeof(void))
        {
            if (!_hasWarned)
            {
                _hasWarned = true;
                Debug.LogWarning("[日本語フォント] 字形情報を保持するクリアAPIが見つからないため、SDFを変更しません。", font);
            }
            return false;
        }

        // 空のアトラスを繰り返し変更しない。
        var atlas = font.atlasTexture;
        if (font.characterTable.Count == 0 && font.glyphTable.Count == 0 &&
            font.atlasTextureCount == 1 && atlas != null && atlas.width <= 1 && atlas.height <= 1)
            return true;

        _isClearing = true;
        try
        {
            ClearDynamicDataMethod.Invoke(font, null);
            EditorUtility.SetDirty(font);
            // 再帰的な保存は行わず、呼び出し元の保存処理に任せる。
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[日本語フォント] 動的データのクリアに失敗しました: " +
                (exception.InnerException ?? exception).Message, font);
            return false;
        }
        finally
        {
            _isClearing = false;
        }
    }
}
