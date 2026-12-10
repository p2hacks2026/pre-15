using UnityEngine;

/// <summary>
/// 音声入力の設定（データ）。実行中は書き換えない。
/// 音量はすべて dBFS（0が最大、小さいほど静か）で、端末ごとの相対的な入力レベル。
/// </summary>
[CreateAssetMenu(fileName = "VoiceSettings", menuName = "P2HACKS/Voice Settings")]
public class VoiceSettings : ScriptableObject
{
    [Tooltip("StreamingAssets の中にある Vosk 日本語モデルのフォルダ名")]
    [SerializeField] private string _modelFolderName = "vosk-model-small-ja-0.22";

    [Tooltip("これ以上の音量を「声が出ている」とみなす（dBFS）")]
    [SerializeField] private float _voiceThresholdDbfs = -35f;

    [Tooltip("声が途切れてからこの秒数が過ぎたら発話の終わりとして確定する")]
    [SerializeField, Range(0.1f, 1f)] private float _endSilenceSeconds = 0.3f;

    [Tooltip("パッション0%にあたる、普通の声の音量（dBFS）")]
    [SerializeField] private float _normalVoiceDbfs = -28f;

    [Tooltip("パッション100%にあたる、大声の音量（dBFS）")]
    [SerializeField] private float _shoutVoiceDbfs = -14f;

    [Tooltip("ギミックの声量条件で、普通の声と大声を分ける境目(声量%)。これ以上が大声、未満が普通")]
    [SerializeField, Range(1f, 99f)] private float _loudThresholdPercent = 75f;

    public const float DefaultMaxGimmickIntervalSeconds = 2f;

    [Tooltip("連続発話で許容する最大間隔（秒）。0は制限なし")]
    [SerializeField, Min(0f)] private float _maxGimmickIntervalSeconds = DefaultMaxGimmickIntervalSeconds;

    public float MaxGimmickIntervalSeconds => _maxGimmickIntervalSeconds;

    /// <summary>普通の声と大声の境目(声量%、1〜99)。</summary>
    public float LoudThresholdPercent => _loudThresholdPercent;

    /// <summary>StreamingAssets の中のモデルのフォルダ名。</summary>
    public string ModelFolderName => _modelFolderName;

    /// <summary>声が出ているとみなす音量（dBFS）。</summary>
    public float VoiceThresholdDbfs => _voiceThresholdDbfs;

    /// <summary>発話の終わりとみなす無音の長さ（秒）。</summary>
    public float EndSilenceSeconds => _endSilenceSeconds;

    /// <summary>パッション0%の音量（dBFS）。</summary>
    public float NormalVoiceDbfs => _normalVoiceDbfs;

    /// <summary>パッション100%の音量（dBFS）。</summary>
    public float ShoutVoiceDbfs => _shoutVoiceDbfs;

    private void OnValidate()
    {
        if (float.IsNaN(_maxGimmickIntervalSeconds) || float.IsInfinity(_maxGimmickIntervalSeconds))
            _maxGimmickIntervalSeconds = DefaultMaxGimmickIntervalSeconds;
        _maxGimmickIntervalSeconds = Mathf.Max(0f, _maxGimmickIntervalSeconds);
        _voiceThresholdDbfs = Mathf.Clamp(_voiceThresholdDbfs, -80f, 0f);
        _loudThresholdPercent = Mathf.Clamp(_loudThresholdPercent, 1f, 99f);
        _normalVoiceDbfs = Mathf.Clamp(_normalVoiceDbfs, -80f, 0f);
        _shoutVoiceDbfs = Mathf.Clamp(_shoutVoiceDbfs, -80f, 0f);
        if (_shoutVoiceDbfs <= _normalVoiceDbfs)
        {
            _shoutVoiceDbfs = Mathf.Min(0f, _normalVoiceDbfs + 1f);
        }
    }
}
