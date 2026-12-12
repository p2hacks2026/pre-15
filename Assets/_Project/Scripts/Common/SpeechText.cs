using System.Text;

/// <summary>発話の比較で共通に用いる正規化。空白と全角・半角の感嘆符を無視する。</summary>
public static class SpeechText
{
    public static string Normalize(string word)
    {
        if (string.IsNullOrEmpty(word)) return string.Empty;

        var result = new StringBuilder(word.Length);
        foreach (char character in word)
        {
            if (!char.IsWhiteSpace(character) && character != '！' && character != '!')
                result.Append(character);
        }
        return result.ToString();
    }
}
