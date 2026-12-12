using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>タイトル画面とオンラインのルーム操作を接続する。</summary>
public class TitleScreen : MonoBehaviour
{
    [SerializeField] private GameObject _panel;
    [SerializeField] private Button _settingsButton;

    [SerializeField] private GameObject _onlineControls;
    [SerializeField] private Button _createButton;
    [SerializeField] private TMP_InputField _joinCodeInput;
    [SerializeField] private Button _joinButton;
    [SerializeField] private TMP_Text _statusText;

    [SerializeField] private GameObject _joinPanel;
    [SerializeField] private Button _openJoinButton;
    [SerializeField] private Button _closeJoinButton;
    private bool _isJoinOpen;
    private bool _hasSelectedMenu;
    private OnlineRoomUI _online;

    private void Start()
    {
        _online = FindAnyObjectByType<OnlineRoomUI>();
        if (_onlineControls != null) _onlineControls.SetActive(_online != null);
        SetPanelActive(false); // 初回の表示も通信管理から受け取る。

        if (_online == null)
        {
            Debug.LogWarning("[タイトル画面] シーンに OnlineRoomUI がありません。", this);
            return;
        }

        if (_settingsButton != null) _settingsButton.onClick.AddListener(HandleSettings);
        if (_createButton != null) _createButton.onClick.AddListener(HandleCreateRoom);
        if (_joinButton != null) _joinButton.onClick.AddListener(HandleJoinRoom);
        if (_openJoinButton != null) _openJoinButton.onClick.AddListener(OpenJoin);
        if (_closeJoinButton != null) _closeJoinButton.onClick.AddListener(CloseJoin);
        CloseJoin();
    }

    private void OnDestroy()
    {
        if (_settingsButton != null) _settingsButton.onClick.RemoveListener(HandleSettings);
        if (_createButton != null) _createButton.onClick.RemoveListener(HandleCreateRoom);
        if (_joinButton != null) _joinButton.onClick.RemoveListener(HandleJoinRoom);
        if (_openJoinButton != null) _openJoinButton.onClick.RemoveListener(OpenJoin);
        if (_closeJoinButton != null) _closeJoinButton.onClick.RemoveListener(CloseJoin);
    }

    public void RefreshOnline(bool isVisible, bool canOperate, string status)
    {
        SetPanelActive(isVisible);
        if (_createButton != null) _createButton.interactable = canOperate;
        if (_joinButton != null) _joinButton.interactable = canOperate;
        if (_joinCodeInput != null) _joinCodeInput.interactable = canOperate;
        if (_settingsButton != null) _settingsButton.interactable = canOperate;
        if (_openJoinButton != null) _openJoinButton.interactable = canOperate;
        if (_closeJoinButton != null) _closeJoinButton.interactable = canOperate;
        if (_statusText != null) _statusText.text = status == "待機中" || status == "未接続" ? "" : status;
        if (!isVisible) _hasSelectedMenu = false;
        else if (canOperate && !_hasSelectedMenu && !_isJoinOpen && _createButton != null)
        {
            _hasSelectedMenu = true;
            _createButton.Select();
        }
    }

    private void HandleCreateRoom()
    {
        if (_online != null) _ = _online.CreateRoomAsync();
    }

    private void HandleJoinRoom()
    {
        if (_online != null) _ = _online.JoinRoomAsync(_joinCodeInput != null ? _joinCodeInput.text : "");
    }

    private void HandleSettings()
    {
        if (_online != null) _online.OpenSettings();
    }

    private void OpenJoin() => SetJoinVisible(true);
    private void CloseJoin()
    {
        SetJoinVisible(false);
        if (_panel != null && _panel.activeInHierarchy && _openJoinButton != null && _openJoinButton.interactable)
            _openJoinButton.Select();
    }

    private void SetJoinVisible(bool visible)
    {
        if (_joinPanel == null) return;
        _isJoinOpen = visible;
        _joinPanel.SetActive(visible);
        if (_joinCodeInput != null) _joinCodeInput.gameObject.SetActive(visible);
        if (_joinButton != null) _joinButton.gameObject.SetActive(visible);
        if (_createButton != null) _createButton.gameObject.SetActive(!visible);
        if (_settingsButton != null) _settingsButton.gameObject.SetActive(!visible);
        if (_openJoinButton != null) _openJoinButton.gameObject.SetActive(!visible);
        if (visible && _joinCodeInput != null) _joinCodeInput.Select();
    }

    private void SetPanelActive(bool isActive)
    {
        if (!isActive && _isJoinOpen) CloseJoin();
        if (_panel != null && _panel.activeSelf != isActive) _panel.SetActive(isActive);
    }
}
