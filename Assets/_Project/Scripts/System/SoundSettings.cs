using System;
using UnityEngine;

/// <summary>
/// 音再生の設定（データ）。音量・同時再生数・フェード秒・3D音の最大距離を持つ。
/// </summary>
[Serializable]
public class SoundSettings
{
    [Tooltip("全体の音量（0〜1）")]
    [SerializeField, Range(0f, 1f)] private float _masterVolume = 1f;

    [Tooltip("SEの音量（0〜1）")]
    [SerializeField, Range(0f, 1f)] private float _seVolume = 1f;

    [Tooltip("BGMの音量（0〜1）")]
    [SerializeField, Range(0f, 1f)] private float _bgmVolume = 1f;

    [Tooltip("SEを同時に鳴らせる数の上限（ループSEも含む）")]
    [SerializeField, Min(1)] private int _maxSimultaneousSe = 16;

    [Tooltip("BGMを切り替える・止めるときのフェード秒（0なら即時）")]
    [SerializeField, Min(0f)] private float _bgmFadeSeconds = 0.5f;

    [Tooltip("3D音が聞こえる最大距離（m）")]
    [SerializeField, Min(1f)] private float _maxDistance = 30f;

    /// <summary>全体の音量（0〜1）。</summary>
    public float MasterVolume
    {
        get => _masterVolume;
        set => _masterVolume = Mathf.Clamp01(value);
    }

    /// <summary>SEの音量（0〜1）。</summary>
    public float SeVolume
    {
        get => _seVolume;
        set => _seVolume = Mathf.Clamp01(value);
    }

    /// <summary>BGMの音量（0〜1）。</summary>
    public float BgmVolume
    {
        get => _bgmVolume;
        set => _bgmVolume = Mathf.Clamp01(value);
    }

    /// <summary>SEを同時に鳴らせる数の上限。</summary>
    public int MaxSimultaneousSe => Mathf.Max(1, _maxSimultaneousSe);

    /// <summary>BGMのフェード秒。</summary>
    public float BgmFadeSeconds => Mathf.Max(0f, _bgmFadeSeconds);

    /// <summary>3D音が聞こえる最大距離（m）。</summary>
    public float MaxDistance => Mathf.Max(1f, _maxDistance);
}
