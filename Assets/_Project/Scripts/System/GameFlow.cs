using System;
using UnityEngine;

/// <summary>ゲームの状態。</summary>
public enum GameState
{
    BeforeStart,
    Playing,
    Cleared,
    Failed,
}

/// <summary>ゲームの進行と結果を管理する。ホストだけが勝敗を確定する。</summary>
public class GameFlow : MonoBehaviour
{
    private ExitPoint _exitPoint;
    private bool _hasNetworkAuthority;
    private bool _isNetworkPlaying;

    public event Action<GameState> Finished;
    public event Action Started;

    public GameState CurrentState { get; private set; } = GameState.BeforeStart;

    public bool IsFinished =>
        CurrentState == GameState.Cleared || CurrentState == GameState.Failed;

    private void Start()
    {
        _exitPoint = FindAnyObjectByType<ExitPoint>();
        if (_exitPoint != null)
        {
            _exitPoint.Reached += HandleExitReached;
        }
        else
        {
            Debug.LogWarning("[ゲーム] シーンに ExitPoint がないため、成功の判定ができません。", this);
        }
    }

    private void OnDestroy()
    {
        if (_exitPoint != null) _exitPoint.Reached -= HandleExitReached;
    }

    /// <summary>失敗にする。</summary>
    public void Fail()
    {
        if (CanDecideResult) Finish(GameState.Failed);
    }

    private void HandleExitReached()
    {
        if (CanDecideResult) Finish(GameState.Cleared);
    }

    private bool CanDecideResult =>
        CurrentState == GameState.Playing && _hasNetworkAuthority && _isNetworkPlaying;

    /// <summary>ホストだけに結果の判定を許可する。</summary>
    public void SetNetworkAuthority(bool hasAuthority)
    {
        _hasNetworkAuthority = hasAuthority;
        if (!hasAuthority) _isNetworkPlaying = false;
    }

    /// <summary>通信管理からプレイ中の状態を反映する。</summary>
    public void SetNetworkPlaying(bool playing)
    {
        _isNetworkPlaying = playing && !IsFinished;
        if (_isNetworkPlaying && CurrentState == GameState.BeforeStart)
        {
            CurrentState = GameState.Playing;
            Debug.Log("[ゲーム] ゲーム開始");
            Started?.Invoke();
        }
    }

    /// <summary>ゲストで確定済みの結果を反映する。</summary>
    public void ApplyNetworkResult(GameState state)
    {
        if (_hasNetworkAuthority || IsFinished ||
            (state != GameState.Cleared && state != GameState.Failed)) return;

        Finish(state);
    }

    /// <summary>シーンを再読込せず、次のプレイに備える。</summary>
    public void ResetNetworkRound()
    {
        _isNetworkPlaying = false;
        CurrentState = GameState.BeforeStart;
    }

    private void Finish(GameState result)
    {
        CurrentState = result;
        _isNetworkPlaying = false;
        string resultLabel = result == GameState.Cleared ? "成功" : "失敗";
        Debug.Log("[ゲーム] ゲーム終了: " + resultLabel);
        Finished?.Invoke(result);
    }
}
