using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>各端末の認識結果を送信し、ホストだけで発話・障害物の判定を行う。</summary>
[RequireComponent(typeof(RunnerNetworkSync))]
public sealed class RunnerVoiceSync : MonoBehaviour
{
    [SerializeField] private VoiceAbilityInput _voiceInput;
    [SerializeField] private StageGenerator _stage;
    [Tooltip("通信で共有する固定の障害物。番号と道上の位置を全端末でそろえる")]
    [SerializeField] private WordObstacle[] _obstacles = Array.Empty<WordObstacle>();
    [Tooltip("担当色の順に割り当てる認識用の仮名")]
    [SerializeField] private string[] _playerNames = { "リンゴ", "ハワイ", "バナナ", "レモン" };

    private readonly Dictionary<ulong, ulong> _lastSequenceByClient = new();
    private RunnerNetworkSync _network;
    private LeaderSwitch _leaderSwitch;
    private RunnerTrain _train;
    private WordObstacle[] _orderedObstacles = Array.Empty<WordObstacle>();
    private bool _isConfigured;
    private bool _isListening;
    private ulong _validObstacleMask;
    private ulong _openedObstacleMask;
    private ulong _lastLocalSequence;
    private string _lastLocalWord = "";

    public ulong OpenedObstacleMask => _openedObstacleMask;
    public float LeaderTrackPosition => _stage != null ? _stage.LeaderTrackPosition : 0f;
    public bool IsRecognizerReady => _voiceInput != null && _voiceInput.IsRecognizerReady;
    public string LastLocalWord => _lastLocalWord;
    public ulong LastLocalSequence => _lastLocalSequence;
    public IReadOnlyList<WordObstacle> Obstacles => _orderedObstacles;

    /// <summary>接続前に設定を検証し、認識語を登録する。</summary>
    public bool Configure(RunnerNetworkSync network, RunnerTrain train, LeaderSwitch leaderSwitch, int capacity)
    {
        _network = network;
        _train = train;
        _leaderSwitch = leaderSwitch;
        if (_voiceInput == null || !_voiceInput.IsRecognitionOnly || _stage == null || capacity < 2 || capacity > 4 ||
            _playerNames == null || _playerNames.Length < capacity ||
            _obstacles == null || _obstacles.Length == 0 || _obstacles.Length > 64) return false;

        var calls = new HashSet<string>();
        var words = new List<string>();
        var colors = new List<Color>();
        for (int i = 0; i < capacity; i++)
        {
            if (!leaderSwitch.TryGetColorEntry(i, out Color color, out string callWord) ||
                !AddCallWord(callWord, calls, words) || !AddCallWord(_playerNames[i], calls, words)) return false;
            colors.Add(color);
        }
        ulong mask = 0;
        foreach (WordObstacle obstacle in _obstacles)
        {
            if (obstacle == null || !obstacle.IsConfiguredFor(train, leaderSwitch) ||
                obstacle.ObstacleId < 0 || obstacle.ObstacleId > 63 ||
                !IsFinite(obstacle.TrackPosition) || !IsFinite(obstacle.StopDistance) ||
                obstacle.TrackPosition < obstacle.StopDistance || obstacle.StopDistance < 0f ||
                obstacle.TrackPosition > _stage.TotalLength ||
                !colors.Any(color => SameColor(color, obstacle.RequiredColor)) ||
                !RunnerVoiceRequest.IsValid(1, obstacle.Word) ||
                Normalize(obstacle.Word).Length == 0 || calls.Contains(Normalize(obstacle.Word))) return false;
            ulong bit = 1UL << obstacle.ObstacleId;
            if ((mask & bit) != 0) return false;
            mask |= bit;
            words.Add(obstacle.Word);
        }
        _validObstacleMask = mask;
        _orderedObstacles = _obstacles.OrderBy(obstacle => obstacle.TrackPosition - obstacle.StopDistance)
            .ThenBy(obstacle => obstacle.ObstacleId).ToArray();
        _voiceInput.AddExtraWords(words);
        _isConfigured = true;
        return true;
    }

    public string GetPlayerName(int colorSlot) => _playerNames[colorSlot];
    public bool IsValidMask(ulong mask) => (mask & ~_validObstacleMask) == 0;

    private static bool AddCallWord(string word, HashSet<string> calls, List<string> words)
    {
        if (!RunnerVoiceRequest.IsValid(1, word) || Encoding.UTF8.GetByteCount(word) > 61) return false;
        string normalized = Normalize(word);
        if (normalized.Length == 0 || !calls.Add(normalized)) return false;
        words.Add(word);
        return true;
    }

