using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Core.Environments;
using Unity.Services.Multiplayer;
using UnityEngine;
#if UNITY_EDITOR
using Unity.Multiplayer.PlayMode;
#endif

[RequireComponent(typeof(NetworkManager), typeof(UnityTransport))]
public sealed class RelaySessionController : MonoBehaviour
{
    // 5人目の拒否を検証する追加Editorにも、独立した認証プロファイルを許可する。
    private const int MaxTestClientProfiles = 4;
    private const string HostProfile = "relay-host";
    private const string ClientProfilePrefix = "relay-client-";

    [SerializeField] private string _environmentName = string.Empty;
    [SerializeField, Range(2, 4)] private int _maxPlayers = 4;

    private NetworkManager _networkManager;
    private ISession _session;
    private string _initialHostId;
    private string _pendingEndMessage;
    private bool _isBusy;
    private bool _isRoomCreator;
    private bool _isSessionRemoved;

    public int MaxPlayers => Mathf.Clamp(_maxPlayers, 2, 4);
    public string StatusMessage { get; private set; } = "待機中";
    public string JoinCode => _isRoomCreator && _networkManager != null && _networkManager.IsConnectedClient
        ? _session?.Code ?? string.Empty
        : string.Empty;
    /// <summary>接続中の参加者全員に表示する参加コード。既存のホスト用JoinCodeは維持する。</summary>
    public string RoomCode => _networkManager != null && _networkManager.IsConnectedClient
        ? _session?.Code ?? string.Empty
        : string.Empty;
    public bool IsBusy => _isBusy || _pendingEndMessage != null ||
        (_networkManager != null && _networkManager.ShutdownInProgress);
    public bool HasSession => _session != null;

    private void Awake()
    {
        _networkManager = GetComponent<NetworkManager>();
        _networkManager.OnClientStopped += OnLocalClientStopped;
    }

    private void Update()
    {
        if (_pendingEndMessage == null || _isBusy || _networkManager.ShutdownInProgress)
        {
            return;
        }

        var message = _pendingEndMessage;
        _pendingEndMessage = null;
        _ = EndRoomAsync(message, _isSessionRemoved);
    }

    private void OnDestroy()
    {
        if (_networkManager != null)
        {
            _networkManager.OnClientStopped -= OnLocalClientStopped;
        }

        DetachSession();
    }

    public Task CreateRoomAsync()
    {
        return ConnectAsync(null);
    }

    public Task JoinRoomAsync(string joinCode)
    {
        if (IsBusy || HasSession)
        {
            return Task.CompletedTask;
        }

        if (string.IsNullOrWhiteSpace(joinCode))
        {
            StatusMessage = "参加コードを入力してください。";
            return Task.CompletedTask;
        }

        return ConnectAsync(joinCode.Trim());
    }

    public Task LeaveRoomAsync()
    {
        if (IsBusy || !HasSession)
        {
            return Task.CompletedTask;
        }

        return EndRoomAsync(_isRoomCreator ? "ルームを閉じました。" : "退出しました。", _isSessionRemoved);
    }

