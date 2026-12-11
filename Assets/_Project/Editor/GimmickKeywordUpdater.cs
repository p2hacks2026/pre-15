#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>統合検証で調整した発話キーワードを本番Prefabへ反映する一時ツール。</summary>
public static class GimmickKeywordUpdater
{
    private const string ProductionRoot = "Assets/_Project/Prefabs/Stage/";
    private const string MenuPath = "Tools/Gimmick/Update Production Keywords";

    // 統合検証環境で確認済みの発話順。大声のみの空キーワードも検証する。
    private static readonly (string Prefab, string[] Words)[] Targets =
    {
        ("Gimmick_Door", new[] { "ひらけ" }),
        ("Gimmick_Door_Shout", new[] { "" }),
        ("Gimmick_Door_WordLoud", new[] { "あげろ" }),
        ("Gimmick_Door_Repeat", new[] { "おせ" }),
        ("Gimmick_Door_RepeatLoud", new[] { "おせ" }),
        ("Gimmick_Door_People2", new[] { "ひらけ" }),
        ("Gimmick_Door_PeopleAll", new[] { "ひらけ" }),
        ("Gimmick_Door_People2Count3", new[] { "おせ" }),
        ("Gimmick_Door_PeopleGroup", new[] { "かいじょ", "ひらけ" }),
        ("MultiWordObstacle", new[] { "かいじょ", "ひらけ" }),
        ("MultiWordObstacle_3Words", new[] { "とめろ", "かいじょ", "ひらけ" }),
        ("Gimmick_Door_DynamicRole", new[] { "まかせろ", "おせ", "ひらけ" }),
        ("Gimmick_Door_ProgressDecay", new[] { "おせ", "ひらけ" }),
        ("Gimmick_Door_Timing", new[] { "ひらけ" }),
        ("Gimmick_Door_Parallel", new[] { "まかせろ", "おせ", "ひらけ" }),
        ("Gimmick_Door_Simultaneous", new[] { "ひらけ" })
    };

    [MenuItem(MenuPath)]
    public static void UpdateKeywords()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        try
        {
            ValidateKeywords();
            if (!EditorUtility.DisplayDialog("発話キーワードの統一",
                "本番Prefabの条件ツリーにある発話キーワードだけを更新します。その他の条件は変更しません。",
                "更新", "中止")) return;

            int changed = 0;
            foreach (var target in Targets)
            {
                string path = ProductionRoot + target.Prefab + ".prefab";
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var speech = GetSpeechConditions(root, path, target.Words);
                    string[] before = speech.Select(node => node.Word).ToArray();
                    if (before.SequenceEqual(target.Words))
                    {
                        Debug.Log("[キーワード統一] 変更なし: " + target.Prefab);
                        continue;
                    }

                    for (int i = 0; i < speech.Length; i++)
                        if (speech[i].Word != target.Words[i]) speech[i].SetWord(target.Words[i]);

                    EditorUtility.SetDirty(root.GetComponent<Gimmick>());
                    PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
                    if (!success) throw new InvalidOperationException("Prefabの保存に失敗: " + path);
                    changed++;
                    Debug.Log("[キーワード統一] " + target.Prefab + ": " +
                        string.Join(" / ", before) + " → " + string.Join(" / ", target.Words));
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            // 保存後に再読み込みし、実際に保存された設定を確認する。
            ValidateKeywords(true);
            Debug.Log("[キーワード統一] 完了: " + changed + "件更新 / " +
                (Targets.Length - changed) + "件変更なし");
        }
        catch (Exception exception)
        {
            Debug.LogError("[キーワード統一] 中断: " + exception);
            EditorUtility.DisplayDialog("発話キーワードの統一",
                "処理を中断しました。ConsoleとPrefabの変更差分を確認してください。", "OK");
        }
    }

    [MenuItem(MenuPath, true)]
    private static bool CanUpdateKeywords() => !EditorApplication.isPlayingOrWillChangePlaymode;

    // 全対象を先に検証し、条件数の不一致などがある場合は保存を開始しない。
    private static void ValidateKeywords(bool requireMatch = false)
    {
        foreach (var target in Targets)
        {
            string path = ProductionRoot + target.Prefab + ".prefab";
            GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var speech = GetSpeechConditions(root, path, target.Words);
            if (requireMatch && !speech.Select(node => node.Word).SequenceEqual(target.Words))
                throw new InvalidOperationException("保存後のキーワードが一致しません: " + path);
        }
    }

    private static GimmickSpeechCondition[] GetSpeechConditions(
        GameObject root, string path, string[] words)
    {
        if (root == null) throw new InvalidOperationException("Prefabがありません: " + path);
        var gimmick = root.GetComponent<Gimmick>();
        if (gimmick == null || !gimmick.HasConditionTree)
            throw new InvalidOperationException("条件ツリーがありません: " + path);

        var nodes = gimmick.GetConditionNodes();
        var speech = nodes.OfType<GimmickSpeechCondition>().ToArray();
        if (speech.Length != words.Length)
            throw new InvalidOperationException("発話条件数が一致しません: " + path);

        for (int i = 0; i < speech.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(speech[i].Word) != string.IsNullOrWhiteSpace(words[i]))
                throw new InvalidOperationException("単語条件の有無が一致しません: " + path + " (" + i + ")");
        }
        return speech;
    }
}
#endif
