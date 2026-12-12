using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Unity.Profiling;
using Stopwatch = System.Diagnostics.Stopwatch;

/// <summary>Relay/NGOと列のロジックを接続する。表示用プレイヤーは各端末で生成する。</summary>
[DefaultExecutionOrder(-50)]
[RequireComponent(typeof(NetworkManager), typeof(RelaySessionController))]
public sealed partial class RunnerNetworkSync : MonoBehaviour
{
    private static readonly ProfilerMarker SendVoice = new ProfilerMarker("VoiceLatency.SendVoice");
    private static readonly ProfilerMarker SendState = new ProfilerMarker("VoiceLatency.SendSnapshot");
    private static readonly ProfilerMarker ReceiveState = new ProfilerMarker("VoiceLatency.ReceiveSnapshot");
    private long _latencySendTicks;
    private ulong _latencySendRound;
    private ulong _latencySendSequence;
    private int _latencySendGeneration;
    private long _latencyJudgeTicks;
    private int _latencySendSession;
    private int _latencyJudgeSession;

    private const string SnapshotMessage = "RunnerSync.Snapshot.v5";
    private readonly GameRuleSettingsStore _ruleSettings = new GameRuleSettingsStore();
    private const string VoiceMessage = "RunnerSync.Voice.v2";
    private const string VoiceFeedbackMessage = "RunnerSync.VoiceFeedback.v1";
    private const string PresentationMessage = "RunnerSync.GimmickPresentation.v1";
    private readonly List<RunnerGimmickPresentationEvent> _pendingPresentationEvents = new();
    private bool _isPresentationHandlerRegistered;
    private const string PlayerNameRequestMessage = "RunnerSync.PlayerNameRequest.v1";
    private const string PlayerNameResponseMessage = "RunnerSync.PlayerNameResponse.v1";
    private static readonly string[] DefaultPlayerNames = { "りんご", "ぶどう", "ばなな", "めろん" };
    private readonly HashSet<ulong> _pendingDefaultNames = new();
    private Task _defaultNameAssignments = Task.CompletedTask;
    private readonly Dictionary<ulong, ulong> _pendingNameChecks = new();
    private ulong _nameRequestSequence;
    private ulong _nameCheckSequence;
    private TaskCompletionSource<(bool ok, string error)> _nameReply;
    private bool _nameRequestRunning;
    public string PlayerNameError { get; private set; } = "";
    public bool CanEditPlayerName => _voiceSync != null && _hasConnection && !_isStarted &&
        !_isStarting && !_isEnding && !_nameRequestRunning && _members.ContainsKey(LocalClientId) &&
        !_pendingDefaultNames.Contains(LocalClientId);
    private bool AllPlayerNamesRegistered => _voiceSync == null ||
        (_pendingDefaultNames.Count == 0 && _pendingNameChecks.Count == 0 && _members.Values.All(member =>
            SpeechVocabularyRegistry.IsPlayerName(member.PlayerName.ToString())));

    private const string ReadyMessage = "RunnerSync.Ready.v4";
    private const string PlacementMessage = "RunnerSync.Placement.v2";
    private const string PlacementAckMessage = "RunnerSync.PlacementAck.v2";
    private const float PlacementTimeout = 30f;
    private const int MinPlayers = 2;
    private const float SendInterval = 0.05f;
    private const float ReadyInterval = 0.5f;

    [SerializeField] private RunnerTrain _train;
    [SerializeField] private LeaderSwitch _leaderSwitch;
    [SerializeField] private RunnerMember _runnerPrefab;

    private NetworkManager _networkManager;
    private RelaySessionController _session;
    private CustomMessagingManager _messageManager;
    private string _registeredMessage;
    private bool _isVoiceHandlerRegistered;
    private string _registeredPlacementMessage;
    // ランダム配置: ホストは抽選した計画、ゲストは受信した計画を、開始・リスタートまで保持する。
    private GimmickPlacementPlan _pendingPlan;
    // 配置の抽選時点の参加者を保持し、開始直前に退出した場合も同じ基準で補正する。
    private IReadOnlyList<RunnerSyncSnapshot.Member> _plannedRoster;
    private ulong _plannedRosterRound;
    private bool _isPlanAcked;
    private ulong _awaitingPlacementRound;
    private readonly HashSet<ulong> _placementAcks = new();
    private readonly Dictionary<ulong, string> _placementRejects = new();
    private RunnerVoiceSync _voiceSync;
    private RunnerGameSync _gameSync;
    private readonly Dictionary<ulong, RunnerSyncSnapshot.Member> _members = new();
    private readonly Dictionary<ulong, RunnerMember> _localMembers = new();
    private readonly Dictionary<ulong, int> _colorSlots = new();
    private readonly Dictionary<ulong, float> _pendingApprovals = new();
    private readonly HashSet<ulong> _readyClients = new();
    private readonly List<ulong> _connectionOrder = new();
    private readonly List<ulong> _rejectedClients = new();
    private RunnerSyncSnapshot _lastSnapshot;
    private ulong _revision;
    private int _nextJoinNumber;
    private int _roomGeneration;
    private bool _isConfigured;
    private bool _hasConnection;
    private bool _isStarted;
    private bool _isStarting;
    private bool _isEnding;
    private bool _hasPendingSnapshot;
    private float _nextSendTime;
    private float _nextReadyTime;
    private float _interpolationFrom;
    private float _interpolationTo;
    private float _interpolationElapsed;
    private bool _isInterpolating;

    public bool IsHost =>
#if UNITY_EDITOR
        IsSoloMode ? _hasConnection :
#endif
        _hasConnection && _networkManager != null && _networkManager.IsHost && _networkManager.IsConnectedClient;
    public GameRuleSettings RuleSettings => _ruleSettings.Settings;
    public bool CanEditRuleSettings => IsHost && !_isStarted && !_isStarting && !_isEnding && !_ruleSettings.IsLocked;

    public bool TryUpdateRuleSettings(GameRuleSettings settings)
    {
        if (!CanEditRuleSettings || !_ruleSettings.TryUpdate(settings)) return false;
        _hasPendingSnapshot = true;
        return true;
    }

    /// <summary>個人設定の操作はロビーで本人の同期が完了している場合に限る。</summary>
    public bool CanEditRunMotion => _hasConnection && !_isStarted && !_isStarting && !_isEnding &&
        _members.TryGetValue(LocalClientId, out var member) &&
        (IsHost || (HasSnapshot && member.RunMotion == UserSettingsStore.LoadRunMotion()));

    public int LocalRunMotion => IsHost && _members.TryGetValue(LocalClientId, out var member)
        ? member.RunMotion : UserSettingsStore.LoadRunMotion();

    public bool TrySetLocalRunMotion(int index)
    {
        if (!CanEditRunMotion || index < 0 || index >= UserSettingsStore.RunMotionCount) return false;
        if (IsHost)
        {
            if (!TryApplyRunMotion(LocalClientId, index)) return false;
            // ソロの擬似参加者は端末本人の設定を上書きしない。
            if (LocalClientId == NetworkManager.ServerClientId) UserSettingsStore.SaveRunMotion(index);
            return true;
        }
        if (!SendLocalRunMotion(index)) return false;
        UserSettingsStore.SaveRunMotion(index);
        return true;
    }

    public bool IsConnected => _hasConnection;
    public bool IsStarted => _isStarted;
    private readonly GameStartCondition _startCondition = new();
    public bool IsAwaitingStartVoice => _isStarted && !_isEnding &&
        _gameSync != null && _gameSync.State == RunnerGameSync.Phase.AwaitingVoice;
    public bool CanAcceptVoiceInput => IsPlaying || IsAwaitingStartVoice;
    public int StartVoiceCount => !IsAwaitingStartVoice ? 0 : IsHost ? _startCondition.Count :
        (_lastSnapshot?.StartVoiceCount ?? 0);
    public bool HasSpokenStartVoice(ulong clientId)
    {
        if (!IsAwaitingStartVoice) return false;

        if (IsHost)
            return _startCondition.HasSpoken(clientId);

        if (_lastSnapshot == null) return false;

        for (int i = 0; i < _lastSnapshot.Members.Count; i++)
        {
            if (_lastSnapshot.Members[i].ClientId == clientId)
                return (_lastSnapshot.StartVoiceMask & (1 << i)) != 0;
        }

        return false;
    }
    public bool IsPlaying => _isStarted && !_isEnding &&
        (_gameSync == null || _gameSync.State == RunnerGameSync.Phase.Playing);
    public ulong RoundId => _gameSync != null ? _gameSync.RoundId : 0UL;
    public bool CanRestart => IsHost && _isStarted && !_isStarting && !_isEnding &&
        _gameSync != null && _gameSync.IsFinished && _gameSync.RoundId < ulong.MaxValue &&
        HasRoomForStart && CanStartCore();
    public bool IsStarting => _isStarting;
    public bool IsEnding => _isEnding;
    public bool HasSnapshot => _lastSnapshot != null;
    public bool CanStart => IsHost && !_isStarted && !_isStarting && !_isEnding && HasRoomForStart && CanStartCore();
    private bool HasRoomForStart =>
#if UNITY_EDITOR
        IsSoloMode ? _hasConnection :
#endif
        _session.HasSession && !_session.IsBusy;
    public int PlayerCount => _members.Count;
    /// <summary>ゲーム継続時に退出者と残り人数を通知する。</summary>
    public event Action<string, int> PlayerDeparted;
    internal IReadOnlyCollection<ulong> GoalParticipants => _members.Keys;

