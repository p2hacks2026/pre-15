using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 言葉と能力の対応表（データ）。実行中は書き換えない。
/// </summary>
[CreateAssetMenu(fileName = "AbilityTable", menuName = "P2HACKS/Ability Table")]
public class AbilityTable : ScriptableObject
{
    [Tooltip("対応表の行")]
    [SerializeField] private AbilityEntry[] _entries = Array.Empty<AbilityEntry>();

    /// <summary>対応表の行。</summary>
    public IReadOnlyList<AbilityEntry> Entries => _entries ?? Array.Empty<AbilityEntry>();

    /// <summary>
    /// 言葉に合う行を探す。前後の空白・途中の空白と「！」「!」を除いてから、言い方と完全一致で比べる。
    /// </summary>
    public bool TryFind(string keyword, out AbilityEntry entry)
    {
        entry = null;
        string normalizedKeyword = Normalize(keyword);
        if (normalizedKeyword.Length == 0)
        {
            return false;
        }

        foreach (AbilityEntry candidate in Entries)
        {
            if (candidate == null)
            {
                continue;
            }

            foreach (string word in candidate.Keywords)
            {
                if (Normalize(word) == normalizedKeyword)
                {
                    entry = candidate;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 比べる前に、空白と「！」「!」を取り除く。
    /// </summary>
    private static string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c) || c == '！' || c == '!')
            {
                continue;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }
}