    /// <summary>ホストだけがMPS側の参加受付を変更できる。NGO側の承認は別途行う。</summary>
    public async Task<bool> TrySetRoomLockedAsync(bool locked)
    {
        if (IsBusy || _session == null || !_isRoomCreator || !_session.IsHost) return false;
        ISession session = _session;
        _isBusy = true;
        try
        {
            var host = session.AsHost();
            host.IsLocked = locked;
            await host.SavePropertiesAsync();
            return this != null && _session == session && !_isSessionRemoved &&
                _pendingEndMessage == null && _networkManager.IsConnectedClient && session.IsHost;
        }
        catch (Exception exception)
        {
            if (this != null)
            {
                StatusMessage = "ルームの参加受付設定に失敗しました。";
                Debug.LogWarning($"Relayの参加受付設定に失敗しました ({GetErrorCode(exception)})。", this);
            }
            return false;
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task ConnectAsync(string joinCode)
    {
        if (IsBusy || HasSession)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Application.cloudProjectId))
        {
            StatusMessage = "Unity Cloudに未連携です。Project SettingsのServicesを確認してください。";
            return;
        }

        if (NetworkManager.Singleton != _networkManager ||
            _networkManager.NetworkConfig?.NetworkTransport is not UnityTransport transport ||
            transport.gameObject != gameObject || _networkManager.IsListening)
        {
            StatusMessage = "検証シーンのNetworkManagerとUnityTransportの設定を確認してください。";
            return;
        }

        var profile = GetAuthenticationProfile();
        if (profile == null)
        {
            StatusMessage = $"追加Editorに {ClientProfilePrefix}1〜{ClientProfilePrefix}{MaxTestClientProfiles} のいずれかのPlayer Tagを設定してください。";
            return;
        }

        var isHost = joinCode == null;
        var isAuthenticating = true;
        var cancellationToken = destroyCancellationToken;
        _isBusy = true;
        StatusMessage = "匿名認証中…";

        try
        {
            await EnsureSignedInAsync(profile);
            cancellationToken.ThrowIfCancellationRequested();

            isAuthenticating = false;
            StatusMessage = isHost ? "ルームを作成中…" : "ルームに参加中…";
            ISession session;
            if (isHost)
            {
                var options = new SessionOptions { MaxPlayers = MaxPlayers, IsPrivate = true }.WithRelayNetwork();
                session = await MultiplayerService.Instance.CreateSessionAsync(options, cancellationToken);
            }
            else
            {
                session = await MultiplayerService.Instance.JoinSessionByCodeAsync(joinCode, new JoinSessionOptions(), cancellationToken);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                await CloseSessionAsync(session, isHost);
                return;
            }

            AttachSession(session, isHost);
            if (!_networkManager.IsConnectedClient)
            {
                await EndRoomAsync("Relayへの接続が完了しませんでした。もう一度お試しください。", false);
                return;
            }

            StatusMessage = isHost ? "ホストとして接続済み" : "接続済み";
        }
        catch (Exception exception)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            StatusMessage = GetConnectionError(exception, isHost, isAuthenticating);
            Debug.LogWarning($"Relay接続に失敗しました ({GetErrorCode(exception)})。", this);
            await StopLocalNetworkAsync();
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task EnsureSignedInAsync(string profile)
    {
        if (UnityServices.State != ServicesInitializationState.Initialized)
        {
            var options = new InitializationOptions().SetProfile(profile);
            if (!string.IsNullOrWhiteSpace(_environmentName))
            {
                options.SetEnvironmentName(_environmentName.Trim());
            }

            await UnityServices.InitializeAsync(options);
        }

        var authentication = AuthenticationService.Instance;
        if (authentication.Profile != profile)
        {
            authentication.SwitchProfile(profile);
        }

        if (!authentication.IsAuthorized)
        {
            await authentication.SignInAnonymouslyAsync();
        }
    }

    private static string GetAuthenticationProfile()
    {
#if UNITY_EDITOR
        if (CurrentPlayer.IsMainEditor)
        {
            return HostProfile;
        }

        foreach (var tag in CurrentPlayer.Tags)
        {
            for (var clientNumber = 1; clientNumber <= MaxTestClientProfiles; clientNumber++)
            {
                if (tag == $"{ClientProfilePrefix}{clientNumber}")
                {
                    return tag;
                }
            }
        }

        return null;
#else
        return "relay-build";
#endif
    }

    private void AttachSession(ISession session, bool isHost)
    {
        _session = session;
        _isRoomCreator = isHost;
        _initialHostId = session.Host;
        _session.Deleted += OnSessionRemoved;
        _session.RemovedFromSession += OnSessionRemoved;
        _session.SessionHostChanged += OnSessionHostChanged;
    }

    private void DetachSession()
    {
        if (_session == null)
        {
            return;
        }

        _session.Deleted -= OnSessionRemoved;
        _session.RemovedFromSession -= OnSessionRemoved;
        _session.SessionHostChanged -= OnSessionHostChanged;
        _session = null;
        _initialHostId = null;
        _pendingEndMessage = null;
        _isSessionRemoved = false;
        _isRoomCreator = false;
    }

    private void OnLocalClientStopped(bool wasHost)
    {
        // ロック操作中に切断されても、操作完了後の後処理を予約する。
        if (_session != null && _pendingEndMessage == null)
        {
            _pendingEndMessage = "通信が切断されました。";
        }
    }

    private void OnSessionRemoved()
    {
        if (_session == null)
        {
            return;
        }

        _isSessionRemoved = true;
        _pendingEndMessage = "ルームから切断されました。";
    }

    private void OnSessionHostChanged(string playerId)
    {
        if (_session != null && playerId != _initialHostId && !_isSessionRemoved)
        {
            _pendingEndMessage = "ホストが切断されました。";
        }
    }

    private async Task EndRoomAsync(string completedMessage, bool alreadyRemoved)
    {
        var session = _session;
        if (session == null)
        {
            return;
        }

        _isBusy = true;
        StatusMessage = "退出処理中…";
        try
        {
            if (!alreadyRemoved)
            {
                await CloseSessionAsync(session, _isRoomCreator);
            }

            DetachSession();
            StatusMessage = completedMessage;
        }
        catch (Exception) when (_isSessionRemoved)
        {
            DetachSession();
            StatusMessage = completedMessage;
        }
        catch (SessionException exception) when (exception.Error is SessionError.SessionDeleted or SessionError.SessionNotFound or SessionError.NotInLobby)
        {
            DetachSession();
            StatusMessage = completedMessage;
        }
        catch (Exception exception)
        {
            // 失敗時は自動で繰り返さず、既存の退出操作から再試行する。
            _pendingEndMessage = null;
            StatusMessage = "ルームの後処理に失敗しました。「退出」で再試行してください。";
            if (this != null)
            {
                Debug.LogWarning($"Relayルームの後処理に失敗しました ({GetErrorCode(exception)})。", this);
            }
        }
        finally
        {
            await StopLocalNetworkAsync();
            _pendingEndMessage = null;
            _isBusy = false;
        }
    }

    private static Task CloseSessionAsync(ISession session, bool isRoomCreator)
    {
        return isRoomCreator && session.IsHost
            ? session.AsHost().DeleteAsync()
            : session.LeaveAsync();
    }

    private async Task StopLocalNetworkAsync()
    {
        // 通常の停止はMPSが行う。切断や失敗でNGOが残った場合だけ停止する。
        if (_networkManager != null && _networkManager.IsListening && !_networkManager.ShutdownInProgress)
        {
            _networkManager.Shutdown();
        }

        while (_networkManager != null && _networkManager.ShutdownInProgress)
        {
            await Task.Yield();
        }
    }

    private static string GetConnectionError(Exception exception, bool isHost, bool isAuthenticating)
    {
        if (isAuthenticating)
        {
            return "匿名認証に失敗しました。Unity Cloudの設定と通信環境を確認してください。";
        }

        if (exception is SessionException sessionException)
        {
            if (sessionException.Error is SessionError.SessionNotFound or SessionError.SessionDeleted)
            {
                return "ルームが見つかりません。有効な参加コードを確認してください。";
            }

            if (!isHost && sessionException.Error is (SessionError.Unknown or SessionError.InvalidParameter or SessionError.InvalidSessionIdentifier))
            {
                return "参加できません。コードまたは空き枠を確認してください。";
            }
        }

        return isHost
            ? "ルームの作成に失敗しました。通信環境とRelayの設定を確認してください。"
            : "Relayへの接続に失敗しました。通信環境を確認してください。";
    }

    private static string GetErrorCode(Exception exception)
    {
        return exception switch
        {
            SessionException sessionException => sessionException.Error.ToString(),
            RequestFailedException requestFailed => requestFailed.ErrorCode.ToString(),
            _ => exception.GetType().Name
        };
    }
}
