using System;
using System.Diagnostics;

/// <summary>
/// 声量の測定（ロジック）。音声を受け取り、発話区間の音量（RMS、dBFS）を測る。
/// 言葉の判定は知らない。メインスレッドから使う。
/// </summary>
public class VoiceMeter
{
    private const float SilenceDbfs = -80f;

    private float _voiceThresholdDbfs;
    private double _sumMeanSquare;
    private int _voicedBlockCount;
    private long _lastVoicedTicks;

    public VoiceMeter(float voiceThresholdDbfs)
    {
        _voiceThresholdDbfs = voiceThresholdDbfs;
    }

    /// <summary>声が出ているとみなす音量（dBFS）を変える。</summary>
    public void SetVoiceThreshold(float voiceThresholdDbfs)
    {
        _voiceThresholdDbfs = voiceThresholdDbfs;
    }

    /// <summary>直近のブロックの音量（dBFS）。無音は -80。</summary>
    public float CurrentDbfs { get; private set; } = SilenceDbfs;

    /// <summary>声が出ているブロックを溜めている最中か。</summary>
    public bool HasUtterance => _voicedBlockCount > 0;

    /// <summary>約20ms分の波形を渡す。チャンネルはまとめて平均の二乗を取る。</summary>
    public void Feed(float[] samples)
    {
        if (samples == null || samples.Length == 0)
        {
            return;
        }

        double sum = 0.0;
        for (int i = 0; i < samples.Length; i++)
        {
            sum += (double)samples[i] * samples[i];
        }

        double meanSquare = sum / samples.Length;
        CurrentDbfs = ToDbfs(meanSquare);
        if (CurrentDbfs >= _voiceThresholdDbfs)
        {
            _sumMeanSquare += meanSquare;
            _voicedBlockCount++;
            _lastVoicedTicks = Stopwatch.GetTimestamp();
        }
    }

    /// <summary>
    /// 溜めた発話区間の音量（dBFS）と、最後に声が出てからの秒数を取り出して、溜めた分を空にする。
    /// 声が出ていなければ false。
    /// </summary>
    public bool TakeUtterance(out float dbfs, out float secondsSinceVoice)
    {
        if (_voicedBlockCount == 0)
        {
            dbfs = SilenceDbfs;
            secondsSinceVoice = 0f;
            return false;
        }

        dbfs = ToDbfs(_sumMeanSquare / _voicedBlockCount);
        secondsSinceVoice = (float)((Stopwatch.GetTimestamp() - _lastVoicedTicks) / (double)Stopwatch.Frequency);
        _sumMeanSquare = 0.0;
        _voicedBlockCount = 0;
        return true;
    }

    /// <summary>溜めた分を捨てる。</summary>
    public void Reset()
    {
        _sumMeanSquare = 0.0;
        _voicedBlockCount = 0;
    }

    private static float ToDbfs(double meanSquare)
    {
        if (meanSquare <= 1e-12)
        {
            return SilenceDbfs;
        }

        return (float)Math.Max(SilenceDbfs, 10.0 * Math.Log10(meanSquare));
    }
}
