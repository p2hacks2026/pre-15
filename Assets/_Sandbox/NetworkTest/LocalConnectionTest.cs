using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(NetworkManager), typeof(UnityTransport))]
public sealed class LocalConnectionTest : MonoBehaviour
{
    private const string Address = "127.0.0.1";
    private const ushort Port = 7777;

    private readonly List<NetworkObject> _players = new List<NetworkObject>(4);
    private readonly StringBuilder _displayText = new StringBuilder();
    private NetworkManager _networkManager;
    private UnityTransport _transport;
    private GameObject _displayRoot;
    private UnityEngine.UI.Text _label;
    private Font _displayFont;
    private string _idleStatus = "待機中";

    private void Awake()
    {
        _networkManager = GetComponent<NetworkManager>();
        _transport = GetComponent<UnityTransport>();
        if (_networkManager.NetworkConfig?.NetworkTransport != _transport)
        {
            Debug.LogError("NetworkManagerのNetwork Transportに同じオブジェクトのUnityTransportを設定してください。", this);
            enabled = false;
            return;
        }

        _displayRoot = new GameObject("NetworkTestDisplay", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
        _displayRoot.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

        var scaler = _displayRoot.GetComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(960f, 540f);

        var labelObject = new GameObject("Status", typeof(RectTransform));
        labelObject.transform.SetParent(_displayRoot.transform, false);
        var rect = (RectTransform)labelObject.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(12f, 12f);
        rect.offsetMax = new Vector2(-12f, -12f);

        _displayFont = Font.CreateDynamicFontFromOSFont(new[] { "Meiryo", "Yu Gothic UI" }, 20);
        _label = labelObject.AddComponent<UnityEngine.UI.Text>();
        _label.font = _displayFont != null ? _displayFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        _label.fontSize = 20;
        _label.alignment = TextAnchor.UpperLeft;
        _label.color = Color.white;
        _label.raycastTarget = false;
        labelObject.AddComponent<UnityEngine.UI.Outline>();
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        if (!Application.isFocused || keyboard == null || _networkManager.ShutdownInProgress)
        {
            return;
        }

        if (_networkManager.IsListening || _networkManager.IsClient || _networkManager.IsServer)
        {
            if (keyboard.xKey.wasPressedThisFrame)
            {
                _idleStatus = "待機中";
                _networkManager.Shutdown();
            }

            return;
        }

        if (keyboard.hKey.wasPressedThisFrame)
        {
            StartConnection(true);
        }
        else if (keyboard.jKey.wasPressedThisFrame)
        {
            StartConnection(false);
        }
    }

    private void LateUpdate()
    {
        _displayText.Clear();
        _displayText.AppendLine($"{Address}:{Port}   H ホスト開始 / J 参加 / X 退出");
        if (_networkManager.ShutdownInProgress)
        {
            _displayText.AppendLine("退出処理中");
        }
        else if (_networkManager.IsHost && _networkManager.IsListening)
        {
            _displayText.AppendLine($"ホスト   {_networkManager.ConnectedClientsIds.Count} 人接続");
        }
        else if (_networkManager.IsConnectedClient)
        {
            _displayText.AppendLine("クライアント   接続済み");
        }
        else if (_networkManager.IsClient && _networkManager.IsListening)
        {
            _displayText.AppendLine("クライアント   接続中");
        }
        else
        {
            _displayText.AppendLine(_idleStatus);
        }

        if (_networkManager.IsListening && !_networkManager.ShutdownInProgress && _networkManager.SpawnManager != null)
        {
            AppendPlayerRows();
        }

        _label.text = _displayText.ToString();
    }

    private void AppendPlayerRows()
    {
        _players.Clear();
        foreach (var networkObject in _networkManager.SpawnManager.SpawnedObjectsList)
        {
            if (networkObject.IsPlayerObject && networkObject.IsSpawned)
            {
                _players.Add(networkObject);
            }
        }

        _players.Sort((left, right) => left.NetworkObjectId.CompareTo(right.NetworkObjectId));
        foreach (var player in _players)
        {
            var ownership = player.IsOwner ? "自分" : "相手";
            _displayText.Append($"個体ID {player.NetworkObjectId}   所有者ID {player.OwnerClientId}   {ownership}");
            if (player.IsOwner && player.TryGetComponent<PlayerOwnershipProbe>(out var probe))
            {
                _displayText.Append($"   P 入力 {probe.LocalPressCount} 回");
            }

            if (player.TryGetComponent<OwnerPoseTestInput>(out _))
            {
                var position = player.transform.position;
                var yaw = Mathf.Repeat(Mathf.Round(player.transform.eulerAngles.y * 100f) / 100f, 360f);
                _displayText.Append($"   位置 ({position.x:F2}, {position.y:F2}, {position.z:F2})   Y {yaw:F2}°");
            }

            _displayText.AppendLine();
        }
    }

    private void OnDestroy()
    {
        if (_displayRoot != null)
        {
            Destroy(_displayRoot);
        }

        if (_displayFont != null)
        {
            Destroy(_displayFont);
        }
    }

    private void StartConnection(bool isHost)
    {
        _transport.SetConnectionData(true, Address, Port, Address);
        var started = isHost ? _networkManager.StartHost() : _networkManager.StartClient();
        if (started)
        {
            _idleStatus = "未接続（H / J で再試行）";
            return;
        }

        _idleStatus = isHost ? "ホストの開始に失敗しました" : "参加の開始に失敗しました";
    }
}
