using UnityEngine;

/// <summary>
/// 確認用の仮能力（ビュー）。能力の仕組みの知らせを受けて Console に出す。本番からは参照しない。
/// </summary>
public class AbilityTestLogger : MonoBehaviour
{
    [Tooltip("知らせを受ける相手（Player の AbilityActivator）")]
    [SerializeField] private AbilityActivator _abilityActivator;

    private void OnEnable()
    {
        if (_abilityActivator == null)
        {
            Debug.LogWarning("[能力テスト] AbilityActivator が設定されていません", this);
            return;
        }

        _abilityActivator.Activated += OnActivated;
        _abilityActivator.Failed += OnFailed;
    }

    private void OnDisable()
    {
        if (_abilityActivator == null)
        {
            return;
        }

        _abilityActivator.Activated -= OnActivated;
        _abilityActivator.Failed -= OnFailed;
    }

    private void OnActivated(AbilityActivation activation)
    {
        Debug.Log($"[能力] 発動: {activation.Keyword} / 能力 {activation.Ability} / パッション {activation.Passion * 100f:0}% / 効果量 {activation.EffectAmount:0.00}");
    }

    private void OnFailed(string keyword, float passion, AbilityFailReason reason)
    {
        string reasonText = reason == AbilityFailReason.CoolingDown ? "待ち時間中" : "表にない言葉";
        Debug.Log($"[能力] 不発: {keyword} / パッション {passion * 100f:0}% / 理由 {reasonText}");
    }

    /// <summary>
    /// 確認用: 対応表にない言葉で入口を呼ぶ。
    /// </summary>
    [ContextMenu("表にない言葉で呼ぶ")]
    private void ActivateUnknownKeyword()
    {
        if (_abilityActivator != null)
        {
            _abilityActivator.TryActivate("テスト", 1f);
        }
    }
}
