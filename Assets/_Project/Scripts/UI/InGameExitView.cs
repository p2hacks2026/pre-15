using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ゲーム中の退出確認と、残ったプレイヤーへの退出通知を管理する。</summary>
[DisallowMultipleComponent]
public sealed class InGameExitView : MonoBehaviour
{
    [SerializeField] private Button _exitButton;
    [SerializeField] private GameObject _confirmation;
    [SerializeField] private TMP_Text _message;
    [SerializeField] private Button _cancelButton;
    [SerializeField] private Button _confirmButton;
    [SerializeField] private GameObject _notice;
    [SerializeField] private TMP_Text _noticeText;
    private OnlineRoomUI _online;
    private RunnerNetworkSync _network;
    private bool _confirming;
    private bool _leaving;
    private float _noticeUntil;
    private ulong _round;
    private readonly List<string> _departed = new();

    private void Awake()
    {
        if (_exitButton != null) _exitButton.onClick.AddListener(OpenConfirmation);
        if (_cancelButton != null) _cancelButton.onClick.AddListener(CloseConfirmation);
        if (_confirmButton != null) _confirmButton.onClick.AddListener(ConfirmExit);
        SetVisible(_exitButton != null ? _exitButton.gameObject : null, false);
        SetVisible(_confirmation, false);
        SetVisible(_notice, false);
    }

    private void Update()
    {
        if (_online == null) _online = FindAnyObjectByType<OnlineRoomUI>();
        if (_network == null)
        {
            _network = FindAnyObjectByType<RunnerNetworkSync>();
            if (_network != null) _network.PlayerDeparted += ShowDeparture;
        }
        bool playing = _network != null && _network.IsConnected && _network.CanAcceptVoiceInput;
        if (_network != null && _round != _network.RoundId)
        {
            _round = _network.RoundId;
            CloseConfirmation();
            ClearNotice();
        }
        bool available = playing && _online != null && _online.CanLeaveDuringGame && !_leaving;
        SetVisible(_exitButton != null ? _exitButton.gameObject : null, playing && !_confirming);
        if (_exitButton != null) _exitButton.interactable = available;
        if (!playing)
        {
            CloseConfirmation();
            ClearNotice();
            return;
        }
        if (_confirmButton != null) _confirmButton.interactable = available;
        if (_cancelButton != null) _cancelButton.interactable = !_leaving;
        if (Time.unscaledTime >= _noticeUntil) ClearNotice();
    }

    private void OpenConfirmation()
    {
        if (_online == null || !_online.CanLeaveDuringGame || _network == null || _leaving) return;
        _confirming = true;
        if (_message != null)
            _message.text = _network.IsHost
                ? "退出するとルームが終了し、全員がタイトル画面に戻ります。"
                : "退出するとタイトル画面に戻ります。";
        SetVisible(_confirmation, true);
        if (_cancelButton != null) _cancelButton.Select();
    }

    private void CloseConfirmation()
    {
        _confirming = false;
        SetVisible(_confirmation, false);
    }

    private async void ConfirmExit()
    {
        if (!_confirming || _online == null || !_online.CanLeaveDuringGame || _leaving) return;
        _leaving = true;
        if (_confirmButton != null) _confirmButton.interactable = false;
        if (_cancelButton != null) _cancelButton.interactable = false;
        try { await _online.LeaveRoomAsync(); }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[退出UI] " + ex.Message, this);
        }
        finally
        {
            if (this != null)
            {
                _leaving = false;
                CloseConfirmation();
                if (_online != null && _online.CanLeaveDuringGame && _noticeText != null)
                {
                    _departed.Clear();
                    _noticeText.text = "退出できませんでした。もう一度お試しください。";
                    _noticeUntil = Time.unscaledTime + 3f;
                    SetVisible(_notice, true);
                }
            }
        }
    }

    private void ShowDeparture(string playerName, int remainingCount)
    {
        if (!isActiveAndEnabled || _noticeText == null) return;
        if (Time.unscaledTime >= _noticeUntil) _departed.Clear();
        if (string.IsNullOrWhiteSpace(playerName)) playerName = "プレイヤー";
        _departed.Add(playerName);
        _noticeText.text = string.Join("、", _departed) + " が退出しました\n残り" + remainingCount + "人でゲームを継続します";
        _noticeUntil = Time.unscaledTime + 3f;
        SetVisible(_notice, true);
    }

    private void ClearNotice()
    {
        _departed.Clear();
        _noticeUntil = 0f;
        SetVisible(_notice, false);
    }

    private static void SetVisible(GameObject target, bool visible)
    {
        if (target != null && target.activeSelf != visible) target.SetActive(visible);
    }

    private void OnDisable()
    {
        if (_network != null) _network.PlayerDeparted -= ShowDeparture;
        _network = null;
        CloseConfirmation();
        ClearNotice();
    }

    private void OnDestroy()
    {
        if (_exitButton != null) _exitButton.onClick.RemoveListener(OpenConfirmation);
        if (_cancelButton != null) _cancelButton.onClick.RemoveListener(CloseConfirmation);
        if (_confirmButton != null) _confirmButton.onClick.RemoveListener(ConfirmExit);
        if (_network != null) _network.PlayerDeparted -= ShowDeparture;
    }
}
