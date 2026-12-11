using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>ランダム配置の出現候補1種。プレハブ（Gimmick）と、抽選で上書きする言葉・担当色の範囲を持つ。</summary>
[Serializable]
public class GimmickSpawnEntry
{
    [Tooltip("管理用の名前")]
    [SerializeField] private string _name = "Door";
    [Tooltip("生成するギミックのプレハブ（Gimmick と条件・演出が付いたもの）")]
    [SerializeField] private Gimmick _prefab;
    [Tooltip("出現の重み（大きいほど出やすい。0なら出ない）")]
    [SerializeField, Min(0f)] private float _weight = 1f;
    [Tooltip("ギミックの難易度（1〜10）")]
    [SerializeField, Range(1, 10)] private int _difficulty = 1;
    [Tooltip("1回のプレイでの最大数（0は無制限）")]
    [SerializeField, Min(0)] private int _maxCount;
    [Tooltip("言葉の候補。空ならプレハブの WordCondition の言葉をそのまま使う")]
    [SerializeField] private string[] _words = Array.Empty<string>();
    [Tooltip("オンなら担当色を参加者の色から抽選する（プレハブに ColorCondition が必要）")]
    [SerializeField] private bool _usePlayerColor = true;

    [Tooltip("新構造で言葉を上書きする条件番号。-1は候補が1つの場合に自動選択")]
    [SerializeField, Min(-1)] private int _wordNodeId = -1;
    [Tooltip("新構造で担当色を上書きする条件番号。-1は候補が1つの場合に自動選択")]
    [SerializeField, Min(-1)] private int _colorNodeId = -1;

    public int WordNodeId => _wordNodeId;
    public int ColorNodeId => _colorNodeId;
    public string Name => _name;
    public Gimmick Prefab => _prefab;
    public float Weight => _weight;
    public int Difficulty => _difficulty;
    public int MaxCount => _maxCount;
    public bool UsePlayerColor => _usePlayerColor;

    /// <summary>抽選で選ばれる言葉の候補（言葉を上書きしないときは空）。</summary>
    public IReadOnlyList<string> Words => _words ?? Array.Empty<string>();

    /// <summary>プレハブの言葉。WordCondition がなければ null。</summary>
    public string PrefabWord
    {
        get
        {
            if (_prefab != null && _prefab.HasConditionTree)
                return FindTarget(_prefab, true)?.Word;
            WordCondition condition = _prefab != null ? _prefab.GetComponent<WordCondition>() : null;
            return condition != null ? condition.Word : null;
        }
    }

