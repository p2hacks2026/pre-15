using UnityEngine;

/// <summary>
/// 旧ゲーム進行の検証シーン専用。個別HPによる失敗と旧プレイヤー・敵の停止を接続する。
/// 本番のGameFlowには旧仕様を持ち込まない。
/// </summary>
[RequireComponent(typeof(GameFlow))]
public class LegacyGameFlowAdapter : MonoBehaviour
{
    private GameFlow _gameFlow;
    private PlayerHealth[] _players;

    private void Start()
    {
        _gameFlow = GetComponent<GameFlow>();
        _players = FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None);

        foreach (PlayerHealth player in _players)
        {
            player.Died += HandlePlayerDied;
        }

        _gameFlow.Finished += HandleFinished;
    }

    private void OnDestroy()
    {
        if (_gameFlow != null)
        {
            _gameFlow.Finished -= HandleFinished;
        }

        if (_players == null)
        {
            return;
        }

        foreach (PlayerHealth player in _players)
        {
            if (player != null)
            {
                player.Died -= HandlePlayerDied;
            }
        }
    }

    private void HandlePlayerDied()
    {
        if (_gameFlow == null || _gameFlow.CurrentState != GameState.Playing)
        {
            return;
        }

        foreach (PlayerHealth player in _players)
        {
            if (player != null && !player.IsDead)
            {
                return;
            }
        }

        _gameFlow.Fail();
    }

    private void HandleFinished(GameState result)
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

        foreach (EnemyAI enemy in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None))
        {
            enemy.Stun(Mathf.Infinity);
        }
    }
}
