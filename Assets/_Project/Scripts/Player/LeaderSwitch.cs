using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 担当色の割り当てと先頭交代（ロジック）。オフラインの割り当てを維持し、通信時は受信した担当情報を使う。
/// </summary>
public class LeaderSwitch : MonoBehaviour
{
    [Serializable]
    public class LeaderColorEntry
    {
        [Tooltip("担当色")]
        [FormerlySerializedAs("Color")]
        [SerializeField] private Color _color = UnityEngine.Color.white;

        [Tooltip("色の呼び方")]
        [FormerlySerializedAs("CallWord")]
        [SerializeField] private string _callWord = "";

        public Color Color => _color;
        public string CallWord => _callWord;

        public LeaderColorEntry() { }

        public LeaderColorEntry(Color color, string callWord)
        {
            _color = color;
            _callWord = callWord;
        }
    }

    private const int MaxMembers = 4;

    [Header("設定")]
    [Tooltip("担当色の表。列に入った順に上から割り当てる（仮: 赤・青・黄・緑）")]
    [SerializeField] private List<LeaderColorEntry> _colors = new List<LeaderColorEntry>
    {
        new LeaderColorEntry(new Color(0.9f, 0.2f, 0.2f), "あか"),
        new LeaderColorEntry(new Color(0.2f, 0.4f, 0.9f), "あお"),
        new LeaderColorEntry(new Color(0.95f, 0.85f, 0.2f), "きいろ"),
        new LeaderColorEntry(new Color(0.2f, 0.75f, 0.35f), "みどり"),
    };

    [Header("参照")]
    [SerializeField] private RunnerTrain _train;
    [Tooltip("声の入口。空ならキー確認だけ動く")]
    [SerializeField] private VoiceAbilityInput _voiceInput;

    private readonly Dictionary<string, RunnerMember> _membersByWord = new Dictionary<string, RunnerMember>();
    private readonly Dictionary<RunnerMember, RunnerIdentity> _identities = new Dictionary<RunnerMember, RunnerIdentity>();
    private RunnerMember _lastNetworkLeader;

    public event Action<RunnerMember> LeaderChanged;
    public RunnerMember Leader => _train != null && _train.Order.Count > 0 ? _train.Order[0] : null;

    private void Awake()
    {
        if (_train == null)
        {
            Debug.LogWarning("[先頭交代] RunnerTrain が設定されていません", this);
            return;
        }

        // 通信モードではホストから割り当てられた色・名前を使用する。
        if (!_train.IsNetworkControlled)
        {
            Assign();
            if (_voiceInput != null)
                _voiceInput.AddExtraWords(new List<string>(_membersByWord.Keys));
        }
    }

    private void OnEnable()
    {
        if (_train != null && _train.IsNetworkControlled)
        {
            _lastNetworkLeader = Leader;
            _train.OrderChanged += HandleOrderChanged;
        }
        else if (_voiceInput != null)
        {
            _voiceInput.Heard += HandleHeard;
        }
    }

    private void OnDisable()
    {
        if (_train != null) _train.OrderChanged -= HandleOrderChanged;
        if (_voiceInput != null) _voiceInput.Heard -= HandleHeard;
    }

    public RunnerIdentity GetIdentity(RunnerMember member)
    {
        return member != null && _identities.TryGetValue(member, out RunnerIdentity identity) ? identity : null;
    }

    /// <summary>既存の呼び方・名前の表に含まれるか。</summary>
    public bool IsCallWord(string word) => _membersByWord.ContainsKey(SpeechText.Normalize(word));

    /// <summary>登録済みのプレイヤー名による呼びかけか。</summary>
    public bool IsNameCallWord(string word)
    {
        string key = SpeechText.Normalize(word);
        return key.Length > 0 &&
            _membersByWord.TryGetValue(key, out RunnerMember member) &&
            _identities.TryGetValue(member, out RunnerIdentity identity) &&
            key == SpeechText.Normalize(identity.PlayerName);
    }

