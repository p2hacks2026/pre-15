using System;
using Unity.Netcode;

public struct PlayerHealthSnapshot : INetworkSerializable, IEquatable<PlayerHealthSnapshot>
{
    private int _currentHp;
    private int _maxHp;
    private bool _isDead;

    public int CurrentHp => _currentHp;
    public int MaxHp => _maxHp;
    public bool IsDead => _isDead;

    public PlayerHealthSnapshot(int currentHp, int maxHp, bool isDead)
    {
        _currentHp = currentHp;
        _maxHp = maxHp;
        _isDead = isDead;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref _currentHp);
        serializer.SerializeValue(ref _maxHp);
        serializer.SerializeValue(ref _isDead);
    }

    public bool Equals(PlayerHealthSnapshot other)
    {
        return _currentHp == other._currentHp && _maxHp == other._maxHp && _isDead == other._isDead;
    }
}
