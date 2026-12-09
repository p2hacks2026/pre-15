using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>結果を表示する。オンライン時の操作権限と再開は通信管理に任せる。</summary>
public class ResultScreen : MonoBehaviour
{
    [SerializeField] private GameFlow _gameFlow;
    [SerializeField] private GameObject _panel;
    [SerializeField] private Text _resultText;
    [SerializeField] private Button _restartButton;
    [SerializeField] private Button _titleButton;

    [SerializeField] private GameObject _offlineHint;
    [SerializeField] private GameObject _onlineControls;
    [SerializeField] private Button _leaveButton;
    [SerializeField] private TMP_Text _statusText;

    private OnlineRoomUI _online;

    private void Start()
    {
        SetPanelActive(false);
        _online = FindAnyObjectByType<OnlineRoomUI>();
        if (_gameFlow == null) _gameFlow = FindAnyObjectByType<GameFlow>();

        bool isOnline = _online != null;
        if (_offlineHint != null) _offlineHint.SetActive(!isOnline);
        if (_onlineControls != null) _onlineControls.SetActive(isOnline);

        if (_restartButton != null) _restartButton.onClick.AddListener(HandleRestart);
        if (_titleButton != null) _titleButton.onClick.AddListener(HandleReturnToTitle);
        if (_leaveButton != null) _leaveButton.onClick.AddListener(HandleLeave);
        if (isOnline) return;

        if (_gameFlow == null)
        {
            Debug.LogWarning("[結果画面] シーンに GameFlow がありません。", this);
            return;
        }
        _gameFlow.Finished += HandleFinished;
    }

    private void OnDestroy()
    {
        if (_gameFlow != null) _gameFlow.Finished -= HandleFinished;
        if (_restartButton != null) _restartButton.onClick.RemoveListener(HandleRestart);
        if (_titleButton != null) _titleButton.onClick.RemoveListener(HandleReturnToTitle);
        if (_leaveButton != null) _leaveButton.onClick.RemoveListener(HandleLeave);
    }

    public void RefreshOnline(bool isVisible, GameState state, bool isHost,
        bool canRestart, bool canLeave, string status)
    {
        SetPanelActive(isVisible);
        if (!isVisible) return;

        SetResult(state);
        if (_restartButton != null)
        {
            _restartButton.gameObject.SetActive(isHost);
            _restartButton.interactable = canRestart;
        }
        if (_titleButton != null)
        {
            _titleButton.gameObject.SetActive(isHost);
            _titleButton.interactable = canRestart;
        }
        if (_leaveButton != null) _leaveButton.interactable = canLeave;
        if (_statusText != null)
            _statusText.text = isHost ? status : "ホストの操作を待っています。\n" + status;
    }

    private void HandleRestart()
    {
        if (_online != null) _online.RestartGame();
        else if (_gameFlow != null) _gameFlow.Restart();
    }

    private void HandleReturnToTitle()
    {
        if (_online != null) _ = _online.ReturnToTitleAsync();
        else if (_gameFlow != null) _gameFlow.ReturnToTitle();
    }

    private void HandleLeave()
    {
        if (_online != null) _ = _online.LeaveRoomAsync();
    }

    private void HandleFinished(GameState result)
    {
        SetResult(result);
        SetPanelActive(true);
    }

    private void SetResult(GameState state)
    {
        if (_resultText != null) _resultText.text = state == GameState.Cleared ? "成功" : "失敗";
    }

    private void SetPanelActive(bool isActive)
    {
        if (_panel != null && _panel.activeSelf != isActive) _panel.SetActive(isActive);
    }
}
