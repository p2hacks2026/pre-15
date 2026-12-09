using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>タイトル画面。オフライン開始とオンラインのルーム操作を接続する。</summary>
public class TitleScreen : MonoBehaviour
{
    [Tooltip("ゲームの流れ（空ならシーンから探す）")]
    [SerializeField] private GameFlow _gameFlow;
    [SerializeField] private GameObject _panel;
    [SerializeField] private Button _startButton;
    [SerializeField] private SettingsScreen _settingsScreen;
    [SerializeField] private Button _settingsButton;

    [SerializeField] private GameObject _onlineControls;
    [SerializeField] private Button _createButton;
    [SerializeField] private TMP_InputField _joinCodeInput;
    [SerializeField] private Button _joinButton;
    [SerializeField] private TMP_Text _statusText;

    private OnlineRoomUI _online;

    private void Start()
    {
        _online = FindAnyObjectByType<OnlineRoomUI>();
        if (_gameFlow == null) _gameFlow = FindAnyObjectByType<GameFlow>();
        if (_settingsScreen == null) _settingsScreen = FindAnyObjectByType<SettingsScreen>();

        bool isOnline = _online != null;
        if (_onlineControls != null) _onlineControls.SetActive(isOnline);
        if (_startButton != null) _startButton.gameObject.SetActive(!isOnline);
        if (_settingsButton != null)
        {
            _settingsButton.interactable = _settingsScreen != null;
            _settingsButton.onClick.AddListener(HandleSettings);
        }

        if (isOnline)
        {
            if (_createButton != null) _createButton.onClick.AddListener(HandleCreateRoom);
            if (_joinButton != null) _joinButton.onClick.AddListener(HandleJoinRoom);
            SetPanelActive(false); // 初回の表示も通信管理から受け取る。
            return;
        }

        if (_gameFlow == null)
        {
            Debug.LogWarning("[タイトル画面] シーンに GameFlow がありません。", this);
            SetPanelActive(false);
            return;
        }

        SetPanelActive(_gameFlow.CurrentState == GameState.BeforeStart);
        _gameFlow.Started += HandleStarted;
        if (_startButton != null) _startButton.onClick.AddListener(_gameFlow.StartGame);
    }

    private void OnDestroy()
    {
        if (_gameFlow != null)
        {
            _gameFlow.Started -= HandleStarted;
            if (_startButton != null) _startButton.onClick.RemoveListener(_gameFlow.StartGame);
        }
        if (_settingsButton != null) _settingsButton.onClick.RemoveListener(HandleSettings);
        if (_createButton != null) _createButton.onClick.RemoveListener(HandleCreateRoom);
        if (_joinButton != null) _joinButton.onClick.RemoveListener(HandleJoinRoom);
    }

    public void RefreshOnline(bool isVisible, bool canOperate, string status)
    {
        SetPanelActive(isVisible);
        if (_createButton != null) _createButton.interactable = canOperate;
        if (_joinButton != null) _joinButton.interactable = canOperate;
        if (_joinCodeInput != null) _joinCodeInput.interactable = canOperate;
        if (_settingsButton != null) _settingsButton.interactable = canOperate;
        if (_statusText != null) _statusText.text = status;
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
        else if (_settingsScreen != null) _settingsScreen.Open();
    }

    private void HandleStarted() => SetPanelActive(false);

    private void SetPanelActive(bool isActive)
    {
        if (_panel != null && _panel.activeSelf != isActive) _panel.SetActive(isActive);
    }
}
