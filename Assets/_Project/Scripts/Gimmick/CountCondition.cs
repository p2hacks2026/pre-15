using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 回数・連続入力の条件。ほかの条件(言葉・色・先頭・声量)を満たした発話だけを数え、
/// 必要な回数に達したら満たす。条件を満たさない発話では回数は増えず、減りもしない。
/// 発話間隔が上限を超えたり、最初の有効な発話から時間制限を超えたりすると、回数を0に戻す。
/// </summary>
public class CountCondition : GimmickProgressCondition
{
    private const int MaxRequiredCount = 99;

    [Tooltip("必要な発話回数")]
    [SerializeField, Range(2, MaxRequiredCount)] private int _requiredCount = 3;
    [Tooltip("有効な発話どうしの間隔の上限(秒)。これを超えると回数が0に戻る。0なら制限なし")]
    [SerializeField, Min(0f)] private float _maxIntervalSeconds = 2f;
    [Tooltip("最初の有効な発話からの時間制限(秒)。これを超えると回数が0に戻る。0なら制限なし")]
    [SerializeField, Min(0f)] private float _timeLimitSeconds = 10f;

    private int _current;
    private uint _countColors;
    internal uint CountColors => _countColors;
    private float _firstTime;
    private float _lastTime;

    public override int Current => _current;
    public override int Required => _requiredCount;

    /// <summary>発話間隔の上限(秒)。0は制限なし。</summary>
    public float MaxIntervalSeconds => _maxIntervalSeconds;

    /// <summary>時間制限(秒)。0は制限なし。</summary>
    public float TimeLimitSeconds => _timeLimitSeconds;

    public override bool TryAdvance(in GimmickContext context, float now, out string reason)
    {
        // 時間切れ後の発話は、新しい1回目として数える。
        if (_current > 0 && IsExpired(now)) ResetProgress();
        if (_current == 0) _firstTime = now;
        if (_requiredCount <= GimmickNodeProgress.MaxCountColorSlots)
        {
            var gimmick = GetComponent<Gimmick>();
            int index = gimmick != null ? gimmick.GetColorIndex(context.Speaker) : -1;
            _countColors = GimmickNodeProgress.SetCountColor(_countColors, _current, index);
        }
        _current++;
        _lastTime = now;
        NotifyProgressChanged();

        if (IsComplete)
        {
            reason = null;
            return true;
        }

        reason = "回数が足りません(" + _current + "/" + _requiredCount + ")";
        return false;
    }

    public override bool Tick(float now)
    {
        if (_current == 0 || IsComplete || !IsExpired(now)) return false;
        ResetProgress();
        return true;
    }

    public override void ResetProgress()
    {
        if (_current == 0) return;
        _current = 0;
        _countColors = 0;
        NotifyProgressChanged();
    }

    public override void ApplyRemote(int current) => ApplyRemote(current, 0u);

    internal void ApplyRemote(int current, uint countColors)
    {
        int value = Mathf.Clamp(current, 0, _requiredCount);
        uint colors = GimmickNodeProgress.TrimCountColors(countColors, value);
        if (value == _current && colors == _countColors) return;
        _current = value;
        _countColors = colors;
        NotifyProgressChanged();
    }

    public override bool Validate(IReadOnlyList<Color> colors, out string error)
    {
        if (_requiredCount < 2 || _requiredCount > MaxRequiredCount)
        {
            error = "必要回数は 2〜" + MaxRequiredCount + " にしてください";
            return false;
        }

        if (_maxIntervalSeconds > 0f && _timeLimitSeconds > 0f && _maxIntervalSeconds > _timeLimitSeconds)
        {
            error = "発話間隔の上限が時間制限より長いです(間隔の上限は効きません)";
            return false;
        }

        error = null;
        return true;
    }

    private bool IsExpired(float now)
    {
        return (_maxIntervalSeconds > 0f && now - _lastTime > _maxIntervalSeconds) ||
               (_timeLimitSeconds > 0f && now - _firstTime > _timeLimitSeconds);
    }
}
