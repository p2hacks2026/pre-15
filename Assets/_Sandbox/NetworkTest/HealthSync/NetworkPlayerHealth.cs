using System;
using Unity.Netcode;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class NetworkPlayerHealth : NetworkBehaviour
{
    private readonly NetworkVariable<PlayerHealthSnapshot> _state = new NetworkVariable<PlayerHealthSnapshot>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private PlayerHealth _serverHealth;

    /// <summary>スポーン後に現在値を読み取り、以降の変更を StateChanged で受け取る。</summary>
    public PlayerHealthSnapshot State => _state.Value;
    public event Action<PlayerHealthSnapshot> StateChanged;

    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            _serverHealth = gameObject.AddComponent<PlayerHealth>();
            PublishHealth(_serverHealth.CurrentHp, _serverHealth.MaxHp);
            _serverHealth.HpChanged += PublishHealth;
        }

        _state.OnValueChanged += OnStateChanged;
        ApplyInputState(State);
    }

    public override void OnNetworkDespawn()
    {
        _state.OnValueChanged -= OnStateChanged;
        if (_serverHealth != null)
        {
            _serverHealth.HpChanged -= PublishHealth;
            Destroy(_serverHealth);
            _serverHealth = null;
        }
    }

    /// <summary>ホストでダメージを適用し、実際に体力が変化したとき true を返す。</summary>
    public bool TryApplyDamage(int amount)
    {
        if (!IsSpawned || !IsServer || _serverHealth == null || amount <= 0)
        {
            return false;
        }

        var previous = _serverHealth.CurrentHp;
        ((IDamageable)_serverHealth).TakeDamage(amount);
        return _serverHealth.CurrentHp != previous;
    }

    /// <summary>ホストで回復を適用し、実際に体力が変化したとき true を返す。</summary>
    public bool TryHeal(int amount)
    {
        if (!IsSpawned || !IsServer || _serverHealth == null || amount <= 0)
        {
            return false;
        }

        var previous = _serverHealth.CurrentHp;
        // PlayerHealth 内で現在値に加算するときの整数オーバーフローを防ぐ。
        _serverHealth.Heal(Math.Min(amount, int.MaxValue - previous));
        return _serverHealth.CurrentHp != previous;
    }

    private void PublishHealth(int currentHp, int maxHp)
    {
        _state.Value = new PlayerHealthSnapshot(currentHp, maxHp, _serverHealth.IsDead);
    }

    private void OnStateChanged(PlayerHealthSnapshot previous, PlayerHealthSnapshot current)
    {
        if (previous.IsDead != current.IsDead)
        {
            ApplyInputState(current);
        }
        StateChanged?.Invoke(current);
    }

    private void ApplyInputState(PlayerHealthSnapshot state)
    {
        if (TryGetComponent<OwnerPoseTestInput>(out var poseInput))
        {
            poseInput.enabled = !state.IsDead;
        }
        if (TryGetComponent<PlayerOwnershipProbe>(out var ownershipInput))
        {
            ownershipInput.enabled = !state.IsDead;
        }
    }
}
