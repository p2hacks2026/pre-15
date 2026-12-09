
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

/// <summary>ゲームの状態。</summary>
public enum GameState
{
    BeforeStart,
    Playing,
    Cleared,
    Failed,
}

/// <summary>
/// ゲームの流れと開始・成功・失敗を管理する。
/// 通信時はホストだけが結果を確定する。
/// </summary>
public class GameFlow : MonoBehaviour
{
    private static bool s_skipTitle;

    [Tooltip("true ならタイトル画面で開始を待つ。false なら最初からプレイ中")]
    [SerializeField] private bool _requireStart;

    private readonly List<PlayerHealth> _players = new List<PlayerHealth>();
    private ExitPoint _exitPoint;
    private RunnerTrain _train;

    private bool _isNetworkControlled;
    private bool _hasNetworkAuthority;
    private bool _isNetworkPlaying;

    public event Action<GameState> Finished;
    public event Action Started;

    public GameState CurrentState { get; private set; } = GameState.Playing;

    public bool IsFinished =>
        CurrentState == GameState.Cleared ||
        CurrentState == GameState.Failed;

    private void Awake()
    {
        bool waitForStart =
            _isNetworkControlled || (_requireStart && !s_skipTitle);

        s_skipTitle = false;
        CurrentState = waitForStart
            ? GameState.BeforeStart
            : GameState.Playing;
    }

    private void Start()
    {
        if (!_isNetworkControlled)
        {
            _players.AddRange(
                FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None));

            foreach (PlayerHealth player in _players)
            {
                player.Died += HandlePlayerDied;
            }

            if (_players.Count == 0)
            {
                Debug.LogWarning(
                    "[ゲーム] シーンに PlayerHealth がないため、失敗の判定ができません。",
                    this);
            }
        }

        _exitPoint = FindAnyObjectByType<ExitPoint>();

        if (_exitPoint != null)
        {
            _exitPoint.Reached += HandleExitReached;
        }
        else
        {
            Debug.LogWarning(
                "[ゲーム] シーンに ExitPoint がないため、成功の判定ができません。",
                this);
        }

        // 通信時の列の停止・開始は通信管理に任せる。
        if (_isNetworkControlled)
        {
            return;
        }

        if (CurrentState == GameState.BeforeStart)
        {
            _train = FindAnyObjectByType<RunnerTrain>();

            if (_train != null)
            {
                _train.Stop(this);
            }

            Debug.Log("[ゲーム] 開始前(タイトル)");
            return;
        }

