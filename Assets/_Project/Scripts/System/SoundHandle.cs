using System;

/// <summary>
/// ループSEの止める手がかり。<see cref="SoundPlayer.PlayLoopSe"/> が返す。
/// </summary>
public class SoundHandle
{
    private readonly Func<bool> _isPlaying;
    private readonly Action _stop;

    /// <summary>SoundPlayer だけが作る。</summary>
    internal SoundHandle(Func<bool> isPlaying, Action stop)
    {
        _isPlaying = isPlaying;
        _stop = stop;
    }

    /// <summary>まだ鳴っているか。止めた後や、鳴らせなかったときは false。</summary>
    public bool IsPlaying => _isPlaying != null && _isPlaying();

    /// <summary>止める。止まった後に呼んでも何も起きない。</summary>
    public void Stop()
    {
        _stop?.Invoke();
    }
}