    internal bool TryProcessGoalWord(ulong clientId, GimmickContext context,
        out RunnerVoiceFeedback.Kind result)
    {
        result = RunnerVoiceFeedback.Kind.NoTarget;
        return _gameSync != null && _gameSync.TryProcessGoalWord(clientId, context, _members.Keys, out result);
    }
    public int ReadyCount => IsHost ? _readyClients.Count : 0;
    public ulong LocalClientId =>
#if UNITY_EDITOR
        IsSoloMode ? _soloSpeakerId :
#endif
        _networkManager != null ? _networkManager.LocalClientId : 0;
    public float Distance => _train != null ? _train.DistanceTravelled : 0f;
    public bool IsStopped => _train == null || _train.IsStopped;
    public string StatusMessage { get; private set; } = "未接続";
    public IReadOnlyList<RunnerSyncSnapshot.Member> OrderedMembers => _lastSnapshot?.Members ?? Array.Empty<RunnerSyncSnapshot.Member>();
    public IReadOnlyList<RunnerSyncSnapshot.Member> JoinedMembers => _members.Values.OrderBy(member => member.JoinNumber).ToArray();

    private void Awake()
    {
        _networkManager = GetComponent<NetworkManager>();
        _session = GetComponent<RelaySessionController>();
        _isConfigured = _train != null && _train.IsNetworkControlled && _train.Members.Count == 0 &&
            _leaderSwitch != null && _runnerPrefab != null && _runnerPrefab.GetComponent<RunnerIdentity>() != null &&
            _runnerPrefab.GetComponent<NetworkObject>() == null && _networkManager.NetworkConfig != null &&
            _networkManager.NetworkConfig.ConnectionApproval && _networkManager.NetworkConfig.PlayerPrefab == null &&
            !_networkManager.NetworkConfig.EnableSceneManagement && !_networkManager.NetworkConfig.AutoSpawnPlayerPrefabClientSide && ValidatePalette();
        string configurationError = _isConfigured ? null : "[列同期] 参照・列のモード・NetworkManager・担当色の設定が不正です。";
        _voiceSync = GetComponent<RunnerVoiceSync>();
        if (_isConfigured && _voiceSync != null)
        {
            _isConfigured = _voiceSync.Configure(this, _train, _leaderSwitch, _session.MaxPlayers);
            if (!_isConfigured)
                configurationError = "[発話同期] 音声入力・ステージ・障害物・担当色・名前の設定が不正です。";
        }
        _gameSync = GetComponent<RunnerGameSync>();
        if (_isConfigured && _gameSync != null)
        {
            _isConfigured = _voiceSync != null && _gameSync.Configure(this, _train);
            if (!_isConfigured)
                configurationError = "[ゲーム同期] RunnerVoiceSync・GameFlow・ChaserMonster・ExitPointの参照または有効設定が不正です。";
        }
        if (!_isConfigured)
        {
            StatusMessage = "RunnerSyncの設定を確認してください。";
            Debug.LogError(configurationError, this);
        }
        // MPSの接続開始より先に、参加受付を設定する。
        _networkManager.ConnectionApprovalCallback += ApproveConnection;
        _networkManager.OnClientConnectedCallback += HandleClientConnected;
        _networkManager.OnClientDisconnectCallback += HandleClientDisconnected;
        if (_train != null)
        {
            _train.StoppedChanged += HandleStoppedChanged;
            _train.OrderChanged += HandleOrderChanged;
        }
    }

    private bool ValidatePalette()
    {
        var words = new HashSet<string>();
        var colors = new HashSet<Color>();
        for (int i = 0; i < _session.MaxPlayers; i++)
        {
            if (!_leaderSwitch.TryGetColorEntry(i, out Color color, out string word) ||
                Encoding.UTF8.GetByteCount(word) > 61 || !words.Add(NormalizeWord(word)) || !colors.Add(color)) return false;
            for (int channel = 0; channel < 4; channel++)
                if (float.IsNaN(color[channel]) || color[channel] < 0f || color[channel] > 1f) return false;
        }
        return true;
    }

    private static string NormalizeWord(string word) => new string(word.Where(c => !char.IsWhiteSpace(c) && c != '！' && c != '!').ToArray());

    private void LateUpdate()
    {
#if UNITY_EDITOR
        if (IsSoloMode)
        {
            TickSolo();
            return;
        }
#endif
        if (!_isConfigured || !_networkManager.IsListening || _networkManager.ShutdownInProgress || !_networkManager.IsConnectedClient)
        {
            if (_hasConnection) ResetState();
            else if (!_networkManager.IsListening) _pendingApprovals.Clear();
            return;
        }

        if (!_hasConnection)
        {
            _hasConnection = true;
            RegisterMessageHandlers();
            if (_networkManager.IsHost)
            {
                _train.ConfigureNetworkHost(this);
                StatusMessage = "待機中";
            }
            else StatusMessage = "初期同期中";
        }
        if (!ReferenceEquals(_messageManager, _networkManager.CustomMessagingManager)) RegisterMessageHandlers();

        if (IsHost)
        {
            ReconcileHostMembers();
            if (_isEnding)
            {
                if (!_session.IsBusy && _session.HasSession) _ = _session.LeaveRoomAsync();
                return;
            }
            if (_isStarted && _members.Count < MinPlayers)
            {
                BeginReturnToLobby();
                return;
            }
            TryCompleteVoiceStart();
            if (IsPlaying)
            {
                if (_voiceSync != null) _voiceSync.TickHost(_voiceSync.LeaderTrackPosition);
                if (_gameSync != null) _gameSync.TickHost();
            }
            if (_hasPendingSnapshot || Time.unscaledTime >= _nextSendTime) SendSnapshot();
        }
        else
        {
            if (!_isStarted && !_isStarting && !_isEnding && _messageManager != null &&
                Time.unscaledTime >= _nextReadyTime)
            {
                int desired = UserSettingsStore.LoadRunMotion();
                // 初回参加時と選択番号が反映されるまで、同じ値を再送する。
                if (!HasSnapshot || (_members.TryGetValue(LocalClientId, out var local) && local.RunMotion != desired))
                    SendLocalRunMotion(desired);
                _nextReadyTime = Time.unscaledTime + ReadyInterval;
            }
            SendPlacementAckWhenReady();
            if (_isInterpolating)
            {
                _interpolationElapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(_interpolationElapsed / SendInterval);
                _train.ApplyRemoteProgress(Mathf.Lerp(_interpolationFrom, _interpolationTo, t), false);
                _isInterpolating = t < 1f;
            }
        }
        if (_voiceSync != null) _voiceSync.UpdateListening(CanAcceptVoiceInput);
        TickLoud();
    }

    private void OnDestroy()
    {
        if (_networkManager != null)
        {
            _networkManager.ConnectionApprovalCallback -= ApproveConnection;
            _networkManager.OnClientConnectedCallback -= HandleClientConnected;
            _networkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
        }
        if (_train != null)
        {
            _train.StoppedChanged -= HandleStoppedChanged;
            _train.OrderChanged -= HandleOrderChanged;
        }
        DisposeSession();
    }

    /// <summary>破棄時はゲーム状態を初期化せず、通信と所有物だけを片付ける。</summary>
    private void DisposeSession()
    {
        ClearAllLoud();
#if UNITY_EDITOR
        ClearSoloState();
#endif
        ++_roomGeneration;
        _isConfigured = false;
        _hasConnection = false;
        _isStarted = false;
        _isStarting = false;
        _isEnding = true;
        // NetworkManagerが先に破棄された場合、古い通信ハンドラーには触れない。
        if (_networkManager != null && ReferenceEquals(_messageManager, _networkManager.CustomMessagingManager))
            UnregisterMessageHandlers();
        _messageManager = null;
        if (_gameSync != null) _gameSync.StopSimulation();
        // 音声認識・ギミックの購読解除はRunnerVoiceSync自身のOnDestroyに任せる。
        foreach (RunnerMember member in _localMembers.Values)
        {
            if (member != null) Destroy(member.gameObject);
        }
        _localMembers.Clear();
        _members.Clear();
    }