        Debug.Log("[ゲーム] ゲーム開始");
    }

    /// <summary>オフラインのゲームを開始する。</summary>
    public void StartGame()
    {
        if (_isNetworkControlled ||
            CurrentState != GameState.BeforeStart)
        {
            return;
        }

        CurrentState = GameState.Playing;

        if (_train != null)
        {
            _train.Resume(this);
        }

        Debug.Log("[ゲーム] ゲーム開始");
        Started?.Invoke();
    }

    /// <summary>オフラインで最初から始め直す。</summary>
    public void Restart()
    {
        if (_isNetworkControlled)
        {
            return;
        }

        s_skipTitle = true;
        ReloadScene();
    }

    /// <summary>オフラインでタイトルに戻る。</summary>
    public void ReturnToTitle()
    {
        if (_isNetworkControlled)
        {
            return;
        }

        s_skipTitle = false;
        ReloadScene();
    }

    private void OnDestroy()
    {
        if (_exitPoint != null)
        {
            _exitPoint.Reached -= HandleExitReached;
        }

        foreach (PlayerHealth player in _players)
        {
            if (player != null)
            {
                player.Died -= HandlePlayerDied;
            }
        }
    }

    private void Update()
    {
        if (_isNetworkControlled)
        {
            return;
        }

        if (IsFinished &&
            Keyboard.current != null &&
            Keyboard.current.rKey.wasPressedThisFrame)
        {
            Restart();
        }
    }

    /// <summary>失敗にする。</summary>
    public void Fail()
    {
        if (CanDecideResult)
        {
            Finish(GameState.Failed);
        }
    }

    private void HandleExitReached()
    {
        if (CanDecideResult)
        {
            Finish(GameState.Cleared);
        }
    }

    private void HandlePlayerDied()
    {
        if (!_isNetworkControlled &&
            CanDecideResult &&
            AreAllPlayersDead())
        {
            Finish(GameState.Failed);
        }
    }

    private bool AreAllPlayersDead()
    {
        foreach (PlayerHealth player in _players)
        {
            if (player != null && !player.IsDead)
            {
                return false;
            }
        }

        return true;
    }

    private bool CanDecideResult =>
        CurrentState == GameState.Playing &&
        (!_isNetworkControlled ||
            (_hasNetworkAuthority && _isNetworkPlaying));

    /// <summary>通信時はホストの判定だけを有効にする。</summary>
    public void SetNetworkControlled(bool enabled, bool hasAuthority)
    {
        _isNetworkControlled = enabled;
        _hasNetworkAuthority = enabled && hasAuthority;

        if (!enabled || !hasAuthority)
        {
            _isNetworkPlaying = false;
        }
    }

    /// <summary>通信管理からプレイ中の状態を反映する。</summary>
    public void SetNetworkPlaying(bool playing)
    {
        if (!_isNetworkControlled)
        {
            return;
        }

        _isNetworkPlaying = playing && !IsFinished;

        if (_isNetworkPlaying &&
            CurrentState == GameState.BeforeStart)
        {
            CurrentState = GameState.Playing;
            Debug.Log("[ゲーム] ゲーム開始");
            Started?.Invoke();
        }
    }

    /// <summary>ゲストで確定済みの結果を反映する。</summary>
    public void ApplyNetworkResult(GameState state)
    {
        if (!_isNetworkControlled ||
            _hasNetworkAuthority ||
            IsFinished ||
            (state != GameState.Cleared && state != GameState.Failed))
        {
            return;
        }

        Finish(state);
    }

    /// <summary>シーンを再読込せず、次のプレイに備える。</summary>
    public void ResetNetworkRound()
    {
        if (!_isNetworkControlled)
        {
            return;
        }

        _isNetworkPlaying = false;
        CurrentState = GameState.BeforeStart;
    }

    private void Finish(GameState result)
    {
        CurrentState = result;
        _isNetworkPlaying = false;

        if (!_isNetworkControlled)
        {
            StopPlayers();
            StopEnemies();
        }

        string resultLabel =
            result == GameState.Cleared ? "成功" : "失敗";

        Debug.Log($"[ゲーム] ゲーム終了: {resultLabel}");

        Finished?.Invoke(result);
    }

    private void StopPlayers()
    {
        foreach (PlayerHealth player in _players)
        {
            if (player == null)
            {
                continue;
            }

            if (player.TryGetComponent(out PlayerMovement movement))
            {
                movement.IsControlEnabled = false;
            }

            if (player.TryGetComponent(out PlayerLook look))
            {
                look.IsControlEnabled = false;
            }
        }
    }

    private void StopEnemies()
    {
        foreach (EnemyAI enemy in
            FindObjectsByType<EnemyAI>(FindObjectsSortMode.None))
        {
            enemy.Stun(Mathf.Infinity);
        }
    }

    private void ReloadScene()
    {
        Scene scene = SceneManager.GetActiveScene();

        if (scene.buildIndex >= 0)
        {
            SceneManager.LoadScene(scene.buildIndex);
            return;
        }

#if UNITY_EDITOR
        EditorSceneManager.LoadSceneInPlayMode(
            scene.path,
            new LoadSceneParameters(LoadSceneMode.Single));
#else
        Debug.LogWarning(
            "[ゲーム] このシーンは Build Settings にないため、読み込み直せません。",
            this);
#endif
    }
}
