/// <summary>
/// 能力が発動したときの知らせの中身。
/// </summary>
public readonly struct AbilityActivation
{
    /// <summary>発動した能力。</summary>
    public AbilityType Ability { get; }

    /// <summary>発動に使われた言葉（入口に渡されたまま）。</summary>
    public string Keyword { get; }

    /// <summary>パッション（0〜1）。</summary>
    public float Passion { get; }

    /// <summary>パッションから決まった効果量。</summary>
    public float EffectAmount { get; }

    public AbilityActivation(AbilityType ability, string keyword, float passion, float effectAmount)
    {
        Ability = ability;
        Keyword = keyword;
        Passion = passion;
        EffectAmount = effectAmount;
    }
}
