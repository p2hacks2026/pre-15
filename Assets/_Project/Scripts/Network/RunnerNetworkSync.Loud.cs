using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>大声の強さの共有。ゲスト→ホスト→他のゲストの順に、変化と定期通知だけを送る。</summary>
public sealed partial class RunnerNetworkSync
{
    private const string LoudRequestMessage = "RunnerSync.LoudRequest.v2";
    private const string LoudStateMessage = "RunnerSync.LoudState.v2";
    private const float LoudMinInterval = 0.1f;
    private const float LoudHeartbeat = 0.25f;
    private const int LoudMinDelta = 3;
    private const float LoudStaleSeconds = 0.8f;

    private bool _isLoudRequestRegistered;
    private bool _isLoudStateRegistered;
    private readonly Dictionary<ulong, ulong> _lastLoudSequenceByClient = new();
    private readonly Dictionary<ulong, float> _lastLoudTimeByClient = new();
    private ulong _loudSequence;
    private byte _lastSentLoud;
    private float _lastLoudSendTime;
    private bool _hasLoudState;

    /// <summary>現在のラウンドで同時に大声を出している参加者数。通信が途絶えた参加者は数えない。</summary>
    public int LoudPlayerCount
    {
        get
        {
            if (!isActiveAndEnabled || !IsConnected || !IsPlaying) return 0;
            float now = Time.unscaledTime;
            int count = 0;
            foreach (var pair in _lastLoudTimeByClient)
            {
                if (now - pair.Value <= LoudStaleSeconds &&
                    _localMembers.TryGetValue(pair.Key, out RunnerMember member) && member != null &&
                    member.gameObject.activeInHierarchy)
                    count++;
            }
            return count;
        }
    }

    private void RegisterLoudHandlers(CustomMessagingManager manager)
    {
        if (_voiceSync == null) return;
        if (IsHost)
        {
            manager.RegisterNamedMessageHandler(LoudRequestMessage, HandleLoudRequest);
            _isLoudRequestRegistered = true;
        }
        else
        {
            manager.RegisterNamedMessageHandler(LoudStateMessage, ReceiveLoudState);
            _isLoudStateRegistered = true;
        }
    }

    private void UnregisterLoudHandlers()
    {
        if (_isLoudRequestRegistered) _messageManager.UnregisterNamedMessageHandler(LoudRequestMessage);
        if (_isLoudStateRegistered) _messageManager.UnregisterNamedMessageHandler(LoudStateMessage);
        _isLoudRequestRegistered = false;
        _isLoudStateRegistered = false;
    }

    /// <summary>毎フレーム、自分の大声の強さを見て、変化があれば共有する。プレイ中でなければ全員の表示を消す。</summary>
    private void TickLoud()
    {
        if (_voiceSync == null) return;
        if (!IsPlaying || _isEnding)
        {
            if (_hasLoudState) ClearAllLoud();
            return;
        }

        byte level = _voiceSync.LocalVoiceLevel;
        float now = Time.unscaledTime;
        float elapsed = now - _lastLoudSendTime;
        // 強さの差が小さくても、無発声・通常発声・大声の切り替えは共有する。
        bool stateChanged = (level == 0) != (_lastSentLoud == 0) ||
            RunnerLoudMessage.IsLoud(level) != RunnerLoudMessage.IsLoud(_lastSentLoud);
        bool changed = stateChanged || System.Math.Abs(level - _lastSentLoud) >= LoudMinDelta;
        bool send = (changed && elapsed >= LoudMinInterval) || (level != 0 && elapsed >= LoudHeartbeat);
        if (!send) return;
        if (level == 0 && _lastSentLoud == 0) return;

        _lastSentLoud = level;
        _lastLoudSendTime = now;
        _hasLoudState = true;
        if (IsHost)
        {
            ApplyLoud(LocalClientId, level);
            BroadcastLoud(LocalClientId, level);
        }
        else
        {
            ApplyLoud(LocalClientId, level);
            SendLoudRequest(level);
        }
    }

