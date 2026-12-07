using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 言葉とパッションを受け取り、対応表に従って能力を発動する（ロジック）。
/// 発動・不発は知らせを出すだけで、表示は受け取る側が行う。
/// </summary>
public class AbilityActivator : MonoBehaviour
{
    [Tooltip("使う対応表")]
    [SerializeField] private AbilityTable _abilityTable;

    // 能力ごとの「次に発動できる時刻」（Time.time 基準）
    private readonly Dictionary<AbilityType, float> _nextAvailableTimes = new Dictionary<AbilityType, float>();

    /// <summary>能力が発動したときに呼ばれる。能力側は Ability で自分の能力か見分ける。</summary>
    public event Action<AbilityActivation> Activated;

    /// <summary>不発のときに呼ばれる（引数: 言葉, パッション0〜1, 理由）。</summary>
    public event Action<string, float, AbilityFailReason> Failed;

    /// <summary>1回でも発動したか。</summary>
    public bool HasActivated { get; private set; }

    /// <summary>最後に発動した内容（HasActivated が false の間は既定値）。</summary>
    public AbilityActivation LastActivation { get; private set; }

    /// <summary>
    /// 入口。言葉とパッション（0〜1、範囲外は収める）を渡して発動を試みる。発動したら true。
    /// </summary>
    public bool TryActivate(string keyword, float passion)
    {
        float clampedPassion = Mathf.Clamp01(passion);

        if (_abilityTable == null)
        {
            Debug.LogWarning("[能力] 対応表が設定されていません", this);
            return false;
        }

        if (!_abilityTable.TryFind(keyword, out AbilityEntry entry))
        {
            Failed?.Invoke(keyword, clampedPassion, AbilityFailReason.UnknownKeyword);
            return false;
        }

        if (GetCooldownRemaining(entry.Ability) > 0f)
        {
            Failed?.Invoke(keyword, clampedPassion, AbilityFailReason.CoolingDown);
            return false;
        }

        _nextAvailableTimes[entry.Ability] = Time.time + entry.CooldownSeconds;

        var activation = new AbilityActivation(entry.Ability, keyword, clampedPassion, entry.GetEffect(clampedPassion));
        LastActivation = activation;
        HasActivated = true;
        Activated?.Invoke(activation);
        return true;
    }

    /// <summary>
    /// 能力の待ち時間の残り秒を返す。待ち時間中でなければ0。
    /// </summary>
    public float GetCooldownRemaining(AbilityType ability)
    {
        if (!_nextAvailableTimes.TryGetValue(ability, out float nextAvailableTime))
        {
            return 0f;
        }

        return Mathf.Max(0f, nextAvailableTime - Time.time);
    }
}
