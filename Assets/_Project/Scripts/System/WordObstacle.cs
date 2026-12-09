using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 言葉と担当色の障害物（データと判定のロジック）。
/// 列の先頭が手前に来たら列を止め、担当色の人が先頭で言葉を言うと開いて、列が進み直す。
/// 位置は「列の先頭から障害物までの距離」で測る。ステージの親の子に置けば、ステージと一緒に流れてくる。
/// 見た目は WordObstacleView が受け持つ。
/// </summary>
public class WordObstacle : MonoBehaviour
{
    // 担当色が同じとみなす色の差
    private const float ColorTolerance = 0.01f;

    [Header("設定")]
    [Tooltip("言う言葉（仮: ひらけ）")]
    [SerializeField] private string _word = "ひらけ";
    [Tooltip("担当色。LeaderSwitch の色表の色と同じにする")]
    [SerializeField] private Color _requiredColor = new Color(0.9f, 0.2f, 0.2f);
    [Tooltip("列の先頭がこの距離（m）まで近づいたら列を止める")]
    [SerializeField, Min(0f)] private float _stopDistance = 2f;

    [Tooltip("通信時の障害物番号（0〜63、ステージ内で重複不可）")]
    [SerializeField, Range(0, 63)] private int _obstacleId;
    [Tooltip("通信時の位置（ステージ原点からのm）")]
    [SerializeField, Min(0f)] private float _trackPosition;

    [Header("参照")]
    [SerializeField] private RunnerTrain _train;
    [Tooltip("担当色と先頭の確認に使う")]
    [SerializeField] private LeaderSwitch _leaderSwitch;
    [Tooltip("声の入口。空ならキー確認だけ動く")]
    [SerializeField] private VoiceAbilityInput _voiceInput;
    [Tooltip("マイクの声を言ったことにする人。空なら今の先頭")]
    [SerializeField] private RunnerMember _localSpeaker;

    private GameFlow _gameFlow;

    /// <summary>開いたときに呼ばれる。</summary>
    public event Action<WordObstacle> Opened;
    public event Action ViewReset;

    public int ObstacleId => _obstacleId;
    public float TrackPosition => _trackPosition;
    public float StopDistance => _stopDistance;
    public bool IsNetworkControlled => _train != null && _train.IsNetworkControlled;

    // Awakeから呼ばれるため、OnEnableの実行済み状態ではなくシーンの有効設定を確認する。
    public bool IsConfiguredFor(RunnerTrain train, LeaderSwitch leaderSwitch) =>
        _train == train && _leaderSwitch == leaderSwitch && IsNetworkControlled &&
        enabled && gameObject.activeInHierarchy;

    /// <summary>言う言葉。</summary>
    public string Word => _word;

    /// <summary>担当色。</summary>
    public Color RequiredColor => _requiredColor;

    /// <summary>開いたか。</summary>
    public bool IsOpen { get; private set; }

    /// <summary>列を止めて、言葉を待っているか。</summary>
    public bool IsWaiting { get; private set; }

    private void Awake()
    {
        _gameFlow = FindAnyObjectByType<GameFlow>();
        if (_train == null || _leaderSwitch == null)
        {
            Debug.LogWarning("[障害物] RunnerTrain または LeaderSwitch が設定されていません", this);
            return;
        }

        if (!IsNetworkControlled && _voiceInput != null)
        {
            _voiceInput.AddExtraWords(new List<string> { _word });
        }
    }

    private void Start()
    {
        if (_train == null || _leaderSwitch == null)
        {
            return;
        }

        // 通信時の担当色は接続後に確定する。
        if (IsNetworkControlled) return;

        bool hasColor = false;
        foreach (RunnerMember member in _train.Members)
        {
            RunnerIdentity identity = _leaderSwitch.GetIdentity(member);
            if (identity != null && IsSameColor(identity.Color, _requiredColor))
            {
                hasColor = true;
                break;
            }
        }

        if (!hasColor)
        {
            Debug.LogWarning("[障害物] 担当色のプレイヤーがいません。色を LeaderSwitch の色表に合わせてください: " + _word, this);
        }
    }

    private void OnEnable()
    {
        if (!IsNetworkControlled && _voiceInput != null)
        {
            _voiceInput.Heard += HandleHeard;
        }
    }

    private void OnDisable()
    {
        if (_voiceInput != null)
        {
            _voiceInput.Heard -= HandleHeard;
        }

        if (IsWaiting && _train != null)
        {
            _train.Resume(this);
            IsWaiting = false;
        }
    }