    private void SendLoudRequest(byte level)
    {
        if (_messageManager == null || !HasSnapshot || _loudSequence == ulong.MaxValue) return;
        var writer = new FastBufferWriter(RunnerLoudMessage.BufferSize, Allocator.Temp);
        try
        {
            RunnerLoudMessage.WriteRequest(ref writer, RoundId, ++_loudSequence, level);
            _messageManager.SendNamedMessage(LoudRequestMessage, NetworkManager.ServerClientId, writer,
                NetworkDelivery.ReliableSequenced);
        }
        finally { writer.Dispose(); }
    }

    private void HandleLoudRequest(ulong senderId, FastBufferReader reader)
    {
        if (!IsHost || !IsPlaying || _isEnding || senderId == NetworkManager.ServerClientId ||
            !RunnerLoudMessage.TryReadRequest(ref reader, out ulong roundId, out ulong sequence, out byte level) ||
            roundId != RoundId || !_readyClients.Contains(senderId) || !IsVoiceSenderConnected(senderId) ||
            !TryGetMember(senderId, out _)) return;
        if (_lastLoudSequenceByClient.TryGetValue(senderId, out ulong last) && sequence <= last) return;
        _lastLoudSequenceByClient[senderId] = sequence;
        _hasLoudState = true;
        ApplyLoud(senderId, level);
        BroadcastLoud(senderId, level);
    }

    // 話者本人と、サーバー自身以外の参加済みゲストへ送る。
    private void BroadcastLoud(ulong clientId, byte level)
    {
#if UNITY_EDITOR
        if (IsSoloMode) return;
#endif
        if (_messageManager == null || _networkManager == null) return;
        var recipients = _readyClients.Where(id => id != NetworkManager.ServerClientId && id != clientId &&
            _networkManager.ConnectedClientsIds.Contains(id)).ToList();
        if (recipients.Count == 0) return;
        var writer = new FastBufferWriter(RunnerLoudMessage.BufferSize, Allocator.Temp);
        try
        {
            RunnerLoudMessage.WriteState(ref writer, RoundId, clientId, level);
            _messageManager.SendNamedMessage(LoudStateMessage, recipients, writer, NetworkDelivery.ReliableSequenced);
        }
        finally { writer.Dispose(); }
    }

    private void ReceiveLoudState(ulong senderId, FastBufferReader reader)
    {
        if (IsHost || !_hasConnection || senderId != NetworkManager.ServerClientId || !IsPlaying ||
            !RunnerLoudMessage.TryReadState(ref reader, out ulong roundId, out ulong clientId, out byte level) ||
            roundId != RoundId || clientId == LocalClientId) return;
        _hasLoudState = true;
        ApplyLoud(clientId, level);
    }

    private void ApplyLoud(ulong clientId, byte level)
    {
        if (!_localMembers.TryGetValue(clientId, out RunnerMember member) || member == null) return;
        // 白い波紋は共鳴に含めない。境目の大声（強さ0）も数える。
        if (RunnerLoudMessage.IsLoud(level)) _lastLoudTimeByClient[clientId] = Time.unscaledTime;
        else _lastLoudTimeByClient.Remove(clientId);

        if (member.TryGetComponent(out RippleEffect ripple))
            ripple.SetIntensity(RunnerLoudMessage.Decode(level), level != 0, RunnerLoudMessage.IsNormal(level));
    }

    /// <summary>全員の大声表示と、送信の記録を消す。</summary>
    private void ClearAllLoud()
    {
        foreach (RunnerMember member in _localMembers.Values)
            if (member != null && member.TryGetComponent(out RippleEffect ripple)) ripple.SetIntensity(0f, false);
        _lastLoudSequenceByClient.Clear();
        _lastLoudTimeByClient.Clear();
        _lastSentLoud = 0;
        _lastLoudSendTime = 0f;
        _hasLoudState = false;
    }
}
