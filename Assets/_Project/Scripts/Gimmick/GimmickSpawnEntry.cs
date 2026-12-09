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
    [Tooltip("1回のプレイでの最大数（0は無制限）")]
    [SerializeField, Min(0)] private int _maxCount;
    [Tooltip("言葉の候補。空ならプレハブの WordCondition の言葉をそのまま使う")]
    [SerializeField] private string[] _words = Array.Empty<string>();
    [Tooltip("オンなら担当色を参加者の色から抽選する（プレハブに ColorCondition が必要）")]
    [SerializeField] private bool _usePlayerColor = true;

    public string Name => _name;
    public Gimmick Prefab => _prefab;
    public float Weight => _weight;
    public int MaxCount => _maxCount;
    public bool UsePlayerColor => _usePlayerColor;

    /// <summary>抽選で選ばれる言葉の候補（言葉を上書きしないときは空）。</summary>
    public IReadOnlyList<string> Words => _words ?? Array.Empty<string>();

    /// <summary>プレハブの言葉。WordCondition がなければ null。</summary>
    public string PrefabWord
    {
        get
        {
            WordCondition condition = _prefab != null ? _prefab.GetComponent<WordCondition>() : null;
            return condition != null ? condition.Word : null;
        }
    }

    /// <summary>設定が使えるか確認する。</summary>
    public bool Validate(out string error)
    {
        if (_prefab == null)
        {
            error = "「" + _name + "」のプレハブが空です";
            return false;
        }

        if (Words.Count > 0 && _prefab.GetComponent<WordCondition>() == null)
        {
            error = "「" + _name + "」は言葉を上書きしますが、プレハブに WordCondition がありません";
            return false;
        }

        if (_usePlayerColor && _prefab.GetComponent<ColorCondition>() == null)
        {
            error = "「" + _name + "」は担当色を抽選しますが、プレハブに ColorCondition がありません";
            return false;
        }

        if (!_usePlayerColor && _prefab.GetComponent<ColorCondition>() != null)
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
        if (Words.Count > 0)
        {
            words.AddRange(Words);
            return;
        }

        string word = PrefabWord;
        if (!string.IsNullOrEmpty(word)) words.Add(word);
    }
}
