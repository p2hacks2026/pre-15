using System.Text;

/// <summary>ギミックの言葉比較で使う共通の正規化。空白と「！」を無視する。</summary>
public static class GimmickText
{
    public static string Normalize(string word)
    {
        if (string.IsNullOrEmpty(word)) return "";
        var builder = new StringBuilder(word.Length);
        foreach (char c in word)
        {
            if (char.IsWhiteSpace(c) || c == '！' || c == '!') continue;
            builder.Append(c);
        }
        return builder.ToString();
    }
}
