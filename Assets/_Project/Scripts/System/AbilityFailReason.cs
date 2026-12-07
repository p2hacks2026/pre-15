/// <summary>
/// 能力が発動しなかった理由。
/// </summary>
public enum AbilityFailReason
{
    /// <summary>対応表にない言葉だった。</summary>
    UnknownKeyword,

    /// <summary>その能力の待ち時間中だった。</summary>
    CoolingDown,
}
