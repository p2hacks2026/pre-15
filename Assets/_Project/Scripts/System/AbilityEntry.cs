using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 言葉と能力の対応表の1行。インスペクターで編集し、実行中は書き換えない。
/// </summary>
[Serializable]
public class AbilityEntry
{
    [Tooltip("どの能力か")]
    [SerializeField] private AbilityType _ability;
    [Tooltip("この能力を発動する言い方の一覧（「！」と空白は無視される）")]
    [SerializeField] private string[] _keywords = Array.Empty<string>();
    [Tooltip("パッション0%のときの効果量")]
    [SerializeField] private float _minEffect;
    [Tooltip("パッション100%のときの効果量")]
    [SerializeField] private float _maxEffect = 1f;
    [Tooltip("発動してから同じ能力をもう一度使えるまでの待ち時間（秒）")]
    [SerializeField, Min(0f)] private float _cooldownSeconds = 5f;

    /// <summary>どの能力か。</summary>
    public AbilityType Ability => _ability;

    /// <summary>この能力を発動する言い方の一覧。</summary>
    public IReadOnlyList<string> Keywords => _keywords ?? Array.Empty<string>();

    /// <summary>パッション0%のときの効果量。</summary>
    public float MinEffect => _minEffect;

    /// <summary>パッション100%のときの効果量。</summary>
    public float MaxEffect => _maxEffect;

    /// <summary>待ち時間（秒）。</summary>
    public float CooldownSeconds => _cooldownSeconds;

    /// <summary>
    /// パッション（0〜1）から効果量を出す。最小値〜最大値の間を比例で決める。
    /// </summary>
    public float GetEffect(float passion)
    {
        return Mathf.Lerp(_minEffect, _maxEffect, Mathf.Clamp01(passion));
    }
}
