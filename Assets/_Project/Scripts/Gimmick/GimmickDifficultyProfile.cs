using System;
using UnityEngine;

/// <summary>開発側の難易度設定。上昇率は進行量1あたりの増加量。</summary>
[Serializable]
public sealed class GimmickDifficultyProfile
{
    [SerializeField, Range(1f, 10f)] private float _initial = 1f;
    [SerializeField, Min(0f)] private float _rise = 4f;
    [SerializeField, Range(1f, 10f)] private float _limit = 4f;

    public float Initial => _initial;
    public float Rise => _rise;
    public float Limit => _limit;

    public GimmickDifficultyProfile(float initial, float rise, float limit)
    {
        _initial = initial;
        _rise = rise;
        _limit = limit;
    }

    public bool Validate(out string error)
    {
        if (!IsFinite(_initial) || !IsFinite(_rise) || !IsFinite(_limit) ||
            _initial < 1f || _initial > 10f || _rise < 0f || _limit < _initial || _limit > 10f)
        { error = "難易度の初期値・上昇率・上限が不正です"; return false; }
        error = null;
        return true;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
