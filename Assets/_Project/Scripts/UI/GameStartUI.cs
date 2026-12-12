using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ゲーム開始前の発話表示とひび割れ・破砕演出を制御する。</summary>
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

    [Header("開始UIの出現・発話リアクション")]
    [SerializeField, Min(0.01f)] private float _appearanceSeconds = 0.25f;
    [SerializeField, Min(0.01f)] private float _panelExitSeconds = 0.22f;
    [SerializeField, Range(0f, 1f)] private float _crackAlpha = 0.65f;
    [SerializeField, Range(0f, 0.3f)] private float _appearanceGhostAlpha = 0.13f;
    [SerializeField, Range(0f, 5f)] private float _appearanceGhostOffset = 3f;
    [SerializeField, Range(0f, 0.3f)] private float _promptSoftness = 0.12f;
    [SerializeField, Min(1f)] private float _indicatorSize = 1.25f;
    [SerializeField, Min(1f)] private float _indicatorSpacing = 1.25f;
    [SerializeField] private float _indicatorVerticalOffset = -38f;
    [SerializeField, Min(1f)] private float _reactionScale = 1.6f;
    [SerializeField, Min(0f)] private float _reactionAngle = 30f;
    [SerializeField, Min(0f)] private float _reactionSeconds = 0.7f;

    private static readonly int OutlineSoftnessId = Shader.PropertyToID("_OutlineSoftness");
    private readonly UiIconReaction _reaction = new();
    private readonly Dictionary<ulong, bool> _spokenByMember = new();
    private ulong?[] _slotMembers;
    private ulong _round;
    private bool _wasAwaiting;
    private float _appearanceStartedAt;
    private float _crackAppearedAt;
    private float _shatterStartedAt;
    private float _shatterUntil;
    private Sprite _shownCrack;
    private Color _promptColor;
    private Color _panelColor;
    private Color _frameColor;
    private Color _darkColor;
    private Outline _frameGhost;
    private Outline _crackGhost;
    private Material _originalPromptMaterial;
    private Material _appearanceMaterial;
    private float _originalSoftness;
    private float _lastSoftness = -1f;

    private void Awake()
    {
        _promptColor = _prompt != null ? _prompt.color : Color.white;
        _panelColor = _promptPanel != null ? _promptPanel.color : Color.white;
        _frameColor = _promptFrame != null ? _promptFrame.color : Color.white;
        _darkColor = _darkOverlay != null ? _darkOverlay.color : Color.clear;

        // 暗転の前面、中央のパネルと文字の背面へ配置する。Canvasの描画順は変更しない。
        if (_crackOverlay != null)
        {
            Transform crack = _crackOverlay.transform;
            if (_darkOverlay != null && crack.parent == _darkOverlay.transform.parent)
            {
                int index = _darkOverlay.transform.GetSiblingIndex();
                if (crack.GetSiblingIndex() > index) crack.SetSiblingIndex(index + 1);
                else crack.SetSiblingIndex(index);
            }
            else if (_promptPanel != null && crack.parent == _promptPanel.transform.parent)
            {
                int index = _promptPanel.transform.GetSiblingIndex();
                if (crack.GetSiblingIndex() > index) crack.SetSiblingIndex(index);
            }
            _crackOverlay.raycastTarget = false;
        }
        if (_promptPanel != null) _promptPanel.raycastTarget = false;
        if (_promptFrame != null) _promptFrame.raycastTarget = false;

        _voiceIndicators ??= System.Array.Empty<Image>();
        _slotMembers = new ulong?[_voiceIndicators.Length];
        foreach (Image indicator in _voiceIndicators)
        {
            if (indicator == null) continue;
            RectTransform rect = indicator.rectTransform;
            rect.sizeDelta *= Mathf.Max(1f, _indicatorSize);
            Vector2 position = rect.anchoredPosition;
            // 元の一列配置を保ち、拡大・揺動時の余白を確保する。
            rect.anchoredPosition = new Vector2(position.x * Mathf.Max(1f, _indicatorSpacing),
                position.y + _indicatorVerticalOffset);
            indicator.raycastTarget = false;
        }

        // 出現中だけ薄い輪郭の残像を使う。新規シェーダーや共有素材の変更は行わない。
        _frameGhost = CreateGhost(_promptFrame);
        _crackGhost = CreateGhost(_crackOverlay);
        if (_prompt != null)
        {
            _originalPromptMaterial = _prompt.fontSharedMaterial;
            if (_originalPromptMaterial != null && _originalPromptMaterial.HasProperty(OutlineSoftnessId))
            {
                _appearanceMaterial = new Material(_originalPromptMaterial);
                _originalSoftness = _appearanceMaterial.GetFloat(OutlineSoftnessId);
                _prompt.fontSharedMaterial = _appearanceMaterial;
            }
        }
        ResetPresentation();
    }

    private void Update()
    {
        if (_network == null)
            _network = FindAnyObjectByType<RunnerNetworkSync>();

        bool isConnected = _network != null && _network.isActiveAndEnabled && _network.IsConnected;
        if (!isConnected)
        {
            if (_wasAwaiting || _shatterUntil > 0f) ResetPresentation();
            _round = 0;
            return;
        }
        if (_round != _network.RoundId)
        {
            ResetPresentation();
            _round = _network.RoundId;
        }

        bool isAwaiting = _network.IsAwaitingStartVoice;
        bool isPlaying = _network.IsPlaying;
        float now = Time.unscaledTime;
        if (isAwaiting)
        {
            if (!_wasAwaiting)
            {
                ResetPresentation();
                _appearanceStartedAt = now;
            }
            _wasAwaiting = true;
            SetPanelVisible(true);
            if (_prompt != null) _prompt.text = "逃げろ！！";
            RefreshIndicators();

            int count = _network.StartVoiceCount;
            Sprite sprite = count switch
            {
                1 => _crack01,
                2 => _crack02,
                >= 3 => _crack03,
                _ => null
            };
            ShowOverlay(sprite);
            AnimateAppearance();
            _reaction.Tick(Time.unscaledDeltaTime);
            return;
        }

        if (_wasAwaiting && isPlaying)
        {
            _wasAwaiting = false;
            _shatterStartedAt = now;
            _shatterUntil = now + Mathf.Max(0.01f, _shatterDuration);
        }
        if (isPlaying && now < _shatterUntil)
        {
            // ゲームの進行を待たせず、最後の発話者も短い退場中に反応させる。
            float exitDuration = Mathf.Max(0.01f, Mathf.Min(_panelExitSeconds, _shatterDuration));
            float alpha = 1f - Mathf.SmoothStep(0f, 1f, (now - _shatterStartedAt) / exitDuration);
            SetPanelVisible(alpha > 0f);
            if (alpha > 0f)
            {
                RefreshIndicators();
                _reaction.Tick(Time.unscaledDeltaTime);
            }
            else _reaction.ResetAll();
            SetPanelOpacity(alpha);
            ShowOverlay(_shatter);
            AnimateShatter();
            SetAppearanceBlur(0f, 0f);
        }
        else if (_wasAwaiting || _shatterUntil > 0f)
        {
            ResetPresentation();
        }
    }

    private void RefreshIndicators()
    {
        var members = _network.JoinedMembers;
        // 開始確定後は残っている全員が条件を満たした状態。退出者の枠は引き継がない。
        bool completed = _network.IsPlaying && !_network.IsAwaitingStartVoice;
        for (int i = 0; i < _voiceIndicators.Length; i++)
        {
            Image indicator = _voiceIndicators[i];
            if (indicator == null) continue;
            if (i >= members.Count)
            {
                _reaction.Stop(indicator.rectTransform);
                _slotMembers[i] = null;
                SetVisible(indicator, false);
                continue;
            }

            var member = members[i];
            bool spoken = completed || _network.HasSpokenStartVoice(member.ClientId);
            bool known = _spokenByMember.TryGetValue(member.ClientId, out bool previous);
            if (_slotMembers[i] != member.ClientId || !spoken)
                _reaction.Stop(indicator.rectTransform);
            _slotMembers[i] = member.ClientId;
            SetVisible(indicator, true);
            indicator.color = spoken ? member.Color : new Color32(119, 119, 119, 255);
            // スロット移動や初回の同期済み表示を、新たな発話達成として扱わない。
            if (known && !previous && spoken)
                _reaction.Play(indicator.rectTransform, _reactionScale, _reactionAngle, _reactionSeconds);
            _spokenByMember[member.ClientId] = spoken;
        }
    }

    private void AnimateAppearance()
    {
        float duration = Mathf.Max(0.01f, _appearanceSeconds);
        float now = Time.unscaledTime;
        float panelAlpha = Mathf.SmoothStep(0f, 1f, (now - _appearanceStartedAt) / duration);
        float crackAlpha = _shownCrack != null
            ? Mathf.SmoothStep(0f, 1f, (now - _crackAppearedAt) / duration) : 0f;
        SetPanelOpacity(panelAlpha);
        if (_crackOverlay != null)
        {
            _crackOverlay.rectTransform.localScale = Vector3.one;
            _crackOverlay.color = new Color(1f, 1f, 1f, _crackAlpha * crackAlpha);
        }
        SetAppearanceBlur(1f - panelAlpha, _shownCrack != null ? 1f - crackAlpha : 0f);
    }

    private void AnimateShatter()
    {
        if (_crackOverlay == null) return;

        float t = Mathf.Clamp01(
            (Time.unscaledTime - _shatterStartedAt) / Mathf.Max(0.01f, _shatterDuration));
        float eased = 1f - (1f - t) * (1f - t);
        float x = Mathf.Lerp(_shatterStartScale.x, _shatterEndScale, eased);
        float y = Mathf.Lerp(_shatterStartScale.y, _shatterEndScale, eased);
        _crackOverlay.rectTransform.localScale = new Vector3(x, y, 1f);
        _crackOverlay.color = new Color(1f, 1f, 1f, _shatterAlpha * (1f - t));
    }

    private void SetPanelVisible(bool visible)
    {
        SetVisible(_progress, false);
        SetVisible(_prompt, visible);
        SetVisible(_darkOverlay, visible);
        SetVisible(_promptPanel, visible);
        SetVisible(_promptFrame, visible);
        if (!visible)
            foreach (Image indicator in _voiceIndicators) SetVisible(indicator, false);
    }

    private void SetPanelOpacity(float opacity)
    {
        SetOpacity(_prompt, _promptColor, opacity);
        SetOpacity(_darkOverlay, _darkColor, opacity);
        SetOpacity(_promptPanel, _panelColor, opacity);
        SetOpacity(_promptFrame, _frameColor, opacity);
        foreach (Image indicator in _voiceIndicators)
        {
            if (indicator == null || !indicator.gameObject.activeSelf) continue;
            Color color = indicator.color;
            color.a = opacity;
            indicator.color = color;
        }
    }

    private static void SetOpacity(Graphic graphic, Color baseColor, float opacity)
    {
        if (graphic == null) return;
        baseColor.a *= Mathf.Clamp01(opacity);
        graphic.color = baseColor;
    }

    private Outline CreateGhost(Image image)
    {
        if (image == null) return null;
        var ghost = image.gameObject.AddComponent<Outline>();
        ghost.useGraphicAlpha = true;
        ghost.effectColor = Color.clear;
        ghost.enabled = false;
        return ghost;
    }

    private void SetAppearanceBlur(float panelBlend, float crackBlend)
    {
        SetGhost(_frameGhost, panelBlend);
        SetGhost(_crackGhost, crackBlend);
        if (_appearanceMaterial == null) return;
        float softness = Mathf.Clamp01(_originalSoftness + _promptSoftness * Mathf.Clamp01(panelBlend));
        if (Mathf.Approximately(softness, _lastSoftness)) return;
        _appearanceMaterial.SetFloat(OutlineSoftnessId, softness);
        _lastSoftness = softness;
    }

    private void SetGhost(Outline ghost, float blend)
    {
        if (ghost == null) return;
        bool visible = blend > 0.01f && _appearanceGhostAlpha > 0f && _appearanceGhostOffset > 0f;
        if (ghost.enabled != visible) ghost.enabled = visible;
        if (!visible) return;
        ghost.effectDistance = Vector2.one * (_appearanceGhostOffset * blend);
        ghost.effectColor = new Color(1f, 1f, 1f, _appearanceGhostAlpha * blend);
    }

    private void ResetPresentation()
    {
        _reaction.ResetAll();
        _spokenByMember.Clear();
        if (_slotMembers != null) System.Array.Clear(_slotMembers, 0, _slotMembers.Length);
        _wasAwaiting = false;
        _appearanceStartedAt = _crackAppearedAt = 0f;
        _shatterStartedAt = _shatterUntil = 0f;
        SetPanelVisible(false);
        SetPanelOpacity(1f);
        ShowOverlay(null);
        if (_crackOverlay != null)
        {
            _crackOverlay.rectTransform.localScale = Vector3.one;
            _crackOverlay.color = Color.white;
        }
        SetAppearanceBlur(0f, 0f);
    }

    private void OnDisable()
    {
        if (_slotMembers != null) ResetPresentation();
        _round = 0;
    }

    private void OnDestroy()
    {
        if (_appearanceMaterial == null) return;
        if (_prompt != null && _prompt.fontSharedMaterial == _appearanceMaterial)
            _prompt.fontSharedMaterial = _originalPromptMaterial;
        Destroy(_appearanceMaterial);
    }

    private void ShowOverlay(Sprite sprite)
    {
        if (_crackOverlay == null) return;
        if (_shownCrack != sprite)
        {
            _shownCrack = sprite;
            _crackAppearedAt = Time.unscaledTime;
        }
        if (_crackOverlay.sprite != sprite) _crackOverlay.sprite = sprite;
        SetVisible(_crackOverlay, sprite != null);
    }

    private static void SetVisible(Graphic graphic, bool visible)
    {
        if (graphic != null && graphic.gameObject.activeSelf != visible)
            graphic.gameObject.SetActive(visible);
    }
}
