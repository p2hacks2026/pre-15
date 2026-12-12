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
    [SerializeField] private GameObject _rulePanel;
    [SerializeField] private Button _openRulesButton;
    [SerializeField] private Button _closeRulesButton;
    [SerializeField] private Button _modeButton;
    [SerializeField] private Button _difficultyButton;
    [SerializeField] private Button _callModeButton;
    [SerializeField] private Slider _sectionSlider;
    [SerializeField] private TMP_Text _sectionText;
    [SerializeField] private TMP_Text _ruleStatus;
    [SerializeField] private CharacterPreviewView _characterPreview;
    [SerializeField] private TMP_Text[] _memberRoleTexts;
    [SerializeField] private GameObject _personalPanel;
    [SerializeField] private GameObject _registrationPanel;
    [SerializeField] private GameObject _calibrationPanel;
    [SerializeField] private Button _openPersonalButton;
    [SerializeField] private Button _closePersonalButton;
    [SerializeField] private Button _previousRunMotionButton;
    [SerializeField] private Button _nextRunMotionButton;
    [SerializeField] private TMP_Text _runMotionLabel;
    private int _shownRunMotion;
    private bool _canEditRunMotion;
    private bool _personalOpen;
    private GameRuleSettings _shownRules = GameRuleSettings.CreateDefault();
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
        if (_openRulesButton != null) _openRulesButton.onClick.AddListener(OpenRules);
        if (_closeRulesButton != null) _closeRulesButton.onClick.AddListener(CloseRules);
        if (_modeButton != null) _modeButton.onClick.AddListener(ChangeMode);
        if (_difficultyButton != null) _difficultyButton.onClick.AddListener(ChangeDifficulty);
        if (_callModeButton != null) _callModeButton.onClick.AddListener(ChangeCallMode);
        if (_sectionSlider != null) _sectionSlider.onValueChanged.AddListener(ChangeSectionCount);
        if (_openPersonalButton != null) _openPersonalButton.onClick.AddListener(OpenPersonal);
        if (_closePersonalButton != null) _closePersonalButton.onClick.AddListener(ClosePersonal);
        if (_previousRunMotionButton != null) _previousRunMotionButton.onClick.AddListener(SelectPreviousRunMotion);
        if (_nextRunMotionButton != null) _nextRunMotionButton.onClick.AddListener(SelectNextRunMotion);
        CloseRules();
        ClosePersonal();
    }

    private void OnDestroy()
    {
        if (_copyButton != null) _copyButton.onClick.RemoveListener(CopyRoomCode);
        if (_startButton != null) _startButton.onClick.RemoveListener(HandleStart);
        if (_leaveButton != null) _leaveButton.onClick.RemoveListener(HandleLeave);
        if (_registerNameButton != null) _registerNameButton.onClick.RemoveListener(HandleRegisterName);
        if (_openRulesButton != null) _openRulesButton.onClick.RemoveListener(OpenRules);
        if (_closeRulesButton != null) _closeRulesButton.onClick.RemoveListener(CloseRules);
        if (_modeButton != null) _modeButton.onClick.RemoveListener(ChangeMode);
        if (_difficultyButton != null) _difficultyButton.onClick.RemoveListener(ChangeDifficulty);
        if (_callModeButton != null) _callModeButton.onClick.RemoveListener(ChangeCallMode);
        if (_sectionSlider != null) _sectionSlider.onValueChanged.RemoveListener(ChangeSectionCount);
        if (_openPersonalButton != null) _openPersonalButton.onClick.RemoveListener(OpenPersonal);
        if (_closePersonalButton != null) _closePersonalButton.onClick.RemoveListener(ClosePersonal);
        if (_previousRunMotionButton != null) _previousRunMotionButton.onClick.RemoveListener(SelectPreviousRunMotion);
        if (_nextRunMotionButton != null) _nextRunMotionButton.onClick.RemoveListener(SelectNextRunMotion);
    }

    public void SetVisible(bool isVisible)
    {
        if (_panel != null && _panel.activeSelf != isVisible) _panel.SetActive(isVisible);
        if (!isVisible) { _displayedClientId = null; _displayedName = null; CloseRules(); ClosePersonal(); }
    }

    public void Refresh(string roomCode, int maxPlayers,
        IReadOnlyList<RunnerSyncSnapshot.Member> members, ulong localClientId,
        bool isHost, bool canStart, bool canLeave, string status)
    {
        _roomCode = roomCode ?? string.Empty;
        bool styled = _memberRoleTexts != null && _memberRoleTexts.Length > 0;
        if (_roomCodeText != null)
            _roomCodeText.text = (styled ? "" : "参加コード: ") + (string.IsNullOrEmpty(_roomCode) ? "取得中" : _roomCode);
        if (_countText != null) _countText.text = (styled ? "" : "参加人数 ") + $"{members.Count} / {maxPlayers}";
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
            if (_characterPreview != null)
                _characterPreview.SetMember(i, occupied ? members[i].Color : Color.white, occupied);
            if (_memberTexts[i] != null)
            {
                _memberTexts[i].gameObject.SetActive(i < maxPlayers);
                if (occupied)
                {
                    var member = members[i];
                    string role = member.ClientId == NetworkManager.ServerClientId ? " (ホスト)" : "";
                    if (member.ClientId == localClientId) role += " (自分)";
                    _memberTexts[i].text = _memberRoleTexts != null && i < _memberRoleTexts.Length
                        ? member.PlayerName.ToString() : $"{member.PlayerName} / {member.CallWord}{role}";
                }
                else _memberTexts[i].text = "参加待ち";
            }
            if (_memberRoleTexts != null && i < _memberRoleTexts.Length && _memberRoleTexts[i] != null)
            {
                var label = _memberRoleTexts[i];
                label.gameObject.SetActive(i < maxPlayers && occupied);
                if (occupied)
                {
                    var member = members[i];
                    string role = member.CallWord.ToString();
                    if (member.ClientId == NetworkManager.ServerClientId) role += "  HOST";
                    if (member.ClientId == localClientId) role += "  自分";
                    label.text = role;
                }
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

    public void RefreshRunMotion(int index, bool canEdit)
    {
        _shownRunMotion = Mathf.Clamp(index, 0, UserSettingsStore.RunMotionCount - 1);
        _canEditRunMotion = canEdit;
        if (_runMotionLabel != null)
            _runMotionLabel.text = $"モーション {_shownRunMotion + 1} / {UserSettingsStore.RunMotionCount}";
        if (_previousRunMotionButton != null) _previousRunMotionButton.interactable = canEdit;
        if (_nextRunMotionButton != null) _nextRunMotionButton.interactable = canEdit;
    }

    private void SelectPreviousRunMotion() => ChangeRunMotion(-1);
    private void SelectNextRunMotion() => ChangeRunMotion(1);

    private void ChangeRunMotion(int direction)
    {
        if (!_canEditRunMotion || _online == null) return;
        int count = UserSettingsStore.RunMotionCount;
        int next = (_shownRunMotion + direction + count) % count;
        _online.TryUpdateRunMotion(next);
        _online.RefreshRunMotion();
    }

    public void RefreshRuleSettings(GameRuleSettings settings, bool canEdit)
    {
        _shownRules = settings;
        bool isRandom = settings.Mode == GameMode.Random;
        SetRuleButton(_modeButton, isRandom ? "モード：ランダム" : "モード：エンドレス", canEdit);
        string difficulty = settings.Difficulty == GameDifficulty.Easy ? "簡単" :
            settings.Difficulty == GameDifficulty.Normal ? "普通" : "難しい";
        SetRuleButton(_difficultyButton, "難易度：" + difficulty, canEdit && isRandom);
        SetRuleButton(_callModeButton, "呼びかけ：" + (settings.CallMode == LeaderCallMode.ColorAndName ? "色・名前の両方" : "名前のみ"), canEdit);
        if (_sectionText != null) _sectionText.text = $"区間数：{settings.SectionCount}";
        if (_sectionSlider != null)
        {
            _sectionSlider.SetValueWithoutNotify(settings.SectionCount);
            _sectionSlider.interactable = canEdit && isRandom;
        }
        if (_ruleStatus != null) _ruleStatus.text = !isRandom ? "エンドレスは未実装のため開始できません。" :
            canEdit ? "ホストが設定を変更できます。" : "設定は読み取り専用です。";
    }

    private static void SetRuleButton(Button button, string text, bool interactable)
    {
        if (button == null) return;
        button.interactable = interactable;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null) label.text = text;
    }

    private void OpenRules()
    {
        if (_rulePanel == null) return;
        ClosePersonal();
        BringModalToFront(_rulePanel);
        _rulePanel.SetActive(true);
        UpdateModalInput();
        Focus(_closeRulesButton);
    }

    private void CloseRules()
    {
        bool wasOpen = _rulePanel != null && _rulePanel.activeSelf;
        if (_rulePanel != null) _rulePanel.SetActive(false);
        UpdateModalInput();
        if (wasOpen && !_personalOpen) Focus(_openRulesButton);
    }

    private void OpenPersonal()
    {
        if (_personalPanel == null) return;
        CloseRules();
        SetPersonalVisible(true);
        Focus(_closePersonalButton);
    }

    private void ClosePersonal()
    {
        bool wasOpen = _personalOpen;
        SetPersonalVisible(false);
        if (wasOpen && (_rulePanel == null || !_rulePanel.activeSelf)) Focus(_openPersonalButton);
    }

    private void SetPersonalVisible(bool visible)
    {
        _personalOpen = visible && _personalPanel != null;
        if (_personalPanel != null)
        {
            var group = _personalPanel.GetComponent<CanvasGroup>();
            if (group != null)
            {
                // 声量調整のStart/OnEnableは従来通りロビーで実行する。
                // 同じカードに入ったプレイヤー設定の全要素を親CanvasGroupで一括制御する。
                if (_personalOpen) BringModalToFront(_personalPanel);
                group.alpha = _personalOpen ? 1f : 0f;
                group.interactable = _personalOpen;
                group.blocksRaycasts = _personalOpen;
                if (!_personalPanel.activeSelf) _personalPanel.SetActive(true);
            }
            else
            {
                // 再生成前の検証シーンとの互換性。新しいUIは必ず親CanvasGroupを使う。
                _personalPanel.SetActive(_personalOpen);
                if (_registrationPanel != null) _registrationPanel.SetActive(_personalOpen);
                if (_calibrationPanel != null)
                {
                    var calibrationGroup = _calibrationPanel.GetComponent<CanvasGroup>();
                    if (calibrationGroup != null)
                    {
                        calibrationGroup.alpha = _personalOpen ? 1f : 0f;
                        calibrationGroup.interactable = _personalOpen;
                        calibrationGroup.blocksRaycasts = _personalOpen;
                    }
                    else _calibrationPanel.SetActive(_personalOpen);
                }
            }
        }
        // CanvasGroupで隠す場合はOnDisableが呼ばれないため、測定の中断を明示する。
        VoiceCalibrationPanel calibration = _calibrationPanel != null
            ? _calibrationPanel.GetComponent<VoiceCalibrationPanel>()
            : (_personalPanel != null ? _personalPanel.GetComponentInChildren<VoiceCalibrationPanel>(true) : null);
        if (calibration != null) calibration.SetPanelVisible(_personalOpen);
        UpdateModalInput();
    }

    private static void BringModalToFront(GameObject modal)
    {
        // Overlay Canvasでは同じCanvas内のHierarchy順が描画順になる。
        // Play中ならPrefabインスタンスの既存子要素も並べ替えられる。
        modal.transform.SetAsLastSibling();
        var scrim = modal.transform.Find("ModalScrim") ?? modal.transform.Find("UI206ModalScrim");
        var card = modal.transform.Find("Card");
        if (scrim != null) scrim.SetAsFirstSibling();
        if (card != null) card.SetSiblingIndex(scrim != null ? 1 : 0);
    }

    private void UpdateModalInput()
    {
        bool enabled = !_personalOpen && (_rulePanel == null || !_rulePanel.activeSelf);
        SetButtonInput(_copyButton, enabled);
        SetButtonInput(_leaveButton, enabled);
        SetButtonInput(_startButton, enabled);
        SetButtonInput(_openRulesButton, enabled);
        SetButtonInput(_openPersonalButton, enabled);
    }

    private static void SetButtonInput(Button button, bool enabled)
    {
        if (button == null) return;
        var group = button.GetComponent<CanvasGroup>();
        if (group == null) return;
        // Refreshが更新するホスト権限・通信状態によるinteractableは上書きしない。
        group.interactable = enabled;
        group.blocksRaycasts = enabled;
    }

    private static void Focus(Button button)
    {
        if (button != null && button.isActiveAndEnabled && button.IsInteractable()) button.Select();
    }

    private void ChangeMode() => SubmitRules(new GameRuleSettings(
        _shownRules.Mode == GameMode.Random ? GameMode.Endless : GameMode.Random,
        _shownRules.SectionCount, _shownRules.Difficulty, _shownRules.CallMode));
    private void ChangeDifficulty() => SubmitRules(new GameRuleSettings(_shownRules.Mode, _shownRules.SectionCount,
        (GameDifficulty)(((int)_shownRules.Difficulty + 1) % 3), _shownRules.CallMode));
    private void ChangeCallMode() => SubmitRules(new GameRuleSettings(_shownRules.Mode, _shownRules.SectionCount,
        _shownRules.Difficulty, _shownRules.CallMode == LeaderCallMode.ColorAndName ? LeaderCallMode.NameOnly : LeaderCallMode.ColorAndName));
    private void ChangeSectionCount(float value) => SubmitRules(new GameRuleSettings(_shownRules.Mode,
        Mathf.RoundToInt(value), _shownRules.Difficulty, _shownRules.CallMode));
    private void SubmitRules(GameRuleSettings settings)
    {
        if (_online == null) return;
        _online.TryUpdateRuleSettings(settings);
        _online.RefreshRuleSettings();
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
