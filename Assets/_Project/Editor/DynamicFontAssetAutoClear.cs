using System;
using TMPro;
using UnityEditor;
using UnityEngine;

// 共有日本語フォントの生成データを通常のアセット保存前にクリアする。
internal sealed class DynamicFontAssetAutoClear : AssetModificationProcessor
{
    private const string FontPath = "Assets/_ThirdParty/Fonts/NotoSansJP/NotoSansJP-Regular SDF.asset";
    private static bool _isClearing;

    private static string[] OnWillSaveAssets(string[] paths)
    {
        // プレイ中の表示に影響を与えず、再帰的な保存処理を防ぐ。
        if (_isClearing || EditorApplication.isPlayingOrWillChangePlaymode)
            return paths;

        foreach (string path in paths)
        {
            if (!string.Equals(path, FontPath, StringComparison.Ordinal))
                continue;

            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (font == null || font.atlasPopulationMode != AtlasPopulationMode.Dynamic ||
                font.sourceFontFile == null)
                break;

            // 空のフォントを繰り返し変更しない。
            if (font.characterTable.Count == 0 && font.glyphTable.Count == 0 &&
                font.atlasTextureCount <= 1)
                break;

            _isClearing = true;
            try
            {
                // 元フォント・設定・アセット参照を維持し、生成データだけをクリアする。
                font.ClearFontAssetData(setAtlasSizeToZero: true);
                EditorUtility.SetDirty(font);
                // SaveAssetsは呼ばず、現在の保存処理に任せる。
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[日本語フォント] 動的データの自動クリアに失敗しました: " +
                    exception.Message, font);
            }
            finally
            {
                _isClearing = false;
            }

            break;
        }

        return paths;
    }
}
