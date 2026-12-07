using System;
using UnityEngine;

/// <summary>
/// プレイヤーの体力を管理する。体力が0になると死亡し、移動・視点の操作を止める。
/// </summary>
public class PlayerHealth : MonoBehaviour, IDamageable
{
    [Header("体力")]
    [Tooltip("最大体力（開始時はこの値で満タン）")]
    [SerializeField, Min(1)] private int _maxHp = 100;

    private PlayerMovement _playerMovement;
    private PlayerLook _playerLook;

    /// <summary>体力が変わったときに呼ばれる（引数: 現在の体力, 最大体力）。</summary>
    public event Action<int, int> HpChanged;

    /// <summary>死亡した瞬間に1回だけ呼ばれる。</summary>
    public event Action Died;

    /// <summary>最大体力。</summary>
    public int MaxHp => _maxHp;

    /// <summary>現在の体力。</summary>
    public int CurrentHp { get; private set; }

    /// <summary>死亡しているか。</summary>
    public bool IsDead { get; private set; }

    private void Awake()
    {
        _playerMovement = GetComponent<PlayerMovement>();
        _playerLook = GetComponent<PlayerLook>();
        CurrentHp = _maxHp;
    }

    /// <summary>
    /// ダメージを受ける。0以下の量や死亡後は何もしない。体力が0になったら死亡する。
    /// </summary>
    public void TakeDamage(int amount)
    {
        if (amount <= 0 || IsDead)
        {
            return;
        }

        CurrentHp = Mathf.Max(0, CurrentHp - amount);

        if (CurrentHp == 0)
        {
            Die();
            HpChanged?.Invoke(CurrentHp, _maxHp);
            Died?.Invoke();
            return;
        }

        HpChanged?.Invoke(CurrentHp, _maxHp);
    }

    /// <summary>
    /// 回復する。0以下の量や死亡後は何もしない。最大体力を超えない。
    /// </summary>
    public void Heal(int amount)
    {
        if (amount <= 0 || IsDead)
        {
            return;
        }

        int previousHp = CurrentHp;
        CurrentHp = Mathf.Min(_maxHp, CurrentHp + amount);

        // 満タンなどで変わらなかったときは通知しない
        if (CurrentHp != previousHp)
        {
            HpChanged?.Invoke(CurrentHp, _maxHp);
        }
    }

    /// <summary>
    /// 死亡状態にして、移動・視点の操作を止める（カーソル固定はそのまま）。
    /// </summary>
    private void Die()
    {
        IsDead = true;

        if (_playerMovement != null)
        {
            _playerMovement.IsControlEnabled = false;
        }

        if (_playerLook != null)
        {
            _playerLook.IsControlEnabled = false;
        }
    }
}