    private void ApproveConnection(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
    {
        ulong id = request.ClientNetworkId;
        bool isHostSelf = id == NetworkManager.ServerClientId;
        bool canJoin = _isConfigured && (isHostSelf || (!_isStarted && !_isStarting && !_isEnding && HasFreeSlot(id)));
        response.Approved = canJoin;
        response.CreatePlayerObject = false;
        response.Pending = false;
        if (!canJoin)
        {
            response.Reason = _isStarted || _isStarting || _isEnding ? "開始後は参加できません。" : "ルームに空きがありません。";
            return;
        }
        if (!isHostSelf) _pendingApprovals[id] = Time.unscaledTime;
    }

    private bool HasFreeSlot(ulong requestingId)
    {
        // 承認済みだが接続完了前の枠も確保する。ホストの1枠を必ず含める。
        var reserved = new HashSet<ulong> { NetworkManager.ServerClientId };
        if (_networkManager.IsServer)
            foreach (ulong id in _networkManager.ConnectedClientsIds) reserved.Add(id);
        foreach (ulong id in _pendingApprovals.Keys) reserved.Add(id);
        return reserved.Contains(requestingId) || reserved.Count < _session.MaxPlayers;
    }

    private void HandleClientConnected(ulong clientId)
    {
        if (!_networkManager.IsHost) return;
        _pendingApprovals.Remove(clientId);
        if (!_connectionOrder.Contains(clientId)) _connectionOrder.Add(clientId);
        _hasPendingSnapshot = true;
    }

    private void HandleClientDisconnected(ulong clientId)
    {
        _pendingApprovals.Remove(clientId);
        _readyClients.Remove(clientId);
        _connectionOrder.Remove(clientId);
        if (!IsHost || clientId == NetworkManager.ServerClientId) return;
        var previous = CanAcceptVoiceInput ? JoinedMembers : null;
        RemoveMember(clientId);
        ApplyHostRoster();
        NotifyDepartures(previous);
        _hasPendingSnapshot = true;
        if (_isStarted && _members.Count < MinPlayers) BeginReturnToLobby();
    }

    private void ReconcileHostMembers()
    {
        var connected = new HashSet<ulong>(_networkManager.ConnectedClientsIds);
        // 完了しなかった承認枠を接続タイムアウト後に解放する。
        float timeout = _networkManager.NetworkConfig.ClientConnectionBufferTimeout + 1f;
        foreach (ulong id in _pendingApprovals.Keys.ToArray())
            if (connected.Contains(id) || Time.unscaledTime - _pendingApprovals[id] > timeout) _pendingApprovals.Remove(id);

        IReadOnlyList<RunnerSyncSnapshot.Member> previous = null;
        bool changed = false;
        foreach (ulong id in _members.Keys.ToArray())
        {
            if (connected.Contains(id)) continue;
            if (previous == null && CanAcceptVoiceInput) previous = JoinedMembers;
            RemoveMember(id);
            _connectionOrder.Remove(id);
            changed = true;
        }
        if (_isEnding) return;
        if (!_members.ContainsKey(NetworkManager.ServerClientId) && connected.Contains(NetworkManager.ServerClientId))
        {
            CreateMember(NetworkManager.ServerClientId);
            changed = true;
        }
        // OnClientConnectedの順を優先し、イベントの取りこぼしは接続一覧で補完する。
        foreach (ulong id in _networkManager.ConnectedClientsIds)
            if (!_connectionOrder.Contains(id)) _connectionOrder.Add(id);
        _rejectedClients.Clear();
        foreach (ulong id in _connectionOrder.ToArray())
        {
            if (id == NetworkManager.ServerClientId || !connected.Contains(id) || _members.ContainsKey(id)) continue;
            // MPS側からの開始競合も、確定前に切断して列には加えない。
            if (_isStarted || _isStarting || _members.Count >= _session.MaxPlayers)
            {
                _rejectedClients.Add(id);
                continue;
            }
            CreateMember(id);
            changed = true;
        }
        foreach (ulong id in _rejectedClients.ToArray())
            if (_networkManager.IsHost && _networkManager.ConnectedClientsIds.Contains(id))
                _networkManager.DisconnectClient(id);
        if (changed)
        {
            ApplyHostRoster();
            NotifyDepartures(previous);
            _hasPendingSnapshot = true;
        }
    }

    private void RegisterMessageHandlers()
    {
        var manager = _networkManager.CustomMessagingManager;
        if (manager == null || ReferenceEquals(manager, _messageManager)) return;
        UnregisterMessageHandlers();
        _messageManager = manager;
        if (IsHost)
        {
            manager.RegisterNamedMessageHandler(ReadyMessage, HandleReady);
            manager.RegisterNamedMessageHandler(PlayerNameRequestMessage, HandlePlayerNameRequest);
            _registeredMessage = ReadyMessage;
            if (_voiceSync != null)
            {
                manager.RegisterNamedMessageHandler(VoiceMessage, HandleVoiceRequest);
                _isVoiceHandlerRegistered = true;
                if (_voiceSync.HasSpawner)
                {
                    manager.RegisterNamedMessageHandler(PlacementAckMessage, HandlePlacementAck);
                    _registeredPlacementMessage = PlacementAckMessage;
                }
            }
        }
        else
        {
            manager.RegisterNamedMessageHandler(SnapshotMessage, ReceiveSnapshot);
            manager.RegisterNamedMessageHandler(PlayerNameResponseMessage, HandlePlayerNameResponse);
            _registeredMessage = SnapshotMessage;
            if (_voiceSync != null)
            {
                manager.RegisterNamedMessageHandler(VoiceFeedbackMessage, ReceiveVoiceFeedback);
                manager.RegisterNamedMessageHandler(PresentationMessage, ReceivePresentationEvent);
                _isPresentationHandlerRegistered = true;
            }
            if (_voiceSync != null && _voiceSync.HasSpawner)
            {
                manager.RegisterNamedMessageHandler(PlacementMessage, HandlePlacement);
                _registeredPlacementMessage = PlacementMessage;
            }
        }
        RegisterLoudHandlers(manager);
    }

    private void UnregisterMessageHandlers()
    {
        if (_messageManager == null) return;
        if (_registeredMessage == ReadyMessage) _messageManager.UnregisterNamedMessageHandler(PlayerNameRequestMessage);
        else if (_registeredMessage == SnapshotMessage) _messageManager.UnregisterNamedMessageHandler(PlayerNameResponseMessage);
        if (_registeredMessage != null) _messageManager.UnregisterNamedMessageHandler(_registeredMessage);
        if (_isVoiceHandlerRegistered) _messageManager.UnregisterNamedMessageHandler(VoiceMessage);
        _isVoiceHandlerRegistered = false;
        if (_isPresentationHandlerRegistered)
        {
            _messageManager.UnregisterNamedMessageHandler(VoiceFeedbackMessage);
            _messageManager.UnregisterNamedMessageHandler(PresentationMessage);
        }
        _isPresentationHandlerRegistered = false;
        UnregisterLoudHandlers();
        if (_registeredPlacementMessage != null) _messageManager.UnregisterNamedMessageHandler(_registeredPlacementMessage);
        _registeredPlacementMessage = null;
        _messageManager = null;
        _registeredMessage = null;
    }

    // ---- ランダム配置の握手 ----

    private bool HasPlacement => _voiceSync != null && _voiceSync.HasSpawner;

    /// <summary>ゲスト: 配置計画を検証して保持する。認識の準備を始め、整ったらAckを返す。</summary>
    private void HandlePlacement(ulong senderId, FastBufferReader reader)
    {
        if (IsHost || !_hasConnection || senderId != NetworkManager.ServerClientId || !HasPlacement ||
            !GimmickPlacementMessage.TryReadPlan(ref reader, out GimmickPlacementPlan plan)) return;
        if (plan.RoundId < RoundId) return;
        Debug.Log("[ランダム配置] 配置を受信しました: round " + plan.RoundId + " / " + plan.Items.Count + " 個", this);
        string error;
        bool isValid = _voiceSync.ValidatePlan(plan, out error);
        if (isValid && plan.Layout != null && plan.Layout.SectionCount != RuleSettings.SectionCount)
        {
            isValid = false;
            error = "ルール設定と区間数が一致しません";
        }
        if (!isValid)
        {
            Debug.LogWarning("[ランダム配置] 受信した配置を使えません: " + error, this);
            StatusMessage = "配置を受け取れませんでした: " + error;
            _pendingPlan = null;
            SendPlacementAck(plan.RoundId, false, error);
            return;
        }
        _pendingPlan = plan;
        _plannedRoster = _lastSnapshot?.Members ?? JoinedMembers;
        _plannedRosterRound = plan.RoundId;
        _isPlanAcked = false;
        if (_voiceSync.WaitsForRecognizer) _voiceSync.WarmUpRecognizer();
    }

    private void SendPlacementAckWhenReady()
    {
        if (_pendingPlan == null || _isPlanAcked || _messageManager == null ||
            (_voiceSync.WaitsForRecognizer && !_voiceSync.IsRecognizerReady)) return;
        SendPlacementAck(_pendingPlan.RoundId, true, null);
        _isPlanAcked = true;
        Debug.Log("[ランダム配置] 準備完了をホストへ送信しました", this);
    }

    private void SendPlacementAck(ulong roundId, bool ok, string reason)
    {
        if (_messageManager == null) return;
        var writer = new FastBufferWriter(GimmickPlacementMessage.AckBufferSize, Allocator.Temp);
        try
        {
            if (!GimmickPlacementMessage.TryWriteAck(ref writer, roundId, ok, reason)) return;
            _messageManager.SendNamedMessage(PlacementAckMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>ホスト: ゲストの受信確認を集める。</summary>
    private void HandlePlacementAck(ulong senderId, FastBufferReader reader)
    {
        if (!IsHost || senderId == NetworkManager.ServerClientId || !_members.ContainsKey(senderId) ||
            _awaitingPlacementRound == 0 ||
            !GimmickPlacementMessage.TryReadAck(ref reader, out ulong roundId, out bool ok, out string reason) ||
            roundId != _awaitingPlacementRound) return;
        if (ok)
        {
            _placementAcks.Add(senderId);
            return;
        }
        Debug.LogWarning("[ランダム配置] ゲストが配置を拒否しました: ID " + senderId + " / " + reason, this);
        _placementRejects[senderId] = reason;
    }

    private bool IsPlacementReady()
    {
        if (_voiceSync.WaitsForRecognizer && !_voiceSync.IsRecognizerReady) return false;
        foreach (ulong id in _members.Keys)
        {
            if (id != NetworkManager.ServerClientId && !_placementAcks.Contains(id)) return false;
        }
        return true;
    }

    /// <summary>
    /// ホスト: roundId のプレイ用に配置を抽選して送り、全員の準備(計画の受信・音声認識)を待つ。
    /// 成功すると _pendingPlan に計画が残る。失敗したら理由を返し、準備した認識は止める。
    /// </summary>
    private async Task<(bool ok, string error)> PreparePlacementAsync(ulong roundId, int generation)
    {
        var colorSlots = _colorSlots.Values.Distinct().OrderBy(slot => slot).ToList();
        GimmickPlacementPlan plan;
        string error;
#if UNITY_EDITOR
        bool generated = IsSoloMode
            ? TryGenerateSoloPlan(colorSlots, roundId, out plan, out error)
            : _voiceSync.TryGeneratePlan(colorSlots, RuleSettings.SectionCount, RuleSettings.Difficulty, roundId, out plan, out error);
#else
        bool generated = _voiceSync.TryGeneratePlan(colorSlots, RuleSettings.SectionCount, RuleSettings.Difficulty, roundId, out plan, out error);
#endif
        if (!generated) return (false, "配置を決められません: " + error);

        // 配置通知より前に、確定した参加者名を全端末へ送る。
        _plannedRoster = JoinedMembers;
        _plannedRosterRound = roundId;
        SendSnapshot();
        _pendingPlan = plan;
        _awaitingPlacementRound = roundId;
        _placementAcks.Clear();
        _placementRejects.Clear();
#if UNITY_EDITOR
        if (IsSoloMode) return await PrepareSoloPlacementAsync(generation);
#endif
        if (_voiceSync.WaitsForRecognizer) _voiceSync.WarmUpRecognizer();
        var recipients = _members.Keys.Where(id => id != NetworkManager.ServerClientId &&
            _networkManager.ConnectedClientsIds.Contains(id)).ToList();
        if (recipients.Count > 0)
        {
            var writer = new FastBufferWriter(GimmickPlacementMessage.PlanBufferSize, Allocator.Temp);
            try
            {
                if (!GimmickPlacementMessage.TryWritePlan(ref writer, plan))
                {
                    FailPlacement();
                    return (false, "配置を送信できません");
                }
                _messageManager.SendNamedMessage(PlacementMessage, recipients, writer, NetworkDelivery.ReliableSequenced);
            }
            finally
            {
                writer.Dispose();
            }
        }

        float deadline = Time.unscaledTime + PlacementTimeout;
        while (!IsPlacementReady())
        {
            if (this == null || generation != _roomGeneration || !IsHost || _isEnding) return (false, "中断しました");
            if (Time.unscaledTime > deadline || _placementRejects.Count > 0)
            {
                string missing = DescribeMissingPlacement();
                FailPlacement();
                Debug.LogWarning("[ランダム配置] 準備が完了しませんでした: " + missing, this);
                return (false, "全員の音声認識の準備が完了しませんでした(" + missing + ")。もう一度お試しください。");
            }
            await Task.Yield();
        }

        _awaitingPlacementRound = 0;
        return (true, null);
    }

    // 準備が整っていない相手を示す（原因の切り分け用）。
    private string DescribeMissingPlacement()
    {
        var missing = new List<string>();
        if (_voiceSync.WaitsForRecognizer && !_voiceSync.IsRecognizerReady) missing.Add("ホストの音声認識");
        foreach (KeyValuePair<ulong, RunnerSyncSnapshot.Member> pair in _members)
        {
            if (pair.Key == NetworkManager.ServerClientId || _placementAcks.Contains(pair.Key)) continue;
            string name = pair.Value.PlayerName.ToString();
            missing.Add(_placementRejects.TryGetValue(pair.Key, out string reason)
                ? name + "が配置を拒否: " + reason
                : name + "の応答なし");
        }
        return string.Join("、", missing);
    }

    private void FailPlacement()
    {
        _pendingPlan = null;
        _plannedRoster = null;
        _plannedRosterRound = 0;
        _awaitingPlacementRound = 0;
        _placementAcks.Clear();
        _placementRejects.Clear();
        _voiceSync.CancelWarmUp();
    }

    /// <summary>ゲスト: 保持している計画を、そのプレイが始まったときに適用する。</summary>
    private void ApplyPendingPlacement(RunnerSyncSnapshot snapshot)
    {
        if (_pendingPlan == null) return;
        if (_pendingPlan.RoundId < snapshot.RoundId)
        {
            _pendingPlan = null;
            return;
        }
        if (!snapshot.IsStarted || _pendingPlan.RoundId != snapshot.RoundId) return;
        _voiceSync.ApplyPlan(_pendingPlan);
        _pendingPlan = null;
    }

    private void HandleReady(ulong senderId, FastBufferReader reader)
    {
        if (!IsHost || senderId == NetworkManager.ServerClientId || !_members.ContainsKey(senderId) ||
            !_networkManager.ConnectedClientsIds.Contains(senderId)) return;
        if (!reader.TryBeginRead(2)) return;
        reader.ReadValueSafe(out byte version);
        reader.ReadValueSafe(out byte index);
        if (version != 2 || reader.Position != reader.Length || !TryApplyRunMotion(senderId, index)) return;
        if (_readyClients.Add(senderId)) _hasPendingSnapshot = true;
    }

    // 既存の参加準備メッセージに選択番号を載せる。送信者IDはホスト側で確定する。
    private bool SendLocalRunMotion(int index)
    {
        if (IsHost || !_hasConnection || _messageManager == null ||
            index < 0 || index >= UserSettingsStore.RunMotionCount) return false;
        using (var writer = new FastBufferWriter(2, Allocator.Temp))
        {
            writer.WriteValueSafe((byte)2);
            writer.WriteValueSafe((byte)index);
            _messageManager.SendNamedMessage(ReadyMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
        }
        _nextReadyTime = Time.unscaledTime + ReadyInterval;
        return true;
    }

    private bool TryApplyRunMotion(ulong clientId, int index)
    {
        if (!IsHost || _isStarted || _isStarting || _isEnding ||
            index < 0 || index >= UserSettingsStore.RunMotionCount ||
            !_members.TryGetValue(clientId, out var data)) return false;
        if (data.RunMotion == index) return true;
        data.RunMotion = (byte)index;
        _members[clientId] = data;
        if (TryGetMember(clientId, out RunnerMember member))
            member.GetComponent<RunnerAnimation>()?.SetRunMotion(index);
        _hasPendingSnapshot = true;
        return true;
    }

    public bool TryGetMember(ulong clientId, out RunnerMember member) =>
        _localMembers.TryGetValue(clientId, out member) && member != null;

    /// <summary>ホスト自身も、ゲストと同じ発話番号・話者判定を通る。</summary>
    public bool SendVoiceRequest(ulong sequence, string word, float passion)
    {
        int session = VoskKeywordRecognizer.LatencySession;
        using var profile = session != 0 ? SendVoice.Auto() : default;
#if UNITY_EDITOR
        if (IsSoloMode)
            return !_isStarting && ProcessVoiceRequest(_soloSpeakerId, sequence, word, RunnerVoiceRequest.ClampPassion(passion));
#endif
        if (_voiceSync == null || !_hasConnection || !CanAcceptVoiceInput || _isEnding ||
            _networkManager == null || !_networkManager.IsConnectedClient || _networkManager.ShutdownInProgress ||
            !TryGetMember(LocalClientId, out _) || !RunnerVoiceRequest.IsValid(sequence, word, passion)) return false;
        if (IsHost) return ProcessVoiceRequest(LocalClientId, sequence, word, RunnerVoiceRequest.ClampPassion(passion));
        if (!HasSnapshot || _messageManager == null) return false;
        var writer = new FastBufferWriter(RunnerVoiceRequest.BufferSize, Allocator.Temp);
        try
        {
            if (!RunnerVoiceRequest.TryWrite(ref writer, RoundId, sequence, word, passion)) return false;
            if (session != 0)
            {
                _latencySendTicks = Stopwatch.GetTimestamp();
                _latencySendRound = RoundId;
                _latencySendSequence = sequence;
                _latencySendGeneration = _roomGeneration;
                _latencySendSession = session;
            }
            _messageManager.SendNamedMessage(VoiceMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
            if (session != 0)
                Debug.Log($"[音声遅延] 送信 round={RoundId} client={LocalClientId} seq={sequence} word={word}", this);
            return true;
        }
        finally
        {
            writer.Dispose();
        }
    }

    private void HandleVoiceRequest(ulong senderId, FastBufferReader reader)
    {
        if (!IsHost || senderId == NetworkManager.ServerClientId ||
            !RunnerVoiceRequest.TryRead(ref reader, out ulong roundId, out ulong sequence, out string word, out float passion)) return;
        if (roundId != RoundId)
        {
            Debug.Log("[発話同期] 前回または異なるプレイの発話を拒否", this);
            return;
        }
        ProcessVoiceRequest(senderId, sequence, word, passion);
    }

    private bool ProcessVoiceRequest(ulong clientId, ulong sequence, string word, float passion)
    {
        if (_voiceSync == null || !IsHost || !CanAcceptVoiceInput || _isEnding ||
            !IsVoiceSenderConnected(clientId) || !_readyClients.Contains(clientId) ||
            !TryGetMember(clientId, out RunnerMember speaker)) return false;
        int session = VoskKeywordRecognizer.LatencySession;
        long start = session != 0 ? Stopwatch.GetTimestamp() : 0;
        bool changed = _voiceSync.ProcessRequest(clientId, sequence, word, passion, speaker, out var feedback);
        if (feedback.Sequence != 0) SendVoiceFeedback(clientId, feedback);
        long end = session != 0 ? Stopwatch.GetTimestamp() : 0;
        if (changed)
        {
            _hasPendingSnapshot = true;
            _latencyJudgeTicks = end;
            _latencyJudgeSession = session;
        }
        if (session != 0)
            Debug.Log($"[音声遅延] ホスト判定 round={RoundId} client={clientId} seq={sequence} word={word} " +
                $"changed={changed} judge={VoskKeywordRecognizer.Milliseconds(end - start):F1}ms", this);
        return changed;
    }

    // 発話結果は本人だけに返す。既存の進捗スナップショットには混ぜない。
    internal void SendVoiceFeedback(ulong clientId, RunnerVoiceFeedback feedback)
    {
        if (!IsHost || !IsPlaying || _isEnding || feedback.RoundId != RoundId || _voiceSync == null) return;
        if (clientId == LocalClientId)
        {
            _voiceSync.ApplyVoiceFeedback(feedback);
            return;
        }
#if UNITY_EDITOR
        if (IsSoloMode) return;
#endif
        if (_messageManager == null || !IsVoiceSenderConnected(clientId)) return;
        var writer = new FastBufferWriter(RunnerVoiceFeedback.BufferSize, Allocator.Temp);
        try
        {
            feedback.Write(ref writer);
            _messageManager.SendNamedMessage(VoiceFeedbackMessage, clientId, writer, NetworkDelivery.ReliableSequenced);
        }
        finally { writer.Dispose(); }
    }

    private void ReceiveVoiceFeedback(ulong senderId, FastBufferReader reader)
    {
        if (IsHost || !_hasConnection || !IsPlaying || _isEnding || _voiceSync == null ||
            senderId != NetworkManager.ServerClientId ||
            !RunnerVoiceFeedback.TryRead(ref reader, out var feedback) || feedback.RoundId != RoundId) return;
        _voiceSync.ApplyVoiceFeedback(feedback);
    }

    private bool IsVoiceSenderConnected(ulong clientId)
    {
#if UNITY_EDITOR
        if (IsSoloMode) return _members.ContainsKey(clientId);
#endif
        return !_networkManager.ShutdownInProgress && _networkManager.ConnectedClientsIds.Contains(clientId);
    }

    /// <summary>ロビーから自身の名前を登録する。ホストもゲストもホストの検証を経由する。</summary>
    public async Task<bool> TryRegisterLocalNameAsync(string name)
    {
        if (!CanEditPlayerName) return false;
        PlayerNameError = "";
        if (!SpeechVocabularyRegistry.IsPlayerName(name))
        {
            PlayerNameError = "名前はひらがな1～4文字で入力してください。";
            return false;
        }

        int generation = _roomGeneration;
        ulong clientId = LocalClientId;
        _nameRequestRunning = true;
        try
        {
            (bool ok, string error) result;
            if (IsHost) result = await ValidateAndSetNameAsync(clientId, name);
            else
            {
                if (_messageManager == null) return false;
                ulong requestId = ++_nameRequestSequence;
                var reply = new TaskCompletionSource<(bool ok, string error)>();
                _nameReply = reply;
                SendNameMessage(PlayerNameRequestMessage, NetworkManager.ServerClientId, requestId, false, name);
                Task completed = await Task.WhenAny(reply.Task, Task.Delay(30000));
                result = completed == reply.Task ? await reply.Task : (false, "登録の応答がありません。再度お試しください。");
            }
            if (this == null || generation != _roomGeneration) return false;
            PlayerNameError = result.error;
            return result.ok;
        }
        catch (Exception exception)
        {
            if (this != null && generation == _roomGeneration)
            {
                PlayerNameError = "名前を登録できませんでした。";
                Debug.LogWarning("[名前登録] " + exception.Message, this);
            }
            return false;
        }
        finally
        {
            if (this != null && generation == _roomGeneration)
            {
                _nameRequestRunning = false;
                _nameReply = null;
            }
        }
    }

    private async Task AssignDefaultPlayerNameAsync(ulong clientId)
    {
        int generation = _roomGeneration;
        int joinNumber = _members[clientId].JoinNumber;
        Task previous = _defaultNameAssignments;
        try
        {
            // 名簿を反映してから、参加順に名前の検証・確定を行う。
            await Task.Yield();
            await previous;
            foreach (string name in DefaultPlayerNames)
            {
                if (this == null || generation != _roomGeneration || !IsHost ||
                    _isStarted || _isStarting || _isEnding ||
                    !_members.TryGetValue(clientId, out var member) || member.JoinNumber != joinNumber ||
                    !_pendingDefaultNames.Contains(clientId)) return;
                if (SpeechVocabularyRegistry.IsPlayerName(member.PlayerName.ToString())) return;

                // 使用済み・固定語彙と重複する名前はVosk検証の前に除外する。
                if (!_voiceSync.Vocabulary.CanSetPlayerName(clientId, name, out _)) continue;
                var result = await ValidateAndSetNameAsync(clientId, name, true);
                if (result.ok) return;
            }
        }
        catch (Exception exception)
        {
            if (this != null && generation == _roomGeneration)
                Debug.LogWarning("[名前登録] 自動割り当て: " + exception.Message, this);
        }
        finally
        {
            if (this != null && generation == _roomGeneration &&
                _members.TryGetValue(clientId, out var member) && member.JoinNumber == joinNumber)
                _pendingDefaultNames.Remove(clientId);
        }
    }

    private async Task<(bool ok, string error)> ValidateAndSetNameAsync(ulong clientId, string name, bool isDefault = false)
    {
        if (!IsHost || _voiceSync == null || _isStarted || _isStarting || _isEnding ||
            !_members.ContainsKey(clientId) || _pendingNameChecks.ContainsKey(clientId) ||
            (!isDefault && _pendingDefaultNames.Contains(clientId)))
            return (false, "現在は名前を登録できません。");
        if (!_voiceSync.Vocabulary.CanSetPlayerName(clientId, name, out string error)) return (false, error);
        int generation = _roomGeneration;
        ulong checkId = ++_nameCheckSequence;
        _pendingNameChecks.Add(clientId, checkId);
        try
        {
            bool valid;
            try { valid = await _voiceSync.CanRegisterWordAsync(name); }
            catch (Exception exception)
            {
                if (this != null && generation == _roomGeneration)
                    Debug.LogWarning("[名前登録] Vosk語彙検証: " + exception.Message, this);
                return (false, "音声認識モデルを確認できませんでした。");
            }
            if (this == null || generation != _roomGeneration || !IsHost ||
                _isStarted || _isStarting || _isEnding || !_members.TryGetValue(clientId, out var data) ||
                !_pendingNameChecks.TryGetValue(clientId, out ulong current) || current != checkId)
                return (false, "登録を中断しました。");
            if (!valid) return (false, "音声認識に登録できない名前です。");
            // 非同期検証中の他の登録も含めて、確定時に再検証する。
            if (!_voiceSync.Vocabulary.TrySetPlayerName(clientId, name, out error)) return (false, error);
            data.PlayerName = new FixedString64Bytes(name);
            _members[clientId] = data;
            var identity = _localMembers[clientId].GetComponent<RunnerIdentity>();
            identity.SetPlayerName(name);
            identity.gameObject.name = name;
            _leaderSwitch.RefreshNetworkIdentities(_members.Values.OrderBy(member => member.JoinNumber)
                .Select(member => _localMembers[member.ClientId]).ToArray());
            _hasPendingSnapshot = true;
            SendSnapshot();
            return (true, "");
        }
        finally
        {
            if (this != null && generation == _roomGeneration &&
                _pendingNameChecks.TryGetValue(clientId, out ulong current) && current == checkId)
                _pendingNameChecks.Remove(clientId);
        }
    }

    private void SendNameMessage(string message, ulong recipient, ulong requestId, bool success, string text)
    {
        if (_messageManager == null) return;
        var writer = new FastBufferWriter(RunnerPlayerNameMessage.BufferSize, Allocator.Temp);
        try
        {
            RunnerPlayerNameMessage.Write(ref writer, requestId, success, text);
            _messageManager.SendNamedMessage(message, recipient, writer, NetworkDelivery.ReliableSequenced);
        }
        finally { writer.Dispose(); }
    }

    private async void HandlePlayerNameRequest(ulong senderId, FastBufferReader reader)
    {
        if (!IsHost || senderId == NetworkManager.ServerClientId ||
            !_members.ContainsKey(senderId) || !_readyClients.Contains(senderId) ||
            !RunnerPlayerNameMessage.TryRead(ref reader, out ulong requestId, out bool _, out string name)) return;
        int generation = _roomGeneration;
        try
        {
            var result = await ValidateAndSetNameAsync(senderId, name);
            if (this != null && generation == _roomGeneration && IsHost && _members.ContainsKey(senderId))
                SendNameMessage(PlayerNameResponseMessage, senderId, requestId, result.ok, result.error);
        }
        catch (Exception exception)
        {
            if (this != null && generation == _roomGeneration)
                Debug.LogWarning("[名前登録] " + exception.Message, this);
        }
    }

    private void HandlePlayerNameResponse(ulong senderId, FastBufferReader reader)
    {
        if (IsHost || senderId != NetworkManager.ServerClientId ||
            !RunnerPlayerNameMessage.TryRead(ref reader, out ulong requestId, out bool success, out string error) ||
            requestId != _nameRequestSequence) return;
        _nameReply?.TrySetResult((success, error));
    }

    private void CreateMember(ulong clientId)
    {
        if (_members.ContainsKey(clientId)) return;
        int colorSlot = -1;
        for (int i = 0; i < _session.MaxPlayers; i++)
        {
            if (_colorSlots.ContainsValue(i)) continue;
            colorSlot = i;
            break;
        }
        if (colorSlot < 0 || !_leaderSwitch.TryGetColorEntry(colorSlot, out Color color, out string callWord)) return;
        int joinNumber = ++_nextJoinNumber;
        var data = new RunnerSyncSnapshot.Member
        {
            ClientId = clientId, JoinNumber = joinNumber, Color = color,
            PlayerName = new FixedString64Bytes(_voiceSync != null ? $"未登録{joinNumber}" : $"プレイヤー{joinNumber}"), CallWord = new FixedString64Bytes(callWord),
            RunMotion = (byte)(clientId == NetworkManager.ServerClientId ? UserSettingsStore.LoadRunMotion() : 0)
        };
        _members.Add(clientId, data);
        _colorSlots.Add(clientId, colorSlot);
        CreateLocalMember(data);
        if (clientId == NetworkManager.ServerClientId) _readyClients.Add(clientId);
        if (_voiceSync != null)
        {
            _pendingDefaultNames.Add(clientId);
            _defaultNameAssignments = AssignDefaultPlayerNameAsync(clientId);
        }
    }

    private void CreateLocalMember(RunnerSyncSnapshot.Member data)
    {
        RunnerMember member = Instantiate(_runnerPrefab, _train.transform, false);
        RunnerIdentity identity = member.GetComponent<RunnerIdentity>();
        identity.SetPlayerName(data.PlayerName.ToString());
        identity.Assign(data.Color, data.CallWord.ToString());
        member.gameObject.name = identity.PlayerName;
        _localMembers.Add(data.ClientId, member);
        member.GetComponent<RunnerAnimation>()?.SetRunMotion(data.RunMotion);
        // 自分のキャラクターにだけ頭上の△マークを付ける。
        if (data.ClientId == LocalClientId) LocalPlayerMarker.Attach(member);
    }

    private void RemoveMember(ulong clientId)
    {
        _members.Remove(clientId);
        _startCondition.Remove(clientId);
        _pendingDefaultNames.Remove(clientId);
        _pendingNameChecks.Remove(clientId);
        _voiceSync?.Vocabulary.RemovePlayerName(clientId);
        _colorSlots.Remove(clientId);
        _readyClients.Remove(clientId);
        _lastLoudSequenceByClient.Remove(clientId);
        _lastLoudTimeByClient.Remove(clientId);
        if (_localMembers.TryGetValue(clientId, out RunnerMember member))
        {
            _localMembers.Remove(clientId);
            if (member != null)
            {
                member.gameObject.SetActive(false);
                Destroy(member.gameObject);
            }
        }
    }

    private void ApplyHostRoster()
    {
        var joined = _members.Values.OrderBy(data => data.JoinNumber).Select(data => _localMembers[data.ClientId]).ToList();
        // 既存の相対順序を維持し、新規参加者だけを末尾に加える。
        var order = _train.Order.Where(joined.Contains).ToList();
        foreach (RunnerMember member in joined)
            if (!order.Contains(member)) order.Add(member);
        _leaderSwitch.RefreshNetworkIdentities(joined);
        _train.ApplyNetworkRoster(joined, order, _train.Order.Count == 0);
        if (CanAcceptVoiceInput && _members.Count >= MinPlayers)
            _voiceSync?.RefreshRoster(JoinedMembers);
    }

    private void NotifyDepartures(IReadOnlyList<RunnerSyncSnapshot.Member> previous)
    {
        if (previous == null || _members.Count < MinPlayers || _isEnding) return;
        foreach (var member in previous)
        {
            if (_members.ContainsKey(member.ClientId)) continue;
            string name = member.PlayerName.ToString();
            if (string.IsNullOrWhiteSpace(name)) name = member.CallWord.ToString();
            PlayerDeparted?.Invoke(name, _members.Count);
        }
    }

#if UNITY_EDITOR
    /// <summary>ソロ検証専用。実通信を使わずゲストの退出を再現する。</summary>
    public bool TryRemoveSoloGuest(ulong clientId)
    {
        if (!IsSoloMode || !IsHost || !CanAcceptVoiceInput || _isStarting ||
            clientId == NetworkManager.ServerClientId || !_members.ContainsKey(clientId)) return false;
        var previous = JoinedMembers;
        RemoveMember(clientId);
        _connectionOrder.Remove(clientId);
        if (_soloSpeakerId == clientId) TrySelectSoloSpeaker(NetworkManager.ServerClientId);
        ApplyHostRoster();
        NotifyDepartures(previous);
        if (_members.Count < MinPlayers)
        {
            ResetHostLobby();
            RestoreSoloTimeScale();
        }
        _hasPendingSnapshot = true;
        return true;
    }
#endif

    private RunnerSyncSnapshot BuildSnapshot()
    {
        var ordered = new List<RunnerSyncSnapshot.Member>(_members.Count);
        foreach (RunnerMember member in _train.Order)
        {
            foreach (var pair in _localMembers)
            {
                if (pair.Value != member) continue;
                ordered.Add(_members[pair.Key]);
                break;
            }
        }
        byte startVoiceMask = 0;

        if (IsAwaitingStartVoice)
        {
            for (int i = 0; i < ordered.Count; i++)
            {
                if (_startCondition.HasSpoken(ordered[i].ClientId))
                    startVoiceMask |= (byte)(1 << i);
            }
        }
        return new RunnerSyncSnapshot(++_revision, _train.DistanceTravelled, _train.IsStopped, _isStarted, ordered.ToArray(),
            _voiceSync != null ? _voiceSync.OpenedObstacleMask : 0UL,
            RoundId, _gameSync != null ? _gameSync.State : RunnerGameSync.Phase.Waiting,
            _gameSync != null ? _gameSync.MonsterGap : 0f,
            _gameSync != null ? _gameSync.MonsterElapsed : 0f,
            _gameSync != null ? _gameSync.MonsterSpeed : 0f,
            _gameSync != null && _gameSync.HasCaught,
            _voiceSync != null ? _voiceSync.GetProgress() : null,
            _gameSync != null ? _gameSync.MonsterArrivalTime : 0f, RuleSettings, (byte)StartVoiceCount, startVoiceMask,
            _gameSync != null ? _gameSync.GoalDoorState : (byte)0,
            _gameSync != null ? (byte)Mathf.Min(_gameSync.GoalVoiceCount, _members.Count) : (byte)0,
            _gameSync != null ? (byte)(_gameSync.GoalVoiceMask & _colorSlots.Values.Aggregate(0, (mask, slot) => mask | (1 << slot))) : (byte)0);
    }

    // 同じラウンド内の先頭交代・突破だけをログ対象とする。
    private static bool HasVoiceStateChange(RunnerSyncSnapshot previous, RunnerSyncSnapshot next)
    {
        return previous != null && previous.RoundId == next.RoundId && previous.IsStarted && next.IsStarted &&
            (previous.OpenedObstacleMask != next.OpenedObstacleMask ||
             (previous.Members.Count > 0 && next.Members.Count > 0 &&
              previous.Members[0].ClientId != next.Members[0].ClientId));
    }

    private void SendSnapshot()
    {
        int session = VoskKeywordRecognizer.LatencySession;
        using var profile = session != 0 ? SendState.Auto() : default;
        if (!IsHost || _isEnding || _members.Count == 0 || _messageManager == null) return;
        RunnerSyncSnapshot snapshot = BuildSnapshot();
        bool voiceChanged = session != 0 && HasVoiceStateChange(_lastSnapshot, snapshot);
        _lastSnapshot = snapshot;
        _hasPendingSnapshot = false;
        _nextSendTime = Time.unscaledTime + SendInterval;
        var recipients = _readyClients.Where(id => id != NetworkManager.ServerClientId && _networkManager.ConnectedClientsIds.Contains(id)).ToList();
        if (recipients.Count == 0)
        {
            _voiceSync?.ClearFinalProgress();
            _latencyJudgeTicks = 0;
            return;
        }
        long sendStart = voiceChanged ? Stopwatch.GetTimestamp() : 0;
        var writer = new FastBufferWriter(RunnerSyncSnapshot.BufferSize, Allocator.Temp);
        try
        {
            snapshot.Write(ref writer);
            _messageManager.SendNamedMessage(SnapshotMessage, recipients, writer, NetworkDelivery.ReliableSequenced);
            _voiceSync?.ClearFinalProgress();
            if (voiceChanged)
            {
                double waitMs = _latencyJudgeTicks == 0 || _latencyJudgeSession != session ? -1 :
                    VoskKeywordRecognizer.Milliseconds(sendStart - _latencyJudgeTicks);
                Debug.Log($"[音声遅延] 状態送信 round={snapshot.RoundId} rev={snapshot.Revision} " +
                    $"mask={snapshot.OpenedObstacleMask:X} leader={snapshot.Members[0].ClientId} " +
                    $"judgeToSend={waitMs:F1}ms send={VoskKeywordRecognizer.Milliseconds(Stopwatch.GetTimestamp() - sendStart):F1}ms", this);
            }
            _latencyJudgeTicks = 0;
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>ホスト確定の一度きりの演出を既存スナップショットと同じ信頼性付き順序で送信する。</summary>
    public void SendPresentationEvent(RunnerGimmickPresentationEvent presentationEvent)
    {
        if (!IsHost || !IsPlaying || _isEnding || _messageManager == null ||
            presentationEvent.RoundId != RoundId) return;
        var recipients = _readyClients.Where(id => id != NetworkManager.ServerClientId &&
            _networkManager.ConnectedClientsIds.Contains(id)).ToList();
        if (recipients.Count == 0) return;
        var writer = new FastBufferWriter(RunnerGimmickPresentationEvent.BufferSize, Allocator.Temp);
        try
        {
            presentationEvent.Write(ref writer);
            _messageManager.SendNamedMessage(PresentationMessage, recipients, writer, NetworkDelivery.ReliableSequenced);
        }
        finally { writer.Dispose(); }
    }

    private void ReceivePresentationEvent(ulong senderId, FastBufferReader reader)
    {
        if (IsHost || !_hasConnection || _voiceSync == null || senderId != NetworkManager.ServerClientId ||
            !RunnerGimmickPresentationEvent.TryRead(ref reader, out var item) || item.RoundId < RoundId) return;
        // ラウンド開始のスナップショット・配置計画を先に反映してから再生する。
        if (_lastSnapshot == null || !_lastSnapshot.IsStarted || _lastSnapshot.RoundId != item.RoundId ||
            RoundId != item.RoundId)
        {
            _pendingPresentationEvents.Add(item);
            return;
        }
        _voiceSync.ApplyPresentationEvent(item);
    }

    private void ApplyPendingPresentationEvents(RunnerSyncSnapshot snapshot)
    {
        if (_voiceSync == null) return;
        for (int i = 0; i < _pendingPresentationEvents.Count;)
        {
            var item = _pendingPresentationEvents[i];
            if (item.RoundId > snapshot.RoundId || (item.RoundId == snapshot.RoundId && !snapshot.IsStarted))
            { i++; continue; }
            _pendingPresentationEvents.RemoveAt(i);
            if (item.RoundId == snapshot.RoundId) _voiceSync.ApplyPresentationEvent(item);
        }
    }

    private void ReceiveSnapshot(ulong senderId, FastBufferReader reader)
    {
        int session = VoskKeywordRecognizer.LatencySession;
        using var profile = session != 0 ? ReceiveState.Auto() : default;
        long receiveStart = session != 0 ? Stopwatch.GetTimestamp() : 0;
        if (IsHost || !_hasConnection || senderId != NetworkManager.ServerClientId ||
            !RunnerSyncSnapshot.TryRead(ref reader, _session.MaxPlayers, out RunnerSyncSnapshot snapshot)) return;
        if (!snapshot.Members.Any(member => member.ClientId == LocalClientId)) return;
        if (_voiceSync != null ? !_voiceSync.IsValidMask(snapshot.OpenedObstacleMask) : snapshot.OpenedObstacleMask != 0) return;
        if (_voiceSync != null ? !_voiceSync.IsValidProgress(snapshot.GimmickProgress) : snapshot.GimmickProgress.Count != 0) return;
        if ((_gameSync == null) != (snapshot.RoundId == 0)) return;
        if (_lastSnapshot != null)
        {
            if (snapshot.Revision <= _lastSnapshot.Revision || snapshot.RoundId < _lastSnapshot.RoundId) return;
            // 同じラウンドのプレイ中は確定済みの設定を変えない。
            // ロビーへの復帰を挟んだ新ラウンドは新しい設定を受理する。
            if (snapshot.RoundId == _lastSnapshot.RoundId && _lastSnapshot.IsStarted && snapshot.IsStarted &&
                !_lastSnapshot.RuleSettings.Equals(snapshot.RuleSettings)) return;
            // 同じプレイの巻き戻りと、確定済みの結果の変更を禁止する。
            if (snapshot.RoundId == _lastSnapshot.RoundId &&
                ((_lastSnapshot.OpenedObstacleMask & ~snapshot.OpenedObstacleMask) != 0 ||
                (_isStarted && !snapshot.IsStarted) || snapshot.Distance < _lastSnapshot.Distance ||
                (_lastSnapshot.GamePhase == RunnerGameSync.Phase.Playing &&
                    snapshot.GamePhase == RunnerGameSync.Phase.AwaitingVoice) ||
                ((_lastSnapshot.GamePhase == RunnerGameSync.Phase.Cleared ||
                  _lastSnapshot.GamePhase == RunnerGameSync.Phase.Failed) &&
                 snapshot.GamePhase != _lastSnapshot.GamePhase))) return;
        }
        bool voiceChanged = session != 0 && HasVoiceStateChange(_lastSnapshot, snapshot);
        ApplySnapshot(snapshot);
        if (voiceChanged)
        {
            long applied = Stopwatch.GetTimestamp();
            double candidateMs = _latencySendTicks != 0 && _latencySendSession == session && _latencySendRound == snapshot.RoundId &&
                _latencySendGeneration == _roomGeneration ?
                VoskKeywordRecognizer.Milliseconds(applied - _latencySendTicks) : -1;
            // 通信形式は変えないため、直近の自分の発話との対応は候補にとどめる。
            if (candidateMs > 5000) candidateMs = -1;
            ulong candidateSequence = candidateMs < 0 ? 0UL : _latencySendSequence;
            Debug.Log($"[音声遅延] 状態反映 round={snapshot.RoundId} rev={snapshot.Revision} " +
                $"mask={snapshot.OpenedObstacleMask:X} leader={snapshot.Members[0].ClientId} " +
                $"apply={VoskKeywordRecognizer.Milliseconds(applied - receiveStart):F1}ms " +
                $"candidateSeq={candidateSequence} sendToApplyCandidate={candidateMs:F1}ms", this);
            _latencySendTicks = 0;
        }
    }

    private void ApplySnapshot(RunnerSyncSnapshot snapshot)
    {
        bool isFirst = !HasSnapshot;
        bool isNewRound = _gameSync != null && (isFirst || snapshot.RoundId != _lastSnapshot.RoundId);
        bool wasStopped = _lastSnapshot == null || _lastSnapshot.IsStopped;
        bool wasStarted = _isStarted;
        var previousRoster = !isNewRound && CanAcceptVoiceInput ? _lastSnapshot?.Members : null;
        if (isNewRound)
        {
            ClearAllLoud();
            _isInterpolating = false;
            _voiceSync.ResetRound();
            _train.ResetRound();
            _gameSync.PrepareRemoteRound(snapshot.RoundId);
        }
        var ids = new HashSet<ulong>(snapshot.Members.Select(member => member.ClientId));
        bool changed = false;
        foreach (ulong id in _members.Keys.ToArray())
        {
            if (ids.Contains(id)) continue;
            RemoveMember(id);
            changed = true;
        }
        foreach (RunnerSyncSnapshot.Member data in snapshot.Members)
        {
            if (!_members.TryGetValue(data.ClientId, out RunnerSyncSnapshot.Member previous))
            {
                _members.Add(data.ClientId, data);
                CreateLocalMember(data);
                changed = true;
            }
            else if (previous.JoinNumber != data.JoinNumber || previous.Color != data.Color ||
                !previous.PlayerName.Equals(data.PlayerName) || !previous.CallWord.Equals(data.CallWord))
            {
                _members[data.ClientId] = data;
                RunnerIdentity identity = _localMembers[data.ClientId].GetComponent<RunnerIdentity>();
                identity.SetPlayerName(data.PlayerName.ToString());
                identity.Assign(data.Color, data.CallWord.ToString());
                identity.gameObject.name = identity.PlayerName;
                if (previous.RunMotion != data.RunMotion)
                    _localMembers[data.ClientId].GetComponent<RunnerAnimation>()?.SetRunMotion(data.RunMotion);
                changed = true;
            }
            else if (previous.RunMotion != data.RunMotion)
            {
                _members[data.ClientId] = data;
                _localMembers[data.ClientId].GetComponent<RunnerAnimation>()?.SetRunMotion(data.RunMotion);
            }
        }
        var joined = snapshot.Members.OrderBy(member => member.JoinNumber).Select(member => _localMembers[member.ClientId]).ToList();
        var order = snapshot.Members.Select(member => _localMembers[member.ClientId]).ToList();
        if (changed)
        {
            _leaderSwitch.RefreshNetworkIdentities(joined);
            _voiceSync?.SyncPlayerNames(snapshot.Members);
        }
        _ruleSettings.ApplyHostSettings(snapshot.RuleSettings, snapshot.IsStarted);
        _isStarted = snapshot.IsStarted;
        _lastSnapshot = snapshot;
        _train.ApplyNetworkRoster(joined, order, isFirst || isNewRound);
        bool activeRound = snapshot.IsStarted && (snapshot.GamePhase == RunnerGameSync.Phase.Playing ||
            snapshot.GamePhase == RunnerGameSync.Phase.AwaitingVoice);
        if (activeRound && _members.Count >= MinPlayers && (changed || isNewRound || !wasStarted))
        {
            // 参加者情報はホスト確定のスナップショットを使用。進捗の反映より先に条件を補正する。
            var baseline = _plannedRosterRound == snapshot.RoundId ? _plannedRoster : null;
            _voiceSync?.RefreshRoster(snapshot.Members, baseline);
            if (baseline != null)
            {
                _plannedRoster = null;
                _plannedRosterRound = 0;
            }
            NotifyDepartures(previousRoster);
        }
        if (HasPlacement) ApplyPendingPlacement(snapshot);
        ApplyPendingPresentationEvents(snapshot);
        if (_voiceSync != null) _voiceSync.ApplyProgress(snapshot.GimmickProgress);
        if (_voiceSync != null) _voiceSync.ApplyOpenedObstacles(snapshot.OpenedObstacleMask);
        if (snapshot.IsStopped || isFirst || isNewRound || wasStopped)
        {
            _isInterpolating = false;
            _train.ApplyRemoteProgress(snapshot.Distance, snapshot.IsStopped);
        }
        else
        {
            _interpolationFrom = _train.DistanceTravelled;
            _interpolationTo = snapshot.Distance;
            _interpolationElapsed = 0f;
            _isInterpolating = true;
            _train.ApplyRemoteProgress(_interpolationFrom, false);
        }
        if (_gameSync != null) _gameSync.ApplySnapshot(snapshot);
        StatusMessage = _gameSync != null ? _gameSync.StateLabel : (_isStarted ? "開始済み" : "待機中");
    }

    private bool CanStartCore()
    {
        if (RuleSettings.Mode != GameMode.Random || !RuleSettings.IsValid() || !AllPlayerNamesRegistered) return false;
#if UNITY_EDITOR
        if (IsSoloMode)
            return IsHost && _members.Count >= MinPlayers && _members.Count <= _session.MaxPlayers &&
                _members.Keys.All(id => _readyClients.Contains(id));
#endif
        if (!IsHost || _pendingApprovals.Count != 0 || _members.Count < MinPlayers || _members.Count > _session.MaxPlayers) return false;
        var connected = _networkManager.ConnectedClientsIds;
        return connected.Count == _members.Count && _members.Keys.All(id => connected.Contains(id) && _readyClients.Contains(id));
    }

    public async Task<bool> TryStartAsync()
    {
        if (!CanStart) return false;
#if UNITY_EDITOR
        if (IsSoloMode) return await TryStartSoloAsync();
#endif
        int generation = _roomGeneration;
        // 先にNGOの参加受付を閉じ、非同期のMPSロック処理中も新規接続を拒否する。
        _isStarting = true;
        StatusMessage = "開始準備中…";
        try
        {
            bool locked = await _session.TrySetRoomLockedAsync(true);
            if (this == null || generation != _roomGeneration || !IsHost) return false;
            if (!locked || !CanStartCore())
            {
                // 人数が減った場合などは待機に戻す。ロック復旧できなければ終了する。
                bool unlocked = await _session.TrySetRoomLockedAsync(false);
                if (this == null || generation != _roomGeneration || !IsHost) return false;
                if (!unlocked) BeginEnding("参加受付を復旧できなかったためルームを終了します。");
                else StatusMessage = "開始できませんでした。人数・同期状態を確認してください。";
                return false;
            }
            if (HasPlacement)
            {
                (bool ok, string placementError) = await PreparePlacementAsync(RoundId, generation);
                if (this == null || generation != _roomGeneration || !IsHost) return false;
                if (!ok || !CanStartCore())
                {
                    FailPlacement();
                    bool unlocked = await _session.TrySetRoomLockedAsync(false);
                    if (this == null || generation != _roomGeneration || !IsHost) return false;
                    if (!unlocked) BeginEnding("参加受付を復旧できなかったためルームを終了します。");
                    else StatusMessage = ok ? "開始できませんでした。人数・同期状態を確認してください。" : placementError;
                    return false;
                }
                _voiceSync.ApplyPlan(_pendingPlan);
                _pendingPlan = null;
            }
            BeginHostRound();
            return true;
        }
        finally
        {
            if (this != null && generation == _roomGeneration) _isStarting = false;
        }
    }

    private void BeginHostRound()
    {
        ClearAllLoud();
        _startCondition.Reset();
        _ruleSettings.TryLock();
        _isStarted = true;
        _voiceSync?.RefreshRoster(JoinedMembers, _plannedRosterRound == RoundId ? _plannedRoster : null);
        _plannedRoster = null;
        _plannedRosterRound = 0;
        if (_gameSync != null)
        {
            _train.Stop(this);
            _gameSync.BeginVoiceWait();
        }
        else _train.Resume(this);
        _hasPendingSnapshot = true;
        StatusMessage = _gameSync != null ? _gameSync.StateLabel : "開始済み";
        // 最初の参加者一覧を退出後の一覧より先に送る。
        SendSnapshot();
    }

    /// <summary>認証済みの話者の開始用発話をホストで記録する。</summary>
    public bool TryAcceptStartWord(ulong clientId, string word)
    {
        if (!IsHost || !IsAwaitingStartVoice || !_members.ContainsKey(clientId) ||
            !_startCondition.TryAccept(clientId, word)) return false;
        _hasPendingSnapshot = true;
        TryCompleteVoiceStart();
        return true;
    }

    private void TryCompleteVoiceStart()
    {
        if (!IsHost || !IsAwaitingStartVoice || _isStarting ||
            _members.Count < MinPlayers || !_startCondition.IsComplete(_members.Keys)) return;
        _gameSync.BeginHostRound();
        _train.Resume(this);
        _hasPendingSnapshot = true;
        StatusMessage = _gameSync.StateLabel;
    }

    /// <summary>ゲーム終了時は接続を維持したまま、進行と発話を止める。</summary>
    public void NotifyGameFinished()
    {
        if (!IsHost || _gameSync == null || !_gameSync.IsFinished) return;
        _train.Stop(this);
        if (_voiceSync != null) _voiceSync.UpdateListening(false);
        _hasPendingSnapshot = true;
        StatusMessage = _gameSync.StateLabel;
    }

    public bool TryRestartRound()
    {
        if (!CanRestart) return false;
#if UNITY_EDITOR
        if (IsSoloMode)
        {
            _ = TryRestartSoloAsync();
            return true;
        }
#endif
        if (!HasPlacement)
        {
            ResetHostRound(true);
            return true;
        }
        _ = RestartWithPlacementAsync();
        return true;
    }

    private async Task RestartWithPlacementAsync()
    {
        int generation = _roomGeneration;
        _isStarting = true; // 準備中は再開始・退出操作を受け付けない。
        try
        {
            StatusMessage = "配置を準備中…";
            (bool ok, string error) = await PreparePlacementAsync(RoundId + 1, generation);
            if (this == null || generation != _roomGeneration || !IsHost || _isEnding) return;
            if (!ok || _gameSync == null || !_gameSync.IsFinished || !CanStartCore())
            {
                FailPlacement();
                StatusMessage = ok ? "開始できませんでした。人数・同期状態を確認してください。" : error;
                return;
            }
            ResetHostRound(true);
        }
        finally
        {
            if (this != null && generation == _roomGeneration) _isStarting = false;
        }
    }

    public async Task<bool> TryReturnToTitleAsync()
    {
        if (!CanRestart) return false;
#if UNITY_EDITOR
        if (IsSoloMode)
        {
            SetSoloPaused(false);
            ResetHostRound(false);
            return true;
        }
#endif
        int generation = _roomGeneration;
        _isStarting = true; // MPSの処理中もNGOは参加を拒否する。
        try
        {
            bool unlocked = await _session.TrySetRoomLockedAsync(false);
            if (this == null || generation != _roomGeneration || !IsHost || _isEnding) return false;
            if (!unlocked)
            {
                StatusMessage = "参加受付を再開できませんでした。もう一度お試しください。";
                return false;
            }
            ResetHostRound(false);
            return true;
        }
        finally
        {
            if (this != null && generation == _roomGeneration) _isStarting = false;
        }
    }

    /// <summary>ホストだけになった場合、ルームと参加コードを維持してロビーへ戻す。</summary>
    private void BeginReturnToLobby()
    {
        if (_isStarting || _isEnding || _session.IsBusy) return;
        _ = ReturnToLobbyAsync();
    }

    private async Task ReturnToLobbyAsync()
    {
        int generation = _roomGeneration;
        _isStarting = true; // MPSの処理中もNGOは参加を拒否する。
        StatusMessage = "参加者がいなくなったためロビーへ戻ります…";
        try
        {
            // 先に進行と発話を止め、参加受付の再開を待つ。
            if (_voiceSync != null) _voiceSync.UpdateListening(false);
            if (_gameSync != null) _gameSync.StopSimulation();
            _train.Stop(this);
            bool unlocked = await _session.TrySetRoomLockedAsync(false);
            if (this == null || generation != _roomGeneration || !IsHost || _isEnding) return;
            if (!unlocked)
            {
                BeginEnding("参加受付を再開できなかったためルームを終了します。");
                return;
            }
            ResetHostLobby();
        }
        finally
        {
            if (this != null && generation == _roomGeneration) _isStarting = false;
        }
    }

    private void ResetHostLobby()
    {
        ClearAllLoud();
        _startCondition.Reset();
        if (_voiceSync != null) _voiceSync.ResetRound();
        _train.ResetRound();
        _train.Stop(this);
        var joined = _members.Values.OrderBy(data => data.JoinNumber)
            .Select(data => _localMembers[data.ClientId]).ToList();
        _train.ApplyNetworkRoster(joined, joined, true);
        _isStarted = false;
        _ruleSettings.Unlock();
        if (_gameSync != null) _gameSync.ResetHostToWaiting();
        _hasPendingSnapshot = true;
        StatusMessage = "ロビーへ戻りました。参加者を待っています。";
    }

    private void ResetHostRound(bool playing)
    {
        ClearAllLoud();
        _startCondition.Reset();
        _train.Stop(this);
        _voiceSync.ResetRound();
        _train.ResetRound();
        _train.Stop(this);
        var joined = _members.Values.OrderBy(data => data.JoinNumber)
            .Select(data => _localMembers[data.ClientId]).ToList();
        _train.ApplyNetworkRoster(joined, joined, true);
        _isStarted = playing;
        if (playing) _voiceSync.RefreshRoster(JoinedMembers,
            _pendingPlan != null && _plannedRosterRound == _pendingPlan.RoundId ? _plannedRoster : null);
        _plannedRoster = null;
        _plannedRosterRound = 0;
        if (playing) _ruleSettings.TryLock();
        else _ruleSettings.Unlock();
        if (playing && _pendingPlan != null) _voiceSync.ApplyPlan(_pendingPlan);
        _pendingPlan = null;
#if UNITY_EDITOR
        if (IsSoloMode && !_gameSync.IsFinished)
        {
            // ソロ検証では結果を待たず、プレイ途中からも同じ初期化を通す。
            _gameSync.ResetHostToWaiting();
            if (playing) _gameSync.BeginVoiceWait();
        }
        else
#endif
            _gameSync.ResetHostRound(playing);
        _hasPendingSnapshot = true;
        StatusMessage = _gameSync.StateLabel;
        SendSnapshot();
    }

    public void SetPaused(bool paused)
    {
        // VoiceSyncシーンでは確認用の直接停止操作を無効にする。
        if (_voiceSync != null || !IsHost || !_isStarted || _isEnding) return;
        if (paused) _train.Stop(this);
        else _train.Resume(this);
        _hasPendingSnapshot = true;
    }

    public bool TrySwitchLeader(ulong clientId)
    {
        // VoiceSyncシーンでは#73の確認キーからの直接交代を許可しない。
        if (_voiceSync != null || !IsHost || !_isStarted || _isEnding || !_members.TryGetValue(clientId, out RunnerSyncSnapshot.Member member)) return false;
        return _leaderSwitch.TrySwitchTo(member.CallWord.ToString());
    }

    private void HandleStoppedChanged(bool stopped) => _hasPendingSnapshot = true;
    private void HandleOrderChanged() => _hasPendingSnapshot = true;

    private void BeginEnding(string message)
    {
        _isEnding = true;
        if (_voiceSync != null) _voiceSync.UpdateListening(false);
        if (_gameSync != null) _gameSync.StopSimulation();
        _train.Stop(this);
        StatusMessage = message;
    }

    private void ResetState()
    {
        ClearAllLoud();
        _startCondition.Reset();
        _ruleSettings.Reset();
#if UNITY_EDITOR
        ClearSoloState();
#endif
        ++_roomGeneration;
        _nameReply?.TrySetResult((false, "ルームから退出しました。"));
        _nameReply = null;
        _nameRequestRunning = false;
        PlayerNameError = "";
        _pendingDefaultNames.Clear();
        _defaultNameAssignments = Task.CompletedTask;
        _pendingNameChecks.Clear();
        _voiceSync?.Vocabulary.ClearPlayerNames();
        UnregisterMessageHandlers();
        if (_voiceSync != null) _voiceSync.ResetSession();
        if (_voiceSync != null) _voiceSync.CancelWarmUp();
        _pendingPlan = null;
        _plannedRoster = null;
        _plannedRosterRound = 0;
        _isPlanAcked = false;
        _awaitingPlacementRound = 0;
        _placementAcks.Clear();
        _placementRejects.Clear();
        if (_gameSync != null) _gameSync.ResetSession();
        _hasConnection = false;
        _isStarted = false;
        _isStarting = false;
        _isEnding = false;
        _lastSnapshot = null;
        _pendingPresentationEvents.Clear();
        _revision = 0;
        _nextJoinNumber = 0;
        _nextReadyTime = 0f;
        _nextSendTime = 0f;
        _isInterpolating = false;
        _pendingApprovals.Clear();
        _connectionOrder.Clear();
        _rejectedClients.Clear();
        _readyClients.Clear();
        _colorSlots.Clear();
        if (_leaderSwitch != null) _leaderSwitch.RefreshNetworkIdentities(Array.Empty<RunnerMember>());
        if (_train != null) _train.ResetNetworkState();
        foreach (RunnerMember member in _localMembers.Values)
        {
            if (member == null) continue;
            member.gameObject.SetActive(false);
            Destroy(member.gameObject);
        }
        _localMembers.Clear();
        _members.Clear();
        _hasPendingSnapshot = false;
        StatusMessage = "未接続";
    }
}