    /// <summary>発話による交代は現在の先頭だけが指示できる。</summary>
    public bool TrySwitchTo(string word, RunnerMember speaker)
    {
        if (_train == null || !_train.HasLocalAuthority) return false;
        if (speaker == null || speaker != Leader)
        {
            Debug.Log("[先頭交代] 拒否: 話者が先頭ではありません", this);
            return false;
        }
        if (!TrySwitchTo(word))
        {
            Debug.Log("[先頭交代] 変化なし: 自分自身または無効な呼びかけ", this);
            return false;
        }
        return true;
    }

    public bool TrySwitchTo(string word)
    {
        if (_train == null || !_train.HasLocalAuthority || !_membersByWord.TryGetValue(SpeechText.Normalize(word), out RunnerMember member))
            return false;
        if (Leader == member) return false;
        _train.MoveToFront(member);
        if (Leader != member) return false;
        // 通信時は OrderChanged から一度だけ通知する。
        if (!_train.IsNetworkControlled) LeaderChanged?.Invoke(member);
        return true;
    }

    public bool TryGetColorEntry(int index, out Color color, out string callWord)
    {
        color = Color.white;
        callWord = "";
        if (_colors == null || index < 0 || index >= _colors.Count || _colors[index] == null) return false;
        color = _colors[index].Color;
        callWord = _colors[index].CallWord ?? "";
        return SpeechText.Normalize(callWord).Length > 0;
    }

    /// <summary>通信時の対応表だけを更新する。色・名前を上書きしない。</summary>
    public void RefreshNetworkIdentities(IReadOnlyList<RunnerMember> members)
    {
        if (_train == null || !_train.IsNetworkControlled) return;
        _membersByWord.Clear();
        _identities.Clear();
        foreach (RunnerMember member in members)
        {
            RunnerIdentity identity = member != null ? member.GetComponent<RunnerIdentity>() : null;
            if (identity == null) continue;
            _identities[member] = identity;
            Register(identity.CallWord, member);
            Register(identity.PlayerName, member);
        }
    }

    private void HandleOrderChanged()
    {
        RunnerMember leader = Leader;
        if (_lastNetworkLeader == leader) return;
        _lastNetworkLeader = leader;
        // 列が空になったときは従来の非nullの先頭通知の契約を維持する。
        if (leader != null) LeaderChanged?.Invoke(leader);
    }

    private void Assign()
    {
        IReadOnlyList<RunnerMember> members = _train.Members;
        if (members.Count < 2 || members.Count > MaxMembers)
        {
            Debug.LogWarning("[先頭交代] プレイヤーは2〜" + MaxMembers + "人にしてください。今は " + members.Count + " 人です。", this);
        }

        for (int i = 0; i < members.Count; i++)
        {
            RunnerMember member = members[i];
            RunnerIdentity identity = member != null ? member.GetComponent<RunnerIdentity>() : null;
            if (identity == null)
            {
                Debug.LogWarning("[先頭交代] RunnerIdentity がありません: " + (member != null ? member.name : "(空)"), this);
                continue;
            }

            if (i >= _colors.Count)
            {
                Debug.LogWarning("[先頭交代] 担当色の表が足りません。" + identity.PlayerName + " に色を割り当てません", this);
                continue;
            }

            identity.Assign(_colors[i].Color, _colors[i].CallWord);
            _identities[member] = identity;
            Register(identity.CallWord, member);
            Register(identity.PlayerName, member);
        }
    }

    private void Register(string word, RunnerMember member)
    {
        string key = SpeechText.Normalize(word);
        if (key.Length == 0) return;
        if (_membersByWord.TryGetValue(key, out RunnerMember existing) && existing != member)
        {
            Debug.LogWarning("[先頭交代] 呼び方か名前が重複しているので外しました: " + word, this);
            return;
        }
        _membersByWord[key] = member;
    }

    private void HandleHeard(VoiceHeard heard)
    {
        TrySwitchTo(heard.Text);
    }
}
