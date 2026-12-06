using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 確認用: キー入力でプレイヤーにダメージ・回復を与え、体力の変化と死亡を Console に表示する。
/// 本番からは参照しない。
/// </summary>
public class PlayerHealthTester : MonoBehaviour
{
    [Tooltip("対象のプレイヤーの体力")]
    [SerializeField] private PlayerHealth _playerHealth;

    [Header("ダメージ")]
    [SerializeField] private Key _damageKey = Key.K;
    [SerializeField, Min(1)] private int _damageAmount = 10;

    [Header("回復")]
    [SerializeField] private Key _healKey = Key.H;
    [SerializeField, Min(1)] private int _healAmount = 10;

    private void OnEnable()
    {
        if (_playerHealth == null)
        {
            Debug.LogWarning("PlayerHealthTester: Player Health が割り当てられていません。", this);
            return;
        }

        _playerHealth.HpChanged += OnHpChanged;
        _playerHealth.Died += OnDied;
    }

    private void OnDisable()
    {
        if (_playerHealth == null)
        {
            return;
        }

        _playerHealth.HpChanged -= OnHpChanged;
        _playerHealth.Died -= OnDied;
    }

    private void Update()
    {
        if (_playerHealth == null || Keyboard.current == null)
        {
            return;
        }

        if (Keyboard.current[_damageKey].wasPressedThisFrame)
        {
            _playerHealth.TakeDamage(_damageAmount);
        }

        if (Keyboard.current[_healKey].wasPressedThisFrame)
        {
            _playerHealth.Heal(_healAmount);
        }
    }

    private void OnHpChanged(int currentHp, int maxHp)
    {
        Debug.Log($"体力 {currentHp}/{maxHp}");
    }

    private void OnDied()
    {
        Debug.Log("死亡しました");
    }
}
