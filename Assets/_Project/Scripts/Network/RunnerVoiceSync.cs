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
    [Tooltip("通信で共有するギミック。番号と道上の位置を全端末でそろえる")]
    [SerializeField] private Gimmick[] _gimmicks = Array.Empty<Gimmick>();
    [Tooltip("担当色の順に割り当てる認識用の仮名")]
    [SerializeField] private string[] _playerNames = { "リンゴ", "ハワイ", "バナナ", "レモン" };

    private readonly Dictionary<ulong, ulong> _lastSequenceByClient = new();
    private RunnerNetworkSync _network;
    private LeaderSwitch _leaderSwitch;
    private RunnerTrain _train;
    private readonly List<Gimmick> _registeredGimmicks = new();
    private Gimmick[] _orderedGimmicks = Array.Empty<Gimmick>();
    private bool _isConfigured;
    private bool _isSeeded;
    private bool _isListening;
    private ulong _validGimmickMask;
    private ulong _resolvedGimmickMask;
    private ulong _lastLocalSequence;

    public ulong OpenedObstacleMask => _resolvedGimmickMask;
    public float LeaderTrackPosition => _stage != null ? _stage.LeaderTrackPosition : 0f;
    public bool IsRecognizerReady => _voiceInput != null && _voiceInput.IsRecognizerReady;
    public IReadOnlyList<Gimmick> Gimmicks => _orderedGimmicks;

    // RunnerNetworkSync.Awake から Configure が先に呼ばれることがあるため、Awake ではなく初回利用時に取り込む。
    private void SeedFromInspector()
    {
        if (_isSeeded) return;
        _isSeeded = true;
        foreach (Gimmick gimmick in _gimmicks)
        {
            if (gimmick != null && !_registeredGimmicks.Contains(gimmick)) _registeredGimmicks.Add(gimmick);
        }
    }

    /// <summary>ギミックを登録する。接続前の設定(Configure)までに限る。</summary>
    public bool RegisterGimmick(Gimmick gimmick)
    {
        if (gimmick == null || _isConfigured)
        {
            Debug.LogWarning("[発話同期] ギミックの登録は接続前だけ可能です", this);
            return false;
        }

        SeedFromInspector();

        if (!_registeredGimmicks.Contains(gimmick)) _registeredGimmicks.Add(gimmick);
        return true;
    }

    /// <summary>ギミックの登録を解除する。接続前の設定(Configure)までに限る。</summary>
    public bool UnregisterGimmick(Gimmick gimmick)
    {
        if (_isConfigured)
        {
            Debug.LogWarning("[発話同期] ギミックの登録解除は接続前だけ可能です", this);
            return false;
        }

        SeedFromInspector();
        return _registeredGimmicks.Remove(gimmick);
    }

    /// <summary>接続前に設定を検証し、認識語を登録する。</summary>
    public bool Configure(RunnerNetworkSync network, RunnerTrain train, LeaderSwitch leaderSwitch, int capacity)
    {
        _network = network;
        _train = train;
        _leaderSwitch = leaderSwitch;
        SeedFromInspector();
        if (_voiceInput == null || _stage == null || capacity < 2 || capacity > 4 ||
            _playerNames == null || _playerNames.Length < capacity ||
            _registeredGimmicks.Count == 0 || _registeredGimmicks.Count > 64) return false;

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
        foreach (Gimmick gimmick in _registeredGimmicks)
        {
            string error = null;
            if (gimmick == null || !gimmick.IsConfiguredFor(train, leaderSwitch) ||
                gimmick.GimmickId < 0 || gimmick.GimmickId > 63 ||
                !IsFinite(gimmick.TrackPosition) || !IsFinite(gimmick.StopDistance) ||
                gimmick.TrackPosition < gimmick.StopDistance || gimmick.StopDistance < 0f ||
                gimmick.TrackPosition > _stage.TotalLength ||
                !gimmick.ValidateConditions(colors, out error))
            {
                Debug.LogWarning("[発話同期] ギミックの設定が不正です: " + (gimmick != null ? gimmick.name : "null") + " " + error, this);
                return false;
            }

            ulong bit = 1UL << gimmick.GimmickId;
            if ((mask & bit) != 0) return false;
            mask |= bit;

            var gimmickWords = new List<string>();
            gimmick.CollectRecognitionWords(gimmickWords);
            foreach (string word in gimmickWords)
            {
                if (!RunnerVoiceRequest.IsValid(1, word) || Normalize(word).Length == 0 ||
                    calls.Contains(Normalize(word))) return false;
                words.Add(word);
            }
        }
        _validGimmickMask = mask;
        _orderedGimmicks = _registeredGimmicks.OrderBy(gimmick => gimmick.TrackPosition - gimmick.StopDistance)
            .ThenBy(gimmick => gimmick.GimmickId).ToArray();
        _voiceInput.AddExtraWords(words);
        _isConfigured = true;
        return true;
    }

    public string GetPlayerName(int colorSlot) => _playerNames[colorSlot];
    public bool IsValidMask(ulong mask) => (mask & ~_validGimmickMask) == 0;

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
        _lastLocalSequence++;
        Debug.Log("[発話同期] 発話 #" + _lastLocalSequence + ": " + word, this);
        return _network.SendVoiceRequest(_lastLocalSequence, word);
    }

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
        Gimmick gimmick = _orderedGimmicks.FirstOrDefault(item => item != null && item.IsWaiting && !item.IsResolved);
        if (gimmick == null)
        {
            Debug.Log("[発話同期] 無効な呼びかけ、または判定待ちのギミックがありません: " + word, this);
            return false;
        }
        if (!gimmick.TryResolve(new GimmickContext(word, speaker, _leaderSwitch))) return false;
        _resolvedGimmickMask |= 1UL << gimmick.GimmickId;
        return true;
    }

    /// <summary>最も手前にある未突破のギミックだけを停止判定する。</summary>
    public void TickHost(float leaderTrackPosition)
    {
        if (!_isConfigured || _network == null || !_network.IsHost || !_network.IsPlaying || _network.IsEnding) return;
        foreach (Gimmick gimmick in _orderedGimmicks)
        {
            if (gimmick == null || gimmick.IsResolved) continue;
            if (!gimmick.IsWaiting) gimmick.TryWaitAtTrackPosition(leaderTrackPosition);
            break;
        }
    }

    /// <summary>ゲストでは状態を表示に反映するだけで、停止・突破を判定しない。</summary>
    public void ApplyOpenedObstacles(ulong mask)
    {
        if (!_isConfigured || _network == null || _network.IsHost || !IsValidMask(mask) ||
            (_resolvedGimmickMask & ~mask) != 0) return;
        foreach (Gimmick gimmick in _orderedGimmicks)
            if (gimmick != null && (mask & (1UL << gimmick.GimmickId)) != 0) gimmick.ApplyRemoteResolved();
        _resolvedGimmickMask = mask;
    }

    public void ResetRound() => ResetSession();

    public void ResetSession()
    {
        UpdateListening(false);
        _lastSequenceByClient.Clear();
        _lastLocalSequence = 0;
        _resolvedGimmickMask = 0;
        foreach (Gimmick gimmick in _orderedGimmicks)
            if (gimmick != null) gimmick.ResetNetworkState();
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
