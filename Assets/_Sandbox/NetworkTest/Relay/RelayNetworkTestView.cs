using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(RelaySessionController), typeof(NetworkManager))]
public sealed class RelayNetworkTestView : MonoBehaviour
{
    private const float PlayerListTop = 102f;
    private const float PlayerListHeight = 24f * RelaySessionController.MaxPlayers + 20f;

    private readonly List<NetworkObject> _players = new List<NetworkObject>(RelaySessionController.MaxPlayers);
    private readonly StringBuilder _playerRows = new StringBuilder();
    private RelaySessionController _session;
    private NetworkManager _networkManager;
    private GameObject _canvasRoot;
    private Font _font;
    private Font _runtimeFont;
    private UnityEngine.UI.Text _status;
    private UnityEngine.UI.Text _joinCode;
    private UnityEngine.UI.Text _playerList;
    private UnityEngine.UI.InputField _codeInput;
    private UnityEngine.UI.Button _createButton;
    private UnityEngine.UI.Button _joinButton;
    private UnityEngine.UI.Button _leaveButton;
    private UnityEngine.UI.Button _copyButton;

    private void Awake()
    {
        _session = GetComponent<RelaySessionController>();
        _networkManager = GetComponent<NetworkManager>();
        _runtimeFont = Font.CreateDynamicFontFromOSFont(new[] { "Meiryo", "Yu Gothic UI" }, 20);
        _font = _runtimeFont != null ? _runtimeFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        _canvasRoot = new GameObject("RelayNetworkTestDisplay", typeof(RectTransform), typeof(Canvas),
            typeof(UnityEngine.UI.CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
        _canvasRoot.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = _canvasRoot.GetComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(960f, 540f);
        scaler.screenMatchMode = UnityEngine.UI.CanvasScaler.ScreenMatchMode.Expand;

        var panel = CreateRect(_canvasRoot.transform, "Panel", new Rect(12f, 12f, 856f, PlayerListTop + PlayerListHeight + 10f));
        var background = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
        background.color = new Color(0.06f, 0.08f, 0.12f, 0.95f);
        background.raycastTarget = false;

        _status = CreateLabel(panel, "Status", new Rect(12f, 10f, 832f, 44f), 19);
        _codeInput = CreateCodeInput(panel);
        _createButton = CreateButton(panel, "CreateRoom", "作成", new Rect(236f, 56f, 92f, 34f));
        _joinButton = CreateButton(panel, "JoinRoom", "参加", new Rect(336f, 56f, 92f, 34f));
        _leaveButton = CreateButton(panel, "LeaveRoom", "退出", new Rect(436f, 56f, 92f, 34f));
        _joinCode = CreateLabel(panel, "JoinCode", new Rect(544f, 56f, 204f, 34f), 18);
        _joinCode.alignment = TextAnchor.MiddleLeft;
        _copyButton = CreateButton(panel, "CopyCode", "コピー", new Rect(752f, 56f, 92f, 34f));
        _playerList = CreateLabel(panel, "Players", new Rect(12f, PlayerListTop, 832f, PlayerListHeight), 18);

        _createButton.onClick.AddListener(() => RunRoomOperation(_session.CreateRoomAsync));
        _joinButton.onClick.AddListener(() => RunRoomOperation(() => _session.JoinRoomAsync(_codeInput.text)));
        _leaveButton.onClick.AddListener(() => RunRoomOperation(_session.LeaveRoomAsync));
        _copyButton.onClick.AddListener(() => GUIUtility.systemCopyBuffer = _session.JoinCode);
    }

    private void LateUpdate()
    {
        var canEnterRoom = !_session.IsBusy && !_session.HasSession && !_networkManager.ShutdownInProgress;
        _codeInput.interactable = canEnterRoom;
        _createButton.interactable = canEnterRoom;
        _joinButton.interactable = canEnterRoom;
        _leaveButton.interactable = !_session.IsBusy && _session.HasSession;

        var joinCode = _session.JoinCode;
        var hasRoomCode = !string.IsNullOrEmpty(joinCode);
        _joinCode.text = hasRoomCode ? $"参加コード {joinCode}" : string.Empty;
        _copyButton.gameObject.SetActive(hasRoomCode);
        _copyButton.interactable = !_session.IsBusy;

        _status.text = _networkManager.IsHost && _networkManager.IsListening && !_networkManager.ShutdownInProgress
            ? $"{_session.StatusMessage}  接続人数 {_networkManager.ConnectedClientsIds.Count}/{RelaySessionController.MaxPlayers}"
            : _session.StatusMessage;
        UpdatePlayerRows();
    }

    private void OnDestroy()
    {
        if (_canvasRoot != null)
        {
            Destroy(_canvasRoot);
        }

        if (_runtimeFont != null)
        {
            Destroy(_runtimeFont);
        }
    }

    private async void RunRoomOperation(Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (Exception exception)
        {
            if (this != null)
            {
                Debug.LogException(exception, this);
            }
        }
    }

    private void UpdatePlayerRows()
    {
        _players.Clear();
        var spawnManager = _networkManager.SpawnManager;
        if (!_networkManager.IsListening || _networkManager.ShutdownInProgress || spawnManager == null)
        {
            _playerList.text = string.Empty;
            return;
        }

        foreach (var networkObject in spawnManager.SpawnedObjectsList)
        {
            if (networkObject.IsPlayerObject && networkObject.IsSpawned)
            {
                _players.Add(networkObject);
            }
        }

        _players.Sort((left, right) => left.NetworkObjectId.CompareTo(right.NetworkObjectId));
        _playerRows.Clear();
        foreach (var player in _players)
        {
            var ownership = player.IsOwner ? "自分" : "相手";
            _playerRows.Append($"個体ID {player.NetworkObjectId}　所有者ID {player.OwnerClientId}　{ownership}");
            if (player.IsOwner && player.TryGetComponent<PlayerOwnershipProbe>(out var probe))
            {
                _playerRows.Append($"　P 入力 {probe.LocalPressCount} 回");
            }

            if (player.TryGetComponent<OwnerPoseTestInput>(out _))
            {
                var position = player.transform.position;
                var yaw = Mathf.Repeat(Mathf.Round(player.transform.eulerAngles.y * 100f) / 100f, 360f);
                _playerRows.Append($"　位置 ({position.x:F2}, {position.y:F2}, {position.z:F2})　Y {yaw:F2}°");
            }

            _playerRows.AppendLine();
        }

        _playerList.text = _playerRows.ToString();
    }

    private UnityEngine.UI.InputField CreateCodeInput(Transform panel)
    {
        var rect = CreateRect(panel, "RoomCodeInput", new Rect(12f, 56f, 216f, 34f));
        var image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
        image.color = new Color(0.18f, 0.23f, 0.32f);
        var input = rect.gameObject.AddComponent<UnityEngine.UI.InputField>();
        input.targetGraphic = image;

        var text = CreateLabel(rect, "Text", new Rect(8f, 0f, 200f, 34f), 18);
        text.alignment = TextAnchor.MiddleLeft;
        input.textComponent = text;
        var placeholder = CreateLabel(rect, "Placeholder", new Rect(8f, 0f, 200f, 34f), 18);
        placeholder.alignment = TextAnchor.MiddleLeft;
        placeholder.text = "参加コード";
        placeholder.color = new Color(0.76f, 0.81f, 0.89f);
        input.placeholder = placeholder;
        return input;
    }

    private UnityEngine.UI.Button CreateButton(Transform parent, string name, string caption, Rect bounds)
    {
        var rect = CreateRect(parent, name, bounds);
        var image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
        image.color = new Color(0.19f, 0.34f, 0.52f);
        var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>();
        button.targetGraphic = image;

        var label = CreateLabel(rect, "Caption", new Rect(0f, 0f, bounds.width, bounds.height), 18);
        label.alignment = TextAnchor.MiddleCenter;
        label.text = caption;
        return button;
    }

    private UnityEngine.UI.Text CreateLabel(Transform parent, string name, Rect bounds, int fontSize)
    {
        var rect = CreateRect(parent, name, bounds);
        var label = rect.gameObject.AddComponent<UnityEngine.UI.Text>();
        label.font = _font;
        label.fontSize = fontSize;
        label.color = Color.white;
        label.raycastTarget = false;
        label.supportRichText = false;
        return label;
    }

    private static RectTransform CreateRect(Transform parent, string name, Rect bounds)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        var topLeft = new Vector2(0f, 1f);
        rect.anchorMin = topLeft;
        rect.anchorMax = topLeft;
        rect.pivot = topLeft;
        rect.anchoredPosition = new Vector2(bounds.x, -bounds.y);
        rect.sizeDelta = bounds.size;
        return rect;
    }
}
