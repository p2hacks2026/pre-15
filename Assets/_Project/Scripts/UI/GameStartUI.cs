using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ゲーム開始時のひび割れ演出を制御する。</summary>
public sealed class GameStartUI : MonoBehaviour
{
    [SerializeField] private RunnerNetworkSync _network;
    [SerializeField] private TMP_Text _prompt;
    [SerializeField] private TMP_Text _progress;

    [SerializeField] private Image _darkOverlay;
    [SerializeField] private Image _promptPanel;
    [SerializeField] private Image _promptFrame;
    [SerializeField] private Image[] _voiceIndicators = new Image[4];

    [SerializeField] private Image _crackOverlay;
    [SerializeField] private Sprite _crack01;
    [SerializeField] private Sprite _crack02;
    [SerializeField] private Sprite _crack03;
    [SerializeField] private Sprite _shatter;

    [SerializeField] private float _shatterDuration = 0.5f;

    [SerializeField]
    private Vector2 _shatterStartScale =
        new Vector2(1.12f, 1.2f);

    [SerializeField] private float _shatterEndScale = 2.5f;

    [SerializeField, Range(0f, 1f)]
    private float _shatterAlpha = 0.7f;

    private bool _wasAwaiting;
    private float _shatterUntil;

    private void Update()
    {
        if (_network == null)
            _network = FindAnyObjectByType<RunnerNetworkSync>();

        bool isConnected = _network != null && _network.IsConnected;
        bool isAwaiting = isConnected && _network.IsAwaitingStartVoice;
        bool isPlaying = isConnected && _network.IsPlaying;

        SetVisible(_progress, false);
        SetVisible(_prompt, isAwaiting);
        SetVisible(_darkOverlay, isAwaiting);
        SetVisible(_promptPanel, isAwaiting);
        SetVisible(_promptFrame, isAwaiting);

        var members = isAwaiting ? _network.JoinedMembers : null;

        for (int i = 0; i < _voiceIndicators.Length; i++)
        {
            Image indicator = _voiceIndicators[i];

            bool visible = isAwaiting && i < members.Count;

            SetVisible(indicator, visible);

            if (!visible || indicator == null)
                continue;

            var member = members[i];

            indicator.color = _network.HasSpokenStartVoice(member.ClientId)
                ? member.Color
                : new Color32(119, 119, 119, 255);
        }

        if (isAwaiting)
        {
            _shatterUntil = 0f;

            if (_prompt != null)
                _prompt.text = "逃げろ！！";

            int count = _network.StartVoiceCount;

            Sprite sprite = count switch
            {
                1 => _crack01,
                2 => _crack02,
                >= 3 => _crack03,
                _ => null
            };

            ShowOverlay(sprite);
            ResetOverlay();
        }
        else
        {
            if (_wasAwaiting && isPlaying)
                _shatterUntil = Time.unscaledTime + _shatterDuration;

            if (isPlaying && Time.unscaledTime < _shatterUntil)
            {
                ShowOverlay(_shatter);
                AnimateShatter();
            }
            else
            {
                ShowOverlay(null);
                ResetOverlay();
            }
        }

        _wasAwaiting = isAwaiting;
    }

    private void AnimateShatter()
    {
        if (_crackOverlay == null) return;

        float t = Mathf.Clamp01(
            1f - (_shatterUntil - Time.unscaledTime)
            / Mathf.Max(0.001f, _shatterDuration)
        );

        float x = Mathf.Lerp(
            _shatterStartScale.x, _shatterEndScale, t);

        float y = Mathf.Lerp(
            _shatterStartScale.y, _shatterEndScale, t);

        _crackOverlay.rectTransform.localScale =
            new Vector3(x, y, 1f);

        _crackOverlay.color =
            new Color(1f, 1f, 1f, _shatterAlpha * (1f - t));
    }

    private void ResetOverlay()
    {
        if (_crackOverlay == null) return;

        _crackOverlay.rectTransform.localScale = Vector3.one;
        _crackOverlay.color = Color.white;
    }

    private void ShowOverlay(Sprite sprite)
    {
        if (_crackOverlay == null) return;

        _crackOverlay.sprite = sprite;
        _crackOverlay.gameObject.SetActive(sprite != null);
    }

    private static void SetVisible(Graphic graphic, bool visible)
    {
        if (graphic != null && graphic.gameObject.activeSelf != visible)
            graphic.gameObject.SetActive(visible);
    }
}