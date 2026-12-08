using UnityEngine;

/// <summary>
/// 確認用の仮の表示（ビュー）。音声入力と能力の知らせを受けて Console に出し、
/// 画面のボタンで普通の声と大声の音量を測る。本番からは参照しない。
/// </summary>
public class VoiceAbilityTestLogger : MonoBehaviour
{
    private const float MeasureSeconds = 3f;

    [Tooltip("知らせを受ける音声入力（Player の VoiceAbilityInput）")]
    [SerializeField] private VoiceAbilityInput _voiceAbilityInput;

    [Tooltip("知らせを受ける能力の入口（Player の AbilityActivator）")]
    [SerializeField] private AbilityActivator _abilityActivator;

    private bool _isMeasuring;
    private bool _isMeasuringShout;
    private float _measureEndTime;
    private float _sumDbfs;
    private int _count;
    private float _measuredNormalDbfs = float.NaN;
    private float _measuredShoutDbfs = float.NaN;

    private void OnEnable()
    {
        if (_voiceAbilityInput == null || _abilityActivator == null)
        {
            Debug.LogWarning("[音声テスト] VoiceAbilityInput または AbilityActivator が設定されていません", this);
            return;
        }

        _voiceAbilityInput.Heard += OnHeard;
        _abilityActivator.Activated += OnActivated;
    }

    private void OnDisable()
    {
        if (_voiceAbilityInput != null)
        {
            _voiceAbilityInput.Heard -= OnHeard;
        }

        if (_abilityActivator != null)
        {
            _abilityActivator.Activated -= OnActivated;
        }
    }

    private void Update()
    {
        if (!_isMeasuring)
        {
            return;
        }

        float dbfs = _voiceAbilityInput.LiveDbfs;
        if (dbfs >= _voiceAbilityInput.VoiceThresholdDbfs)
        {
            _sumDbfs += dbfs;
            _count++;
        }

        if (Time.time < _measureEndTime)
        {
            return;
        }

        _isMeasuring = false;
        if (_count == 0)
        {
            Debug.LogWarning("[音声テスト] 声が拾えませんでした。もう一度測ってください");
            return;
        }

        float mean = _sumDbfs / _count;
        if (_isMeasuringShout)
        {
            _measuredShoutDbfs = mean;
        }
        else
        {
            _measuredNormalDbfs = mean;
        }

        Debug.Log($"[音声テスト] {(_isMeasuringShout ? "大声" : "普通の声")} = {mean:0.0} dBFS（設定に入れる値）");

        if (!float.IsNaN(_measuredNormalDbfs) && !float.IsNaN(_measuredShoutDbfs))
        {
            bool applied = _voiceAbilityInput.SetBaseline(_measuredNormalDbfs, _measuredShoutDbfs);
            Debug.Log(applied
                ? $"[音声テスト] 基準を差し替えました（実行中のみ）: 普通 {_measuredNormalDbfs:0.0} / 大声 {_measuredShoutDbfs:0.0}"
                : "[音声テスト] 大声が普通の声以下なので差し替えませんでした");
        }
    }

    private void OnGUI()
    {
        if (_voiceAbilityInput == null)
        {
            return;
        }

        GUILayout.BeginArea(new Rect(10, 10, 320, 200), GUI.skin.box);
        GUILayout.Label($"認識: {(_voiceAbilityInput.IsRecognizerReady ? "準備完了" : "準備中または停止")}");
        GUILayout.Label($"声の大きさ: {_voiceAbilityInput.LiveDbfs:0.0} dBFS（声とみなす {_voiceAbilityInput.VoiceThresholdDbfs:0.0}）");
        GUILayout.Label($"基準: 普通 {_voiceAbilityInput.NormalDbfs:0.0} / 大声 {_voiceAbilityInput.ShoutDbfs:0.0}");
        GUI.enabled = !_isMeasuring;
        if (GUILayout.Button("普通の声を測る（3秒）"))
        {
            BeginMeasure(false);
        }

        if (GUILayout.Button("大声を測る（3秒）"))
        {
            BeginMeasure(true);
        }

        GUI.enabled = true;
        GUILayout.EndArea();
    }

    private void BeginMeasure(bool isShout)
    {
        _isMeasuring = true;
        _isMeasuringShout = isShout;
        _measureEndTime = Time.time + MeasureSeconds;
        _sumDbfs = 0f;
        _count = 0;
    }

    private void OnHeard(VoiceHeard heard)
    {
        Debug.Log($"[音声] 聞き取り: 「{heard.Text}」 / 声量 {heard.Dbfs:0.0} dBFS / パッション {heard.Passion * 100f:0}% / 発話終了から {heard.DelaySeconds:0.00}秒 / {(heard.Activated ? "発動" : "発動せず")}");
    }

    private void OnActivated(AbilityActivation activation)
    {
        Debug.Log($"[能力] 発動: {activation.Keyword} / 能力 {activation.Ability} / パッション {activation.Passion * 100f:0}% / 効果量 {activation.EffectAmount:0.00}");
    }
}
