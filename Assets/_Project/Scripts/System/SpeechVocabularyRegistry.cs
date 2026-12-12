using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>固定語彙とルーム内の名前を同じ一覧から認識器へ渡す。</summary>
public sealed class SpeechVocabularyRegistry
{
    public const int MaxPlayerNameLength = 4;
    private readonly HashSet<string> _keywords = new(StringComparer.Ordinal);
    private readonly Dictionary<ulong, string> _names = new();

    public static string Normalize(string word) => SpeechText.Normalize(word);

    public static bool IsPlayerName(string name) =>
        !string.IsNullOrEmpty(name) && name.Length <= MaxPlayerNameLength &&
        name.All(c => c >= '\u3041' && c <= '\u3096');

    public bool RegisterKeyword(string word)
    {
        string key = Normalize(word);
        if (key.Length == 0 || _names.ContainsValue(key)) return false;
        _keywords.Add(key);
        return true;
    }

    public bool CanSetPlayerName(ulong clientId, string name, out string error)
    {
        if (!IsPlayerName(name))
        {
            error = "名前はひらがな1～4文字で入力してください。";
            return false;
        }
        if (_keywords.Contains(name))
        {
            error = "既存のキーワードと重複しています。";
            return false;
        }
        if (_names.Any(pair => pair.Key != clientId && pair.Value == name))
        {
            error = "他の参加者が使用している名前です。";
            return false;
        }
        error = "";
        return true;
    }

    public bool TrySetPlayerName(ulong clientId, string name, out string error)
    {
        if (!CanSetPlayerName(clientId, name, out error)) return false;
        _names[clientId] = name;
        return true;
    }

    public void RemovePlayerName(ulong clientId) => _names.Remove(clientId);
    public void ClearPlayerNames() => _names.Clear();
    public IReadOnlyList<string> GetRecognitionWords() =>
        _keywords.Concat(_names.Values).Distinct(StringComparer.Ordinal).OrderBy(word => word, StringComparer.Ordinal).ToArray();
}
