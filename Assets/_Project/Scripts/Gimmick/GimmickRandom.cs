/// <summary>シードから同じ列を再現できる乱数（実行環境に依存しない自前実装）。</summary>
public sealed class GimmickRandom
{
    private uint _state;

    public GimmickRandom(int seed)
    {
        unchecked
        {
            _state = (uint)seed * 2654435761u + 0x9E3779B9u;
        }

        if (_state == 0) _state = 1;
    }

    private uint Next()
    {
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return _state;
    }

    /// <summary>min 以上 max 未満の整数。</summary>
    public int Range(int min, int max)
    {
        if (max <= min) return min;
        return min + (int)(Next() % (uint)(max - min));
    }

    /// <summary>0以上1未満の小数。</summary>
    public float Value() => (Next() & 0xFFFFFF) / (float)0x1000000;
}
