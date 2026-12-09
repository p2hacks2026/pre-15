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
    /// <summary>開始前（タイトル画面の間）</summary>
    BeforeStart,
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
    // リスタートで読み直したときだけ、タイトルを飛ばして始めるための印（シーンをまたいで残す）
    private static bool s_skipTitle;

    [Tooltip("true ならタイトル画面で開始を待つ。false なら最初からプレイ中（タイトルのない確認シーン用）")]
    [SerializeField] private bool _requireStart;

    private readonly List<PlayerHealth> _players = new List<PlayerHealth>();
    private ExitPoint _exitPoint;
    private RunnerTrain _train;

    /// <summary>成功か失敗が決まった瞬間に1回だけ呼ばれる（引数: Cleared か Failed）。</summary>
    public event Action<GameState> Finished;

    /// <summary>開始前からプレイ中になった瞬間に1回だけ呼ばれる。</summary>
    public event Action Started;

    /// <summary>今の状態。</summary>
    public GameState CurrentState { get; private set; } = GameState.Playing;

    /// <summary>成功か失敗で終わったか。</summary>
    public bool IsFinished => CurrentState == GameState.Cleared || CurrentState == GameState.Failed;

    private void Awake()
    {
        // 他のスクリプトの Start より前に状態を決めておく（タイトル画面が Start で参照するため）
        bool waitForStart = _requireStart && !s_skipTitle;
        s_skipTitle = false;
        CurrentState = waitForStart ? GameState.BeforeStart : GameState.Playing;
    }

    private void Start()
    {
        _players.AddRange(FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None));
        foreach (PlayerHealth player in _players)
        {
            player.Died += HandlePlayerDied;
        }

        if (_players.Count == 0)
        {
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

    /// <summary>
    /// 開始前からプレイ中にする。列を動かし始め、開始の知らせを出す。開始前以外では何もしない。
    /// </summary>
    public void StartGame()
    {
        if (CurrentState != GameState.BeforeStart)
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

    /// <summary>
    /// タイトルを出さずに、最初から始め直す。
    /// </summary>
    public void Restart()
    {
        s_skipTitle = true;
        ReloadScene();
    }

    /// <summary>
    /// 読み込み直して、タイトルから始める。
    /// </summary>
    public void ReturnToTitle()
    {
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
        // 終わった後だけ、Rキーで最初からやり直す
        if (IsFinished && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
        {
            Restart();
        }
    }

    private void HandleExitReached()
    {
        if (!IsFinished)
        {
            Finish(GameState.Cleared);
        }
    }

    private void HandlePlayerDied()
    {
        if (!IsFinished && AreAllPlayersDead())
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
    /// 失敗にする（化け物に追いつかれたときなど、外から呼ぶ）。終わっていれば何もしない。
    /// </summary>
    public void Fail()
    {
        if (!IsFinished)
        {
            Finish(GameState.Failed);
        }
    }

    /// <summary>
    /// 結果を決め、プレイヤーと敵を止めて知らせる。以後は判定しない。
    /// </summary>
    private void Finish(GameState result)
    {
        CurrentState = result;
        StopPlayers();
        StopEnemies();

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
    private void ReloadScene()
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