    private static string Normalize(string word) => new string((word ?? "").Where(c => !char.IsWhiteSpace(c) && c != '！' && c != '!').ToArray());
    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool SameColor(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.01f && Mathf.Abs(a.g - b.g) < 0.01f && Mathf.Abs(a.b - b.b) < 0.01f;

    /// <summary>開始済みのルームだけで認識結果を受け付ける。</summary>
    public void UpdateListening(bool listening)
    {
        if (!_isConfigured || _isListening == listening) return;
        _isListening = listening;
        if (listening)
        {
            _voiceInput.Heard += HandleHeard;
            _voiceInput.SetNetworkListening(true);
        }
        else
        {
            _voiceInput.Heard -= HandleHeard;
            _voiceInput.SetNetworkListening(false);
        }
    }

    private void HandleHeard(VoiceHeard heard) => SubmitLocalUtterance(heard.Text);

    /// <summary>発話ごとに番号を増やし、認識した言葉だけを送る。</summary>
    public bool SubmitLocalUtterance(string word)
    {
        if (!_isConfigured || _network == null || !_network.IsConnected || !_network.IsPlaying ||
            _network.IsEnding || _lastLocalSequence == ulong.MaxValue ||
            !RunnerVoiceRequest.IsValid(_lastLocalSequence + 1, word)) return false;
        _lastLocalWord = word;
        _lastLocalSequence++;
        Debug.Log("[発話同期] 発話 #" + _lastLocalSequence + ": " + word, this);
        return _network.SendVoiceRequest(_lastLocalSequence, word);
    }

    /// <summary>検証用。同じ番号・言葉を再送する。通常の発話は新しい番号を使用する。</summary>
    public bool ResendLastUtterance() => _network != null && _lastLocalSequence != 0 &&
        _network.SendVoiceRequest(_lastLocalSequence, _lastLocalWord);

    /// <summary>送信元IDから特定された話者だけを受け取る。重複は判定前に除外する。</summary>
    public bool ProcessRequest(ulong clientId, ulong sequence, string word, RunnerMember speaker)
    {
        if (!_isConfigured || _network == null || !_network.IsHost || !_network.IsPlaying || _network.IsEnding ||
            !_train.HasLocalAuthority || !_network.TryGetMember(clientId, out RunnerMember actualSpeaker) ||
            actualSpeaker != speaker || !RunnerVoiceRequest.IsValid(sequence, word)) return false;
        if (_lastSequenceByClient.TryGetValue(clientId, out ulong last) && sequence <= last)
        {
            Debug.Log("[発話同期] 重複または古い発話を拒否: ID " + clientId + " #" + sequence, this);
            return false;
        }
        _lastSequenceByClient[clientId] = sequence;
        Debug.Log("[発話同期] 話者: " + speaker.name + " / #" + sequence + " / " + word, this);

        // 一つの発話を二つの操作に使わない。呼びかけを優先し、残りは停止中の障害物へ渡す。
        if (_leaderSwitch.IsCallWord(word)) return _leaderSwitch.TrySwitchTo(word, speaker);
        WordObstacle obstacle = _orderedObstacles.FirstOrDefault(item => item != null && item.IsWaiting && !item.IsOpen);
        if (obstacle == null)
        {
            Debug.Log("[発話同期] 無効な呼びかけ、または判定待ちの障害物がありません: " + word, this);
            return false;
        }
        if (!obstacle.TryOpen(word, speaker)) return false;
        _openedObstacleMask |= 1UL << obstacle.ObstacleId;
        return true;
    }

    /// <summary>最も手前にある未開放の障害物だけを停止判定する。</summary>
    public void TickHost(float leaderTrackPosition)
    {
        if (!_isConfigured || _network == null || !_network.IsHost || !_network.IsPlaying || _network.IsEnding) return;
        foreach (WordObstacle obstacle in _orderedObstacles)
        {
            if (obstacle == null || obstacle.IsOpen) continue;
            if (!obstacle.IsWaiting) obstacle.TryWaitAtTrackPosition(leaderTrackPosition);
            break;
        }
    }

    /// <summary>ゲストでは状態を表示に反映するだけで、停止・突破を判定しない。</summary>
    public void ApplyOpenedObstacles(ulong mask)
    {
        if (!_isConfigured || _network == null || _network.IsHost || !IsValidMask(mask) ||
            (_openedObstacleMask & ~mask) != 0) return;
        foreach (WordObstacle obstacle in _orderedObstacles)
            if (obstacle != null && (mask & (1UL << obstacle.ObstacleId)) != 0) obstacle.ApplyRemoteOpened();
        _openedObstacleMask = mask;
    }

    public void ResetRound() => ResetSession();

    public void ResetSession()
    {
        UpdateListening(false);
        _lastSequenceByClient.Clear();
        _lastLocalSequence = 0;
        _lastLocalWord = "";
        _openedObstacleMask = 0;
        foreach (WordObstacle obstacle in _orderedObstacles)
            if (obstacle != null) obstacle.ResetNetworkState();
    }

    private void OnDestroy()
    {
        if (_voiceInput != null)
        {
            _voiceInput.Heard -= HandleHeard;
            _voiceInput.SetNetworkListening(false);
        }
    }
}
