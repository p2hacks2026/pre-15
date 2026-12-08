/// <summary>
/// 聞き取った1回の発話の結果（知らせ用のデータ）。
/// </summary>
public readonly struct VoiceHeard
{
    /// <summary>認識した文（空白・未知語を除いたもの）。</summary>
    public string Text { get; }

    /// <summary>発話区間の音量（dBFS、RMS）。</summary>
    public float Dbfs { get; }

    /// <summary>仮のパッション（0〜1）。</summary>
    public float Passion { get; }

    /// <summary>声が途切れてから、この結果を受け取るまでの秒数。</summary>
    public float DelaySeconds { get; }

    /// <summary>能力が発動したか。</summary>
    public bool Activated { get; }

    public VoiceHeard(string text, float dbfs, float passion, float delaySeconds, bool activated)
    {
        Text = text;
        Dbfs = dbfs;
        Passion = passion;
        DelaySeconds = delaySeconds;
        Activated = activated;
    }
}
