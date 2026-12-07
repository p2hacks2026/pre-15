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
/// ゲームの流れ（ロジック）。納品数と死亡の知らせを受けて成功・失敗を判定し、
/// 終わったらプレイヤーと敵を止めて知らせを出す。表示は受け取る側が行う。
/// </summary>
public class GameFlow : MonoBehaviour
{
    [Tooltip("成功に必要な納品数")]
    [SerializeField, Min(1)] private int _targetDeliveryCount = 3;

    [Tooltip("納品数を持つ DeliveryCounter（空なら同じオブジェクト、なければシーンから探す）")]
    [SerializeField] private DeliveryCounter _deliveryCounter;

    private readonly List<PlayerHealth> _players = new List<PlayerHealth>();

    /// <summary>成功か失敗が決まった瞬間に1回だけ呼ばれる（引数: Cleared か Failed）。</summary>
    public event Action<GameState> Finished;

    /// <summary>今の状態。</summary>
    public GameState CurrentState { get; private set; } = GameState.Playing;

    /// <summary>成功か失敗で終わったか。</summary>
    public bool IsFinished => CurrentState != GameState.Playing;

    /// <summary>成功に必要な納品数。</summary>
    public int TargetDeliveryCount => _targetDeliveryCount;

    /// <summary>今の納品数（DeliveryCounter がなければ0）。</summary>
    public int DeliveredCount => _deliveryCounter != null ? _deliveryCounter.Count : 0;

    private void Start()
    {
        if (_deliveryCounter == null)
        {
            _deliveryCounter = GetComponent<DeliveryCounter>();
        }

        if (_deliveryCounter == null)
        {
            _deliveryCounter = FindAnyObjectByType<DeliveryCounter>();
        }

        if (_deliveryCounter != null)
        {
            _deliveryCounter.CountChanged += HandleCountChanged;
        }
        else
        {
            Debug.LogWarning("[ゲーム] シーンに DeliveryCounter がないため、成功の判定ができません。", this);
        }

        _players.AddRange(FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None));
        foreach (PlayerHealth player in _players)
        {
            player.Died += HandlePlayerDied;
        }

        if (_players.Count == 0)
        {
            Debug.LogWarning("[ゲーム] シーンに PlayerHealth がないため、失敗の判定ができません。", this);
        }

        Debug.Log($"[ゲーム] ゲーム開始: 目標の納品数 {_targetDeliveryCount}");
    }

    private void OnDestroy()
    {
        if (_deliveryCounter != null)
        {
            _deliveryCounter.CountChanged -= HandleCountChanged;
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

    private void HandleCountChanged(int count)
    {
        if (!IsFinished && count >= _targetDeliveryCount)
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
    /// 結果を決め、プレイヤーと敵を止めて知らせる。以後は判定しない。
    /// </summary>
    private void Finish(GameState result)
    {
        CurrentState = result;
        StopPlayers();
        StopEnemies();

        string resultLabel = result == GameState.Cleared ? "成功" : "失敗";
        Debug.Log($"[ゲーム] ゲーム終了: {resultLabel}(納品 {DeliveredCount} / {_targetDeliveryCount})");

        Finished?.Invoke(result);
    }

    /// <summary>
    /// 移動・視点を止め、拾う・置く・納品をできなくする。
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

            if (player.TryGetComponent(out ItemCarrier carrier))
            {
                carrier.enabled = false;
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
