using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>参加情報を表示するビュー。名前や担当色の割り当ては行わない。</summary>
public sealed class RoomWaitingScreen : MonoBehaviour
{
    [SerializeField] private GameObject _panel;
    [SerializeField] private TMP_Text _roomCodeText;
    [SerializeField] private TMP_Text _countText;
    [SerializeField] private TMP_Text _statusText;
    [SerializeField] private TMP_Text[] _memberTexts;
    [SerializeField] private Image[] _memberColors;
    [SerializeField] private Button _copyButton;
    [SerializeField] private Button _startButton;
    [SerializeField] private Button _leaveButton;

    [SerializeField] private TMP_InputField _playerNameInput;
    [SerializeField] private Button _registerNameButton;
    [SerializeField] private TMP_Text _playerNameStatus;
    private ulong? _displayedClientId;
    private string _displayedName;

    private OnlineRoomUI _online;
    private string _roomCode = string.Empty;

    private void Start()
    {
        _online = FindAnyObjectByType<OnlineRoomUI>();
        SetVisible(false);
        if (_copyButton != null) _copyButton.onClick.AddListener(CopyRoomCode);
        if (_startButton != null) _startButton.onClick.AddListener(HandleStart);
        if (_leaveButton != null) _leaveButton.onClick.AddListener(HandleLeave);
        if (_registerNameButton != null) _registerNameButton.onClick.AddListener(HandleRegisterName);
        if (_playerNameInput != null) _playerNameInput.characterLimit = SpeechVocabularyRegistry.MaxPlayerNameLength;
    }

    private void OnDestroy()
    {
        if (_copyButton != null) _copyButton.onClick.RemoveListener(CopyRoomCode);
        if (_startButton != null) _startButton.onClick.RemoveListener(HandleStart);
        if (_leaveButton != null) _leaveButton.onClick.RemoveListener(HandleLeave);
        if (_registerNameButton != null) _registerNameButton.onClick.RemoveListener(HandleRegisterName);
    }

    public void SetVisible(bool isVisible)
    {
        if (_panel != null && _panel.activeSelf != isVisible) _panel.SetActive(isVisible);
        if (!isVisible) { _displayedClientId = null; _displayedName = null; }
    }

    public void Refresh(string roomCode, int maxPlayers,
        IReadOnlyList<RunnerSyncSnapshot.Member> members, ulong localClientId,
        bool isHost, bool canStart, bool canLeave, string status)
    {
        _roomCode = roomCode ?? string.Empty;
        if (_roomCodeText != null)
            _roomCodeText.text = "参加コード: " + (string.IsNullOrEmpty(_roomCode) ? "取得中" : _roomCode);
        if (_countText != null) _countText.text = $"参加人数 {members.Count} / {maxPlayers}";
        if (_statusText != null)
            _statusText.text = isHost || members.Count == 0 ? status : "ホストの開始を待っています。\n" + status;

        if (_copyButton != null) _copyButton.interactable = !string.IsNullOrEmpty(_roomCode);
        if (_startButton != null)
        {
            _startButton.gameObject.SetActive(isHost);
            _startButton.interactable = canStart;
        }
        if (_leaveButton != null) _leaveButton.interactable = canLeave;

        for (int i = 0; _memberTexts != null && i < _memberTexts.Length; i++)
        {
            bool occupied = i < members.Count;
            if (_memberTexts[i] != null)
            {
                _memberTexts[i].gameObject.SetActive(i < maxPlayers);
                if (occupied)
                {
                    var member = members[i];
                    string role = member.ClientId == NetworkManager.ServerClientId ? " (ホスト)" : "";
                    if (member.ClientId == localClientId) role += " (自分)";
                    _memberTexts[i].text = $"{member.PlayerName} / {member.CallWord}{role}";
                }
                else _memberTexts[i].text = "参加待ち";
            }
            if (_memberColors != null && i < _memberColors.Length && _memberColors[i] != null)
            {
                _memberColors[i].gameObject.SetActive(i < maxPlayers);
                _memberColors[i].color = occupied ? members[i].Color : Color.gray;
            }
        }
    }

    public void RefreshPlayerName(ulong clientId, IReadOnlyList<RunnerSyncSnapshot.Member> members,
        bool canEdit, string error)
    {
        string registered = "";
        foreach (var member in members)
            if (member.ClientId == clientId && SpeechVocabularyRegistry.IsPlayerName(member.PlayerName.ToString()))
                registered = member.PlayerName.ToString();
        if (_playerNameInput != null)
        {
            if (_displayedClientId != clientId || _displayedName != registered)
                _playerNameInput.SetTextWithoutNotify(registered);
            _playerNameInput.interactable = canEdit;
        }
        _displayedClientId = clientId;
        _displayedName = registered;
        if (_registerNameButton != null) _registerNameButton.interactable = canEdit;
        if (_playerNameStatus != null)
            _playerNameStatus.text = !string.IsNullOrEmpty(error) ? error :
                registered.Length == 0 ? "ひらがな1～4文字で名前を登録してください。" : "登録済み: " + registered;
    }

    private void HandleRegisterName()
    {
        if (_online != null && _playerNameInput != null)
            _ = _online.RegisterPlayerNameAsync(_playerNameInput.text);
    }

    private void CopyRoomCode()
    {
        if (!string.IsNullOrEmpty(_roomCode)) GUIUtility.systemCopyBuffer = _roomCode;
    }

    private void HandleStart()
    {
        if (_online != null) _ = _online.StartGameAsync();
    }

    private void HandleLeave()
    {
        if (_online != null) _ = _online.LeaveRoomAsync();
    }
}
