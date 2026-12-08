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
    /// <summary>プレイ中</summary>
    Playing,
    /// <summary>成功</summary>
    Cleared,
    /// <summary>失敗</summary>
    Failed,
}

/// <summary>
/// ゲームの流れ（ロジック）。死亡の知らせを受けて失敗を判定し、
/// 終わったらプレイヤーと敵を止めて知らせを出す。成功は脱出地点の知らせで判定する。表示は受け取る側が行う。
/// </summary>
public class GameFlow : MonoBehaviour
{
    private readonly List<PlayerHealth> _players = new List<PlayerHealth>();
    private ExitPoint _exitPoint;
    private bool _isNetworkControlled;
    private bool _hasNetworkAuthority;
    private bool _isNetworkPlaying;

    /// <summary>成功か失敗が決まった瞬間に1回だけ呼ばれる（引数: Cleared か Failed）。</summary>
    public event Action<GameState> Finished;

    /// <summary>今の状態。</summary>
    public GameState CurrentState { get; private set; } = GameState.Playing;

    /// <summary>成功か失敗で終わったか。</summary>
    public bool IsFinished => CurrentState != GameState.Playing;

    private void Start()
    {
        if (!_isNetworkControlled)
        {
            _players.AddRange(FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None));
            foreach (PlayerHealth player in _players)
            {
                player.Died += HandlePlayerDied;
            }

            if (_players.Count == 0)
                Debug.LogWarning("[ゲーム] シーンに PlayerHealth がないため、失敗の判定ができません。", this);
        }

        _exitPoint = FindAnyObjectByType<ExitPoint>();
        if (_exitPoint != null)
        {
            _exitPoint.Reached += HandleExitReached;
        }
        else
        {
            Debug.LogWarning("[ゲーム] シーンに ExitPoint がないため、成功の判定ができません。", this);
        }

        if (!_isNetworkControlled) Debug.Log("[ゲーム] ゲーム開始");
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
        if (_isNetworkControlled) return; // 通信時はホストの操作に任せる。
        // 終わった後だけ、Rキーで最初からやり直す
        if (IsFinished && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
        {
            Restart();
        }
    }

    /// <summary>
    /// 失敗にする（化け物に追いつかれたときなど、外から呼ぶ）。終わっていれば何もしない。
    /// </summary>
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
        if (!_isNetworkControlled && !IsFinished && AreAllPlayersDead())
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

    /// <summary>
    /// 結果を決め、プレイヤーと敵を止めて知らせる。以後は判定しない。
    /// </summary>
    private bool CanDecideResult => !IsFinished &&
        (!_isNetworkControlled || (_hasNetworkAuthority && _isNetworkPlaying));

    /// <summary>通信時はホストの判定だけを有効にする。</summary>
    public void SetNetworkControlled(bool enabled, bool hasAuthority)
    {
        _isNetworkControlled = enabled;
        _hasNetworkAuthority = enabled && hasAuthority;
        if (enabled && !hasAuthority) _isNetworkPlaying = false;
    }

    public void SetNetworkPlaying(bool playing)
    {
        if (_isNetworkControlled) _isNetworkPlaying = playing && !IsFinished;
    }

    /// <summary>ゲストで確定済みの結果を一度だけ反映する。</summary>
    public void ApplyNetworkResult(GameState state)
    {
        if (!_isNetworkControlled || _hasNetworkAuthority || IsFinished ||
            (state != GameState.Cleared && state != GameState.Failed)) return;
        Finish(state);
    }

    /// <summary>シーンの再読込なしで次のプレイに備える。</summary>
    public void ResetNetworkRound()
    {
        if (!_isNetworkControlled) return;
        _isNetworkPlaying = false;
        CurrentState = GameState.Playing;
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

        string resultLabel = result == GameState.Cleared ? "成功" : "失敗";
        Debug.Log($"[ゲーム] ゲーム終了: {resultLabel}");

        Finished?.Invoke(result);
    }

    /// <summary>
    /// 移動・視点を止める。
    /// </summary>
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

    /// <summary>
    /// シーン内の敵を、外から止める入口（Stun）で止め続ける。
    /// </summary>
    private void StopEnemies()
    {
        foreach (EnemyAI enemy in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None))
        {
            enemy.Stun(Mathf.Infinity);
        }
    }

    /// <summary>
    /// 今のシーンを最初から読み込み直す。Build Settings にないシーンはエディタでの再生中だけ読み込み直せる。
    /// </summary>
    private void Restart()
    {
        Scene scene = SceneManager.GetActiveScene();

        if (scene.buildIndex >= 0)
        {
            SceneManager.LoadScene(scene.buildIndex);
            return;
        }

#if UNITY_EDITOR
        EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        Debug.LogWarning("[ゲーム] このシーンは Build Settings にないため、読み込み直せません。", this);
#endif
    }
}
