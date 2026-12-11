using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>ギミックのランダム配置の設定データ。候補・確率・配置数・区間・最低間隔・シードをここで決める。</summary>
[CreateAssetMenu(fileName = "GimmickPlacementSettings", menuName = "P2HACKS/Gimmick Placement Settings")]
public class GimmickPlacementSettings : ScriptableObject
{
    [Header("候補")]
    [SerializeField] private List<GimmickSpawnEntry> _entries = new List<GimmickSpawnEntry>();

    [Header("配置")]
    [Tooltip("1プレイで置く固定配置以外のギミックの最小数")]
    [SerializeField, Min(0)] private int _minCount = 2;
    [Tooltip("同じく最大数")]
    [SerializeField, Min(0)] private int _maxCount = 4;
    [Tooltip("置ける区間の始まり（道上のm）")]
    [SerializeField, Min(0f)] private float _sectionStart = 10f;
    [Tooltip("置ける区間の終わり（道上のm）。0以下ならステージの終わりまで")]
    [SerializeField] private float _sectionEnd;
    [Tooltip("ギミック同士の最低間隔（m）。停止距離より大きくする")]
    [SerializeField, Min(0.1f)] private float _minSpacing = 8f;

    [Header("区間生成（有効なシーンのみ）")]
    [SerializeField, Min(1f)] private float _sectionLength = 20f;
    [SerializeField, Min(1f)] private float _startMargin = 20f;
    [SerializeField, Min(1f)] private float _endMargin = 20f;
    [Tooltip("ギミックの見た目・当たり判定を含めた必要な間隔（m）")]
    [SerializeField, Min(0.1f)] private float _gimmickClearance = 8f;
    public float SectionLength => _sectionLength;
    public float StartMargin => _startMargin;
    public float EndMargin => _endMargin;
    public float SectionMinSpacing => Mathf.Max(_minSpacing, _gimmickClearance);

    [Header("難易度（区間ランダム配置）")]
    [SerializeField] private GimmickDifficultyProfile _easy = new GimmickDifficultyProfile(1f, 4f, 4f);
    [SerializeField] private GimmickDifficultyProfile _normal = new GimmickDifficultyProfile(2f, 6f, 7f);
    [SerializeField] private GimmickDifficultyProfile _hard = new GimmickDifficultyProfile(4f, 8f, 10f);

    public GimmickDifficultyProfile GetDifficultyProfile(GameDifficulty difficulty)
    {
        switch (difficulty)
        {
            case GameDifficulty.Easy: return _easy;
            case GameDifficulty.Normal: return _normal;
            case GameDifficulty.Hard: return _hard;
            default: return null;
        }
    }

    [Header("生成と片付け")]
    [Tooltip("先頭の何m先まで生成するか（停止距離より十分大きく）")]
    [SerializeField, Min(5f)] private float _spawnAhead = 40f;
    [Tooltip("先頭の何m後ろまで残すか（突破済みだけ片付ける）")]
    [SerializeField, Min(0f)] private float _keepBehind = 20f;

    [Header("検証")]
    [Tooltip("オフにすると、開始前に音声認識の準備完了を待たない（マイクのない仮想プレイヤーでの検証用。本番はオン）")]
    [SerializeField] private bool _waitForRecognizer = true;
    [Tooltip("0以外なら毎回この乱数シードで抽選する（検証用。0は毎回ランダム）")]
    [SerializeField] private int _fixedSeed;

    public IReadOnlyList<GimmickSpawnEntry> Entries => _entries;
    public float SpawnAhead => _spawnAhead;
    public float KeepBehind => _keepBehind;
    public int FixedSeed => _fixedSeed;
    public bool WaitForRecognizer => _waitForRecognizer;

    /// <summary>抽選用の設定を作る。stageLength はステージの全長（m）。</summary>
    public GimmickPlacementRules CreateRules(float stageLength, Func<GimmickSpawnEntry, bool> canAppear = null)
    {
        var entries = new List<GimmickEntryRule>(_entries.Count);
        foreach (GimmickSpawnEntry entry in _entries)
        {
            int wordCount = entry.Words.Count;
            float stop = entry.Prefab != null ? entry.Prefab.StopDistance : 0f;
            float weight = canAppear == null || canAppear(entry) ? entry.Weight : 0f;
            entries.Add(new GimmickEntryRule(weight, entry.MaxCount, wordCount, entry.UsePlayerColor, stop, entry.Difficulty));
        }

        float end = _sectionEnd > 0f ? Mathf.Min(_sectionEnd, stageLength) : stageLength;
        return new GimmickPlacementRules(entries, _minCount, _maxCount, _sectionStart, end, _minSpacing);
    }