    private void Update()
    {
        if (IsNetworkControlled || IsOpen || IsWaiting || _train == null ||
            (_gameFlow != null && _gameFlow.CurrentState != GameState.Playing))
        {
            return;
        }

        // 列の先頭から障害物までの距離（進行方向が正）
        float gap = _train.transform.InverseTransformPoint(transform.position).x;
        if (gap > _stopDistance || gap < 0f)
        {
            return;
        }

        BeginWaiting();
    }

    /// <summary>通信時はホストが道上の位置だけで停止を判断する。</summary>
    public bool TryWaitAtTrackPosition(float leaderTrackPosition)
    {
        if (!IsNetworkControlled || !_train.HasLocalAuthority || IsOpen || IsWaiting ||
            (_gameFlow != null && _gameFlow.CurrentState != GameState.Playing) ||
            float.IsNaN(leaderTrackPosition) || float.IsInfinity(leaderTrackPosition) ||
            leaderTrackPosition < _trackPosition - _stopDistance) return false;
        BeginWaiting();
        return true;
    }

    private void BeginWaiting()
    {
        IsWaiting = true;
        _train.Stop(this);
        Debug.Log("[障害物] 止まりました。「" + _word + "」を担当色の先頭の人が言ってください", this);
    }

    /// <summary>ゲストでは確定済みの見た目だけを一度反映する。</summary>
    public void ApplyRemoteOpened()
    {
        if (!IsNetworkControlled || _train.HasLocalAuthority || IsOpen) return;
        IsOpen = true;
        IsWaiting = false;
        Opened?.Invoke(this);
    }

    /// <summary>通信ルーム終了時だけ障害物を初期状態へ戻す。</summary>
    public void ResetNetworkState()
    {
        if (!IsNetworkControlled) return;
        if (IsWaiting) _train.Resume(this);
        IsWaiting = false;
        IsOpen = false;
        ViewReset?.Invoke();
    }

    /// <summary>
    /// 言葉を言った人を受け取って、開くか判定する。開いたら true。
    /// 止まっていないとき・開いたあとは何もしない。開かない理由はConsoleに出す。
    /// </summary>
    public bool TryOpen(string word, RunnerMember speaker)
    {
        if (_train == null || !_train.HasLocalAuthority || !IsWaiting || IsOpen ||
            (_gameFlow != null && _gameFlow.CurrentState != GameState.Playing))
        {
            return false;
        }

        if (Normalize(word) != Normalize(_word))
        {
            Debug.Log("[障害物] 開きません: 言葉が違います(「" + word + "」)");
            return false;
        }

        RunnerMember leader = _leaderSwitch.Leader;
        if (speaker == null || speaker != leader)
        {
            Debug.Log("[障害物] 開きません: 言ったのが先頭の人ではありません");
            return false;
        }

        RunnerIdentity identity = _leaderSwitch.GetIdentity(leader);
        if (identity == null || !IsSameColor(identity.Color, _requiredColor))
        {
            Debug.Log("[障害物] 開きません: 先頭が担当色の人ではありません");
            return false;
        }

        IsOpen = true;
        IsWaiting = false;
        _train.Resume(this);
        Debug.Log("[障害物] 開きました: 「" + _word + "」(" + identity.PlayerName + ")");
        Opened?.Invoke(this);
        return true;
    }

    /// <summary>マイクの声を言ったことにする人を決める。null なら今の先頭。</summary>
    public void SetLocalSpeaker(RunnerMember member)
    {
        _localSpeaker = member;
    }

    private void HandleHeard(VoiceHeard heard)
    {
        if (IsNetworkControlled || _leaderSwitch == null) return;
        RunnerMember speaker = _localSpeaker != null ? _localSpeaker : _leaderSwitch.Leader;
        TryOpen(heard.Text, speaker);
    }

    private static bool IsSameColor(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) < ColorTolerance
            && Mathf.Abs(a.g - b.g) < ColorTolerance
            && Mathf.Abs(a.b - b.b) < ColorTolerance;
    }

    private static string Normalize(string word)
    {
        if (string.IsNullOrEmpty(word))
        {
            return "";
        }

        var builder = new System.Text.StringBuilder(word.Length);
        foreach (char c in word)
        {
            if (char.IsWhiteSpace(c) || c == '！' || c == '!')
            {
                continue;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }
}
