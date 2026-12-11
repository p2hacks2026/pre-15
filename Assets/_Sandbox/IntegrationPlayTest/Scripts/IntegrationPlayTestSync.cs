#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>統合検証シーン内でのみホストが各端末の実音声入力を制御する。</summary>
public sealed class IntegrationPlayTestSync : MonoBehaviour
{
    public const string ScenePath = "Assets/_Sandbox/IntegrationPlayTest/IntegrationPlayTest.unity";
    private const string CommandMessage = "IntegrationPlayTest.Microphone.v1";
    private const string StatusMessage = "IntegrationPlayTest.MicrophoneStatus.v1";
    private const float Interval = 0.5f;

    [SerializeField] private RunnerNetworkSync _network;
    [SerializeField] private RunnerVoiceSync _voice;
    [SerializeField] private MicrophoneSource _microphone;
    private NetworkManager _manager;
    private CustomMessagingManager _messaging;
    private readonly Dictionary<ulong, bool> _desired = new();
    private readonly Dictionary<ulong, (byte state, float time)> _status = new();
    private bool _localEnabled;
    private float _nextTick;
    private float _lastCommand;
    private ulong _round;
    private bool _wasHost;
    private bool _wasConnected;

    public bool IsAvailable => gameObject.scene.path == ScenePath &&
        _network != null && !_network.IsSoloMode;
    public bool IsHost => IsAvailable && _network.IsHost;

    public void Configure(RunnerNetworkSync network, RunnerVoiceSync voice, MicrophoneSource microphone)
    {
        _network = network;
        _voice = voice;
        _microphone = microphone;
    }

    private void Awake()
    {
        if (!IsAvailable || _voice == null || _microphone == null)
        {
            enabled = false;
            return;
        }
        _manager = _network.GetComponent<NetworkManager>();
        if (_manager == null) enabled = false;
    }

    private void Update()
    {
        if (!IsAvailable || _manager == null || !_network.IsConnected || !_manager.IsListening ||
            _manager.ShutdownInProgress || _manager.CustomMessagingManager == null)
        {
            if (_wasConnected) ResetConnection();
            return;
        }

        var current = _manager.CustomMessagingManager;
        if (!ReferenceEquals(current, _messaging) || !_wasConnected || _wasHost != IsHost)
        {
            ResetConnection();
            _messaging = current;
            _wasHost = IsHost;
            _wasConnected = true;
            if (IsHost) _messaging.RegisterNamedMessageHandler(StatusMessage, ReceiveStatus);
            else _messaging.RegisterNamedMessageHandler(CommandMessage, ReceiveCommand);
        }

        if (_round != _network.RoundId)
        {
            _round = _network.RoundId;
            _status.Clear();
            SetLocal(false);
        }
        if (!_network.IsPlaying)
        {
            SetLocal(false);
            return;
        }
        if (!IsHost && _localEnabled && Time.unscaledTime - _lastCommand > 3f)
            SetLocal(false);
        if (Time.unscaledTime < _nextTick) return;
        _nextTick = Time.unscaledTime + Interval;

        if (IsHost)
        {
            var ids = _network.JoinedMembers.Select(member => member.ClientId).ToArray();
            foreach (ulong id in _desired.Keys.ToArray())
                if (!ids.Contains(id)) { _desired.Remove(id); _status.Remove(id); }
            foreach (ulong id in ids)
            {
                if (!_desired.ContainsKey(id)) _desired[id] = id == _network.LocalClientId;
                SendCommand(id);
            }
        }
        else SendStatus();
    }

    public bool IsRequested(ulong clientId) =>
        _desired.TryGetValue(clientId, out bool enabled) ? enabled : clientId == _network.LocalClientId;

    public void SetRequested(ulong clientId, bool enabled)
    {
        if (!IsHost || !_network.IsPlaying ||
            !_network.JoinedMembers.Any(member => member.ClientId == clientId)) return;
        _desired[clientId] = enabled;
        _status.Remove(clientId);
        SendCommand(clientId);
    }

    public string DescribeStatus(ulong clientId)
    {
        if (!_network.IsPlaying) return "ゲーム開始待ち";
        byte state;
        if (clientId == _network.LocalClientId) state = LocalStatus();
        else if (!_status.TryGetValue(clientId, out var item) || Time.unscaledTime - item.time > 2f)
            return "応答待ち";
        else state = item.state;
        return state == 0 ? "停止中" : state == 1 ? "認識準備中" :
            state == 2 ? "認識可能" : "マイク取得待ち";
    }

    private void SendCommand(ulong clientId)
    {
        if (_messaging == null || !_network.IsPlaying) return;
        bool enabled = IsRequested(clientId);
        if (clientId == _network.LocalClientId)
        {
            SetLocal(enabled);
            return;
        }
        if (!_manager.ConnectedClientsIds.Contains(clientId)) return;
        using var writer = new FastBufferWriter(sizeof(ulong) + sizeof(byte), Allocator.Temp);
        writer.WriteValueSafe(_round);
        writer.WriteValueSafe((byte)(enabled ? 1 : 0));
        _messaging.SendNamedMessage(CommandMessage, clientId, writer, NetworkDelivery.ReliableSequenced);
    }

    private void ReceiveCommand(ulong senderId, FastBufferReader reader)
    {
        if (!IsAvailable || IsHost || senderId != NetworkManager.ServerClientId ||
            !_network.IsPlaying || reader.Length - reader.Position != sizeof(ulong) + sizeof(byte)) return;
        reader.ReadValueSafe(out ulong round);
        reader.ReadValueSafe(out byte value);
        if (round != _network.RoundId || value > 1) return;
        _lastCommand = Time.unscaledTime;
        SetLocal(value == 1);
        SendStatus();
    }

    private void SetLocal(bool enabled)
    {
        _localEnabled = enabled;
        if (_voice != null) _voice.SetDebugMicrophoneEnabled(enabled);
    }

    private byte LocalStatus()
    {
        if (!_localEnabled) return 0;
        if (!_microphone.IsCapturing) return 3;
        return _voice.IsRecognizerReady ? (byte)2 : (byte)1;
    }

    private void SendStatus()
    {
        if (_messaging == null || !_network.IsPlaying) return;
        using var writer = new FastBufferWriter(sizeof(ulong) + sizeof(byte), Allocator.Temp);
        writer.WriteValueSafe(_network.RoundId);
        writer.WriteValueSafe(LocalStatus());
        _messaging.SendNamedMessage(StatusMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
    }

    private void ReceiveStatus(ulong senderId, FastBufferReader reader)
    {
        if (!IsHost || !_network.IsPlaying || senderId == NetworkManager.ServerClientId ||
            !_manager.ConnectedClientsIds.Contains(senderId) ||
            !_network.JoinedMembers.Any(member => member.ClientId == senderId) ||
            reader.Length - reader.Position != sizeof(ulong) + sizeof(byte)) return;
        reader.ReadValueSafe(out ulong round);
        reader.ReadValueSafe(out byte state);
        if (round != _network.RoundId || state > 3) return;
        _status[senderId] = (state, Time.unscaledTime);
    }

    private void ResetConnection()
    {
        SetLocal(false);
        if (_messaging != null && _manager != null &&
            ReferenceEquals(_messaging, _manager.CustomMessagingManager))
        {
            _messaging.UnregisterNamedMessageHandler(_wasHost ? StatusMessage : CommandMessage);
        }
        _messaging = null;
        _wasConnected = false;
        _desired.Clear();
        _status.Clear();
        _round = 0;
        _nextTick = 0f;
        _lastCommand = 0f;
    }

    private void OnDisable() => ResetConnection();
}
#endif
