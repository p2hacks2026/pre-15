using System;
using UnityEngine;

/// <summary>
/// 能力「来るなー！」（走力アップ）。仕組みからの発動を受けて、一定時間だけ移動の速さの倍率を上げる（ロジック）。
/// 倍率は対応表の効果量をそのまま使う。表示は受け取る側が行い、この能力は表示側を知らない。
/// </summary>
[RequireComponent(typeof(PlayerMovement))]
public class SpeedUpAbility : MonoBehaviour
{
    [Tooltip("発動を知らせる仕組み（空なら同じオブジェクトから探す）")]
    [SerializeField] private AbilityActivator _abilityActivator;

    [Tooltip("効果が続く時間（秒）")]
    [SerializeField, Min(0.1f)] private float _durationSeconds = 5f;

    private PlayerMovement _playerMovement;

    /// <summary>効果中か。</summary>
    public bool IsActive { get; private set; }

    /// <summary>効果の残り秒（効果中でなければ0）。</summary>
    public float RemainingSeconds { get; private set; }

    /// <summary>今の倍率（効果中でなければ1）。</summary>
    public float CurrentMultiplier { get; private set; } = 1f;

    /// <summary>効果の開始時（再発動で更新したときも）に呼ばれる（引数: 倍率）。</summary>
    public event Action<float> Started;

    /// <summary>効果が終わったときに呼ばれる。</summary>
    public event Action Ended;

    private void Awake()
    {
        _playerMovement = GetComponent<PlayerMovement>();

        if (_abilityActivator == null)
        {
            _abilityActivator = GetComponent<AbilityActivator>();
        }
    }

    private void OnEnable()
    {
        if (_abilityActivator != null)
        {
            _abilityActivator.Activated += HandleActivated;
        }
        else
        {
            Debug.LogWarning("[走力アップ] AbilityActivator が見つかりません。", this);
        }
    }

    private void OnDisable()
    {
        if (_abilityActivator != null)
        {
            _abilityActivator.Activated -= HandleActivated;
        }

        if (IsActive)
        {
            End();
        }
    }

    private void Update()
    {
        if (!IsActive)
        {
            return;
        }

        RemainingSeconds -= Time.deltaTime;
        if (RemainingSeconds <= 0f)
        {
            End();
        }
    }

    private void HandleActivated(AbilityActivation activation)
    {
        if (activation.Ability != AbilityType.SpeedUp)
        {
            return;
        }

        // 効果中の再発動は重ねず、倍率を新しい値にして時間を最初からにする
        IsActive = true;
        CurrentMultiplier = activation.EffectAmount;
        RemainingSeconds = _durationSeconds;
        _playerMovement.SpeedMultiplier = CurrentMultiplier;

        Debug.Log($"[走力アップ] 発動: 倍率 {CurrentMultiplier:F2}（{_durationSeconds:F1}秒）", this);
        Started?.Invoke(CurrentMultiplier);
    }

    private void End()
    {
        IsActive = false;
        RemainingSeconds = 0f;
        CurrentMultiplier = 1f;
        _playerMovement.SpeedMultiplier = 1f;

        Debug.Log("[走力アップ] 終了", this);
        Ended?.Invoke();
    }
}