    // 抽選の上書き対象を明示する。複数候補を無断で一括変更しない。
    private GimmickSpeechCondition FindTarget(Gimmick gimmick, bool word)
    {
        if (gimmick == null || !gimmick.HasConditionTree) return null;
        int id = word ? _wordNodeId : _colorNodeId;
        var nodes = gimmick.GetConditionNodes();
        GimmickSpeechCondition target = null;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (id >= 0 && id != i) continue;
            if (!(nodes[i] is GimmickSpeechCondition speech)) continue;
            bool eligible = word ? GimmickText.Normalize(speech.Word).Length > 0
                : speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color;
            if (!eligible) continue;
            if (target != null) return null;
            target = speech;
        }
        return target;
    }

    public void ApplyOverrides(Gimmick instance, int wordIndex, Color? color)
    {
        if (instance.HasConditionTree)
        {
            if (wordIndex >= 0) FindTarget(instance, true)?.SetWord(Words[wordIndex]);
            if (color.HasValue) FindTarget(instance, false)?.SetRequiredColor(color.Value);
        }
        else
        {
            if (wordIndex >= 0) instance.GetComponent<WordCondition>()?.SetWord(Words[wordIndex]);
            if (color.HasValue) instance.GetComponent<ColorCondition>()?.SetRequiredColor(color.Value);
        }
    }

    /// <summary>現在の参加者で条件ツリーを完了できる候補か。</summary>
    public bool CanAppear(IReadOnlyList<Color> colors, IReadOnlyList<string> aliases)
    {
        if (_prefab == null || colors == null || colors.Count == 0) return false;
        if (!_prefab.HasConditionTree) return true;
        var nodes = _prefab.GetConditionNodes();
        if (nodes.Count == 0 || !GimmickRoleCondition.ValidateRoles(_prefab.ConditionRoot, colors.Count, out _)) return false;
        var colorTarget = _usePlayerColor ? FindTarget(_prefab, false) : null;
        if (_usePlayerColor && colorTarget == null) return false;
        // ORを含む場合は選択肢単位で成立可能性を評価する。
        // 抽選で色を上書きする場合、どの抽選結果でも突破できる候補に限る。
        if (ContainsOr(nodes))
        {
            if (colorTarget == null)
                return TryGetPossibleSpeakers(_prefab.ConditionRoot, colors, aliases, null, -1, out _);
            for (int i = 0; i < colors.Count; i++)
                if (!TryGetPossibleSpeakers(_prefab.ConditionRoot, colors, aliases, colorTarget, i, out _)) return false;
            return true;
        }
        foreach (var node in nodes)
        {
            if (node.RequiredCount == 0) return false;
            // 参加人数や担当の固定で、人数条件を満たせない候補は出さない。
            if (node.HasPeopleCondition &&
                Gimmick.MaxSpeakers(node, colors.Count) < node.RequiredPeople(colors.Count)) return false;
            if (!(node is GimmickSpeechCondition speech)) continue;
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.Color && speech != colorTarget)
            {
                bool found = false;
                foreach (var color in colors) found |= GimmickSpeechCondition.SameColor(color, speech.RequiredColor);
                if (!found) return false;
            }
            if (speech.Speaker == GimmickSpeechCondition.SpeakerMode.CallWord)
            {
                bool found = false;
                foreach (string alias in aliases)
                    found |= GimmickText.Normalize(alias) == GimmickText.Normalize(speech.SpeakerKey);
                if (!found) return false;
            }
        }
        return true;
    }

    private static bool ContainsOr(IReadOnlyList<GimmickConditionNode> nodes)
    {
        foreach (var node in nodes)
            if (node is GimmickOrCondition) return true;
        return false;
    }

    // 成立可能な部分木が受理できる話者の集合を求める。
    // ORは成立可能な選択肢が1つあればよく、AND・順序はすべて必要。
    private static bool TryGetPossibleSpeakers(GimmickConditionNode node, IReadOnlyList<Color> colors,
        IReadOnlyList<string> aliases, GimmickSpeechCondition colorTarget, int colorIndex, out int mask)
    {
        mask = 0;
        if (node.RequiredCount == 0) return false;
        if (node.Children.Count > 0)
        {
            bool isOr = node is GimmickOrCondition;
            bool hasPossibleChild = false;
            foreach (var child in node.Children)
            {
                if (TryGetPossibleSpeakers(child, colors, aliases, colorTarget, colorIndex, out int childMask))
                {
                    mask |= childMask;
                    hasPossibleChild = true;
                }
                else if (!isOr) return false;
            }
            if (!hasPossibleChild) return false;
        }
        else if (node is GimmickSpeechCondition speech)
        {
            switch (speech.Speaker)
            {
                case GimmickSpeechCondition.SpeakerMode.Color:
                    for (int i = 0; i < colors.Count; i++)
                        if (speech == colorTarget ? i == colorIndex : GimmickSpeechCondition.SameColor(colors[i], speech.RequiredColor))
                            mask |= 1 << i;
                    break;
                case GimmickSpeechCondition.SpeakerMode.CallWord:
                    // スポナーは参加者ごとに呼びかけ語と名前の順で渡す。
                    if (aliases == null) return false;
                    for (int i = 0; i < aliases.Count; i++)
                        if (GimmickText.Normalize(aliases[i]) == GimmickText.Normalize(speech.SpeakerKey))
                            mask |= aliases.Count == colors.Count * 2 ? 1 << (i / 2) : (1 << colors.Count) - 1;
                    break;
                case GimmickSpeechCondition.SpeakerMode.Role:
                case GimmickSpeechCondition.SpeakerMode.ExceptRole:
                    // 役割人数と成立順は事前確認済み。実際の色はプレイ中に決まる。
                    mask = (1 << colors.Count) - 1;
                    break;
                default:
                    mask = (1 << colors.Count) - 1;
                    break;
            }
        }
        else return false;

        int count = 0;
        for (int i = 0; i < colors.Count; i++)
            if ((mask & (1 << i)) != 0) count++;
        return count >= node.RequiredPeople(colors.Count);
    }

    /// <summary>設定が使えるか確認する。</summary>
    public bool Validate(out string error)
    {
        if (_difficulty < 1 || _difficulty > 10 || float.IsNaN(_weight) || float.IsInfinity(_weight) || _weight < 0f)
        { error = "「" + _name + "」の難易度または基本出現重みが不正です"; return false; }
        if (_prefab == null)
        {
            error = "「" + _name + "」のプレハブが空です";
            return false;
        }

        if (_prefab.HasConditionTree)
        {
            if (!GimmickConditionEvaluator.TryFlatten(_prefab.ConditionRoot, out _, out error)) return false;
            if (Words.Count > 0 && FindTarget(_prefab, true) == null)
            { error = "「" + _name + "」の言葉の上書き先を1つ指定してください"; return false; }
            if (_usePlayerColor && FindTarget(_prefab, false) == null)
            { error = "「" + _name + "」の担当色の上書き先を1つ指定してください"; return false; }
        }
        else if (Words.Count > 0 && _prefab.GetComponent<WordCondition>() == null)
        {
            error = "「" + _name + "」は言葉を上書きしますが、プレハブに WordCondition がありません";
            return false;
        }

        if (!_prefab.HasConditionTree && _usePlayerColor && _prefab.GetComponent<ColorCondition>() == null)
        {
            error = "「" + _name + "」は担当色を抽選しますが、プレハブに ColorCondition がありません";
            return false;
        }

        if (!_prefab.HasConditionTree && !_usePlayerColor && _prefab.GetComponent<ColorCondition>() != null)
        {
            error = "「" + _name + "」は担当色を抽選しませんが、プレハブの ColorCondition の色は固定で、その色の参加者がいないと突破できません。ColorCondition を外してください";
            return false;
        }

        foreach (string word in Words)
        {
            if (GimmickText.Normalize(word).Length == 0)
            {
                error = "「" + _name + "」の言葉の候補に空があります";
                return false;
            }
        }

        error = null;
        return true;
    }

    /// <summary>音声認識に登録が必要な言葉を追加する（抽選で使われうる全て）。</summary>
    public void CollectRecognitionWords(List<string> words)
    {
        if (_prefab != null && _prefab.HasConditionTree)
        {
            var target = Words.Count > 0 ? FindTarget(_prefab, true) : null;
            foreach (var node in _prefab.GetConditionNodes())
                if (node != target) node.CollectRecognitionWords(words);
            if (target != null) words.AddRange(Words);
            return;
        }
        if (Words.Count > 0)
        {
            words.AddRange(Words);
            return;
        }

        string word = PrefabWord;
        if (!string.IsNullOrEmpty(word)) words.Add(word);
    }
}
