using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>自分の音声認識の稼働状態とリアルタイムのパッションを表示する。</summary>
public sealed class MicrophoneStatusView : MonoBehaviour
{
    [SerializeField] private Image _icon;
    [SerializeField] private Sprite _onSprite;
    [SerializeField] private Sprite _offSprite;
    [SerializeField] private RectTransform _fill;
    [SerializeField] private Image _passionFill;
    [SerializeField, Range(0f, 1f)] private float _fillMin;
    [SerializeField, Range(0f, 1f)] private float _fillMax = 1f;
    [SerializeField] private TMP_Text _value;
    private VoiceAbilityInput _voiceInput;
    private MicrophoneSource _microphone;

    private void Update()
    {
        if (_voiceInput == null) _voiceInput = FindAnyObjectByType<VoiceAbilityInput>();
        if (_microphone == null && _voiceInput != null) _microphone = _voiceInput.GetComponent<MicrophoneSource>();
        RefreshMicrophoneState();
    }

    private void RefreshMicrophoneState()
    {
        bool listening = _microphone != null && _microphone.isActiveAndEnabled && _microphone.IsCapturing;
        float level = listening && _voiceInput != null ? Mathf.Clamp01(_voiceInput.LivePassion) : 0f;
        if (_icon != null) _icon.sprite = listening ? _onSprite : _offSprite;
        if (_fill != null) _fill.anchorMax = new Vector2(level, 1f);
        if (_passionFill != null)
            _passionFill.fillAmount = level <= 0f ? 0f : level >= 1f ? 1f : Mathf.Lerp(_fillMin, _fillMax, level);
        if (_value != null) _value.text = listening ? $"{Mathf.RoundToInt(level * 100f)}%" : "OFF";
    }
}