    /// <summary>設定が使えるか確認する。</summary>
    public bool Validate(out string error)
    {
        foreach (GameDifficulty difficulty in Enum.GetValues(typeof(GameDifficulty)))
        {
            var profile = GetDifficultyProfile(difficulty);
            if (profile == null) { error = "難易度設定がありません: " + difficulty; return false; }
            if (!profile.Validate(out error)) { error = difficulty + ": " + error; return false; }
        }
        if (_entries == null || _entries.Count == 0)
        {
            error = "出現候補が登録されていません";
            return false;
        }

        foreach (GimmickSpawnEntry entry in _entries)
        {
            if (entry == null)
            {
                error = "出現候補に空の項目があります";
                return false;
            }

            if (!entry.Validate(out error)) return false;
            if (_spawnAhead <= entry.Prefab.StopDistance + 1f)
            {
                error = "生成距離は停止距離より大きくしてください";
                return false;
            }
        }

        error = null;
        return true;
    }

    /// <summary>音声認識に登録が必要な言葉（抽選で使われうる全て）。</summary>
    public void CollectRecognitionWords(List<string> words)
    {
        foreach (GimmickSpawnEntry entry in _entries)
        {
            if (entry != null) entry.CollectRecognitionWords(words);
        }
    }

    /// <summary>設定の署名。通信で端末間の設定の違いを見つける。</summary>
    public int Signature()
    {
        unchecked
        {
            int hash = 17;
            foreach (GameDifficulty difficulty in Enum.GetValues(typeof(GameDifficulty)))
            {
                var profile = GetDifficultyProfile(difficulty);
                if (profile == null) { hash = hash * 31; continue; }
                hash = hash * 31 + HashFloat(profile.Initial);
                hash = hash * 31 + HashFloat(profile.Rise);
                hash = hash * 31 + HashFloat(profile.Limit);
            }
            hash = hash * 31 + _entries.Count;
            foreach (GimmickSpawnEntry entry in _entries)
            {
                hash = hash * 31 + entry.Difficulty;
                hash = hash * 31 + HashFloat(entry.Weight);
                hash = hash * 31 + entry.MaxCount;
                hash = hash * 31 + entry.Words.Count;
                hash = hash * 31 + (entry.UsePlayerColor ? 1 : 0);
                foreach (string word in entry.Words) hash = hash * 31 + StableHash(GimmickText.Normalize(word));
                hash = hash * 31 + (entry.PrefabWord != null ? StableHash(GimmickText.Normalize(entry.PrefabWord)) : 0);
                hash = hash * 31 + entry.WordNodeId;
                hash = hash * 31 + entry.ColorNodeId;
                if (entry.Prefab != null && entry.Prefab.HasConditionTree)
                {
                    var nodes = entry.Prefab.GetConditionNodes();
                    hash = hash * 31 + nodes.Count;
                    foreach (var node in nodes)
                    {
                        hash = hash * 31 + StableHash(node.GetType().FullName);
                        hash = hash * 31 + node.Children.Count;
                        hash = hash * 31 + node.RequiredCount;
                        hash = hash * 31 + (node.RequiresContinuousInput ? 1 : 0);
                        hash = hash * 31 + HashFloat(node.TimeLimitSeconds);
                        if (node is GimmickRoleCondition role)
                        {
                            hash = hash * 31 + StableHash(role.Role);
                            hash = hash * 31 + role.MaxMembers;
                        }
                        if (node is GimmickDecayCondition decay)
                        {
                            hash = hash * 31 + decay.IncreaseAmount;
                            hash = hash * 31 + HashFloat(decay.DecayPerSecond);
                            hash = hash * 31 + HashFloat(decay.DelaySeconds);
                            hash = hash * 31 + (decay.RequiresMaintenance ? 1 : 0);
                        }
                        if (node is GimmickParallelCondition parallel)
                            hash = hash * 31 + HashFloat(parallel.HoldSeconds);
                        if (node is GimmickSimultaneousCondition simultaneous)
                            hash = hash * 31 + HashFloat(simultaneous.WindowSeconds);
                        if (node is GimmickTimingCondition timing)
                        {
                            hash = hash * 31 + HashFloat(timing.PeriodSeconds);
                            hash = hash * 31 + HashFloat(timing.WindowSeconds);
                            hash = hash * 31 + HashFloat(timing.InitialDelaySeconds);
                        }
                        if (node is GimmickSpeechCondition speech)
                        {
                            hash = hash * 31 + StableHash(GimmickText.Normalize(speech.Word));
                            hash = hash * 31 + (int)speech.Speaker;
                            hash = hash * 31 + (int)speech.Volume;
                            hash = hash * 31 + (int)speech.Position;
                            hash = hash * 31 + StableHash(speech.SpeakerKey);
                            hash = hash * 31 + HashFloat(speech.RequiredColor.r);
                            hash = hash * 31 + HashFloat(speech.RequiredColor.g);
                            hash = hash * 31 + HashFloat(speech.RequiredColor.b);
                        }
                    }
                }
            }

            return hash;
        }
    }

    private static int HashFloat(float value) => StableHash(value.ToString("R", CultureInfo.InvariantCulture));

    // 端末・実行ごとに変わらないハッシュ（FNV-1a）。string.GetHashCode は使わない。
    private static int StableHash(string text)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in text)
            {
                hash = (hash ^ c) * 16777619;
            }

            return (int)hash;
        }
    }
}
