using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 担当色の割り当てと先頭交代（ロジック）。聞き取った言葉が誰かの色の呼び方か名前と一致したら、その人を列の先頭にする。
/// 色の表示は RunnerIdentity、並び替えは RunnerTrain。誰が呼んでもよく、言い直しは何度でもできる。
/// </summary>
public class LeaderSwitch : MonoBehaviour
{
    [Serializable]
    public class LeaderColorEntry
    {
        [Tooltip("担当色")]
        public Color Color = Color.white;

        [Tooltip("色の呼び方")]
        public string CallWord = "";
    }

    private const int MaxMembers = 4;

    [Header("設定")]
    [Tooltip("担当色の表。列に入った順に上から割り当てる（仮: 赤・青・黄・緑）")]
    [SerializeField] private List<LeaderColorEntry> _colors = new List<LeaderColorEntry>
    {
        new LeaderColorEntry { Color = new Color(0.9f, 0.2f, 0.2f), CallWord = "あか" },
        new LeaderColorEntry { Color = new Color(0.2f, 0.4f, 0.9f), CallWord = "あお" },
        new LeaderColorEntry { Color = new Color(0.95f, 0.85f, 0.2f), CallWord = "きいろ" },
        new LeaderColorEntry { Color = new Color(0.2f, 0.75f, 0.35f), CallWord = "みどり" },
    };

    [Header("参照")]
    [SerializeField] private RunnerTrain _train;
    [Tooltip("声の入口。空ならキー確認だけ動く")]
    [SerializeField] private VoiceAbilityInput _voiceInput;

    private readonly Dictionary<string, RunnerMember> _membersByWord = new Dictionary<string, RunnerMember>();
    private readonly Dictionary<RunnerMember, RunnerIdentity> _identities = new Dictionary<RunnerMember, RunnerIdentity>();

    /// <summary>先頭が替わったときに呼ばれる（引数: 新しい先頭）。</summary>
    public event Action<RunnerMember> LeaderChanged;

    /// <summary>今の先頭。列がなければ null。</summary>
    public RunnerMember Leader => _train != null && _train.Order.Count > 0 ? _train.Order[0] : null;

    private void Awake()
    {
        if (_train == null)
        {
            Debug.LogWarning("[先頭交代] RunnerTrain が設定されていません", this);
            return;
        }

        Assign();

        if (_voiceInput != null)
        {
            _voiceInput.AddExtraWords(new List<string>(_membersByWord.Keys));
        }
    }

    private void OnEnable()
    {
        if (_voiceInput != null)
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
    }

    /// <summary>指定したプレイヤーの担当色・名前。列にいなければ null。</summary>
    public RunnerIdentity GetIdentity(RunnerMember member)
    {
        return member != null && _identities.TryGetValue(member, out RunnerIdentity identity) ? identity : null;
    }

    /// <summary>
    /// 言葉が誰かの色の呼び方か名前なら、その人を先頭にして true を返す。
    /// 表にない言葉・既に先頭の人なら何もせず false を返す。
    /// </summary>
    public bool TrySwitchTo(string word)
    {
        if (_train == null || !_membersByWord.TryGetValue(Normalize(word), out RunnerMember member))
        {
            return false;
        }

        if (Leader == member)
        {
            return false;
        }

        _train.MoveToFront(member);
        LeaderChanged?.Invoke(member);
        return true;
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
        string key = Normalize(word);
        if (key.Length == 0)
        {
            return;
        }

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
