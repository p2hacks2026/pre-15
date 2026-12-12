using System;
using System.Collections.Generic;

/// <summary>開始用の言葉とラウンド内の発話済み話者を管理する。</summary>
public sealed class GameStartCondition
{
    public const string Word = "にげろ";
    private readonly HashSet<ulong> _spoken = new();

    public int Count => _spoken.Count;
    public bool HasSpoken(ulong clientId)
    => _spoken.Contains(clientId);

    public bool TryAccept(ulong clientId, string word) =>
        string.Equals(SpeechVocabularyRegistry.Normalize(word), Word, StringComparison.Ordinal) &&
        _spoken.Add(clientId);

    public bool IsComplete(IReadOnlyCollection<ulong> participants)
    {
        if (participants == null || participants.Count == 0) return false;
        foreach (ulong id in participants)
            if (!_spoken.Contains(id)) return false;
        return true;
    }

    public void Remove(ulong clientId) => _spoken.Remove(clientId);
    public void Reset() => _spoken.Clear();
}
