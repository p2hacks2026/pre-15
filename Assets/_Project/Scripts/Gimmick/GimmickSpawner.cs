using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ギミックのランダム配置を扱う。ホストの抽選・計画の検証と、計画に沿ったオブジェクトの生成・片付けを行う。
/// 先頭の前方 SpawnAhead m で生成し、後方 KeepBehind m を過ぎた突破済みだけを片付ける。
/// 進捗・突破の状態は RunnerVoiceSync が持つため、片付けても失われない。
/// </summary>
public class GimmickSpawner : MonoBehaviour
{
    private const int MaxGimmicks = 64;

    [Tooltip("候補・確率・配置数・区間などの設定データ")]
    [SerializeField] private GimmickPlacementSettings _settings;
    [SerializeField] private StageGenerator _stage;
    [SerializeField] private RunnerTrain _train;
    [SerializeField] private LeaderSwitch _leaderSwitch;
    [Tooltip("生成したギミックに渡す声の入口")]
    [SerializeField] private VoiceAbilityInput _voiceInput;
    [Tooltip("生成・片付けを知らせる先")]
    [SerializeField] private RunnerVoiceSync _voiceSync;

    private readonly Dictionary<int, Gimmick> _spawned = new Dictionary<int, Gimmick>();
    private GameObject _holder;
    private GimmickPlacementPlan _plan;

    public GimmickPlacementPlan Plan => _plan;

    /// <summary>開始前に音声認識の準備完了を待つか（設定データによる。既定はオン）。</summary>
    public bool WaitForRecognizer => _settings == null || _settings.WaitForRecognizer;

    /// <summary>参照が足りているか。</summary>
    public bool IsConfiguredFor(RunnerTrain train, LeaderSwitch leaderSwitch) =>
        IsConfiguredFor(train, leaderSwitch, out _);

    /// <summary>参照不足・不一致を個別に報告する。Awakeの順序には依存しない。</summary>
    public bool IsConfiguredFor(RunnerTrain train, LeaderSwitch leaderSwitch, out string error)
    {
        var missing = new List<string>();
        if (_settings == null) missing.Add("Settings が未設定");
        if (_stage == null) missing.Add("Stage が未設定");
        if (_voiceSync == null) missing.Add("Voice Sync が未設定");
        if (_voiceInput == null) missing.Add("Voice Input が未設定");
        if (_train == null || _train != train) missing.Add("Train が列同期と不一致");
        if (_leaderSwitch == null || _leaderSwitch != leaderSwitch) missing.Add("Leader Switch が列同期と不一致");
        error = missing.Count == 0 ? null : string.Join(" / ", missing);
        return missing.Count == 0;
    }

    /// <summary>設定が使えるか確認する。</summary>
    public bool ValidateSettings(out string error)
    {
        if (_settings == null)
        {
            error = "配置の設定データが空です";
            return false;
        }

        return _settings.Validate(out error);
    }

    /// <summary>抽選で使われうる全ての言葉を追加する。</summary>
    public void CollectRecognitionWords(List<string> words)
    {
        if (_settings != null) _settings.CollectRecognitionWords(words);
    }

    /// <summary>ホストが計画を抽選する。colorSlots は参加者がいる色の番号。</summary>
    public bool TryGeneratePlan(IReadOnlyList<int> colorSlots, IReadOnlyList<(int id, float position)> fixedGimmicks,
        ulong roundId, out GimmickPlacementPlan plan, out string error) =>
        TryGeneratePlan(colorSlots, fixedGimmicks, GameRuleSettings.DefaultSectionCount, roundId, out plan, out error);

    public bool TryGeneratePlan(IReadOnlyList<int> colorSlots, IReadOnlyList<(int id, float position)> fixedGimmicks,
        int sectionCount, ulong roundId, out GimmickPlacementPlan plan, out string error) =>
        TryGeneratePlan(colorSlots, fixedGimmicks, sectionCount, GameDifficulty.Normal, roundId, out plan, out error);

    public bool TryGeneratePlan(IReadOnlyList<int> colorSlots, IReadOnlyList<(int id, float position)> fixedGimmicks,
        int sectionCount, GameDifficulty difficulty, ulong roundId, out GimmickPlacementPlan plan, out string error)
    {
        plan = null;
        if (_settings == null || _stage == null)
        {
            error = "配置の設定が不足しています";
            return false;
        }

        int seed = _settings.FixedSeed;
        if (seed == 0)
        {
            unchecked
            {
                seed = (int)(DateTime.UtcNow.Ticks ^ Guid.NewGuid().GetHashCode());
            }

            if (seed == 0) seed = 1;
        }

        var colors = new List<Color>();
        var aliases = new List<string>();
        foreach (int slot in colorSlots)
        {
            if (!_leaderSwitch.TryGetColorEntry(slot, out Color color, out string callWord))
            { error = "参加者の担当色が不正です"; return false; }
            colors.Add(color);
            aliases.Add(callWord);
            aliases.Add(_voiceSync.GetPlayerName(slot));
        }

        GimmickPlacementRules rules = _settings.CreateRules(_stage.TotalLength, entry =>
        {
            bool canAppear = entry.CanAppear(colors, aliases);
            if (!canAppear && entry.Weight > 0f)
                Debug.LogWarning("[ランダム配置] 現在の参加者では成立できない候補を除外: " + entry.Name, this);
            return canAppear;
        });
        bool isGenerated;
        if (_stage.UsesSectionLayout)
        {
            if (sectionCount < GameRuleSettings.MinSectionCount || sectionCount > GameRuleSettings.MaxSectionCount)
            { error = "区間数が範囲外です"; return false; }
            var profile = _settings.GetDifficultyProfile(difficulty);
            if (profile == null) { error = "難易度設定がありません"; return false; }
            if (!profile.Validate(out error)) return false;
            isGenerated = TryGenerateSectionPlan(rules, colorSlots, fixedGimmicks, sectionCount, seed, roundId, out plan, out error, profile);
        }
        else
            isGenerated = GimmickPlacementGenerator.TryGenerate(rules, colorSlots, fixedGimmicks, seed, roundId,
                _settings.Signature(), out plan, out error);
        if (isGenerated)
        {
            Debug.Log("[ランダム配置] 抽選しました: シード " + seed + " / " + plan.Items.Count + " 個", this);
#if UNITY_EDITOR
            if (plan.Layout != null)
            {
                var details = new List<string>();
                var profile = _settings.GetDifficultyProfile(difficulty);
                foreach (var item in plan.Items)
                {
                    var entry = _settings.Entries[item.EntryIndex];
                    float progress = GimmickDifficultyCalculator.CalculateProgress(item.TrackPosition, _stage.LeaderStart, plan.Layout.ExitTrackPosition);
                    float current = GimmickDifficultyCalculator.CalculateDifficulty(profile, progress);
                    details.Add($"{item.Id + 1}: {entry.Name} (難易度 {entry.Difficulty} / {current:F2})");
                }
                Debug.Log("[ギミック難易度] " + difficulty + " / " + string.Join(" | ", details), this);
            }
#endif
        }

        return isGenerated;
    }

    private bool TryGenerateSectionPlan(GimmickPlacementRules original, IReadOnlyList<int> colorSlots,
        IReadOnlyList<(int id, float position)> fixedGimmicks, int sectionCount, int seed, ulong roundId,
        out GimmickPlacementPlan plan, out string error, GimmickDifficultyProfile profile = null)
    {
        plan = null;
        if (fixedGimmicks.Count != 0)
        { error = "区間生成では固定ギミックを登録しないでください"; return false; }
        if (!StageLayoutGenerator.TryGenerate(sectionCount, _settings.SectionLength, _settings.StartMargin,
                _settings.EndMargin, _stage.PanelLength, out StageLayout layout, out error) ||
            !_stage.ValidateLayout(layout, out error)) return false;

        var rules = new GimmickPlacementRules(original.Entries, sectionCount, sectionCount,
            _stage.LeaderStart + _settings.SectionMinSpacing * 0.5f, layout.ExitTrackPosition, _settings.SectionMinSpacing, profile, _stage.LeaderStart);
        foreach (GimmickEntryRule entry in rules.Entries)
        {
            if (entry.Weight <= 0f) continue;
            if (layout.Positions[0] - entry.StopDistance <= _stage.LeaderStart ||
                entry.StopDistance + _settings.SectionMinSpacing * 0.5f >= layout.SectionLength)
            { error = "ギミックの停止位置に対して余白・区間長が不足しています"; return false; }
        }
        if (layout.ExitTrackPosition - layout.Positions[layout.SectionCount - 1] < _settings.SectionMinSpacing * 0.5f)
        { error = "最後のギミックと出口が近すぎます"; return false; }
        return GimmickPlacementGenerator.TryGenerateAtPositions(rules, colorSlots, layout, seed, roundId,
            _settings.Signature(), out plan, out error);
    }

#if UNITY_EDITOR
    public IReadOnlyList<GimmickSpawnEntry> SoloPlacementEntries =>
        _settings != null ? _settings.Entries : Array.Empty<GimmickSpawnEntry>();

    /// <summary>ソロ専用。共有設定を変更せず、選択された候補を各1個配置する。</summary>
    public bool TryGenerateSoloPlan(IReadOnlyList<int> colorSlots, IReadOnlyList<(int id, float position)> fixedGimmicks,
        IReadOnlyList<int> entryIndices, ulong roundId, out GimmickPlacementPlan plan, out string error)
    {
        plan = null;
        if (_settings == null || _stage == null || entryIndices == null || entryIndices.Count == 0)
        {
            error = "配置候補を1種類以上選択してください";
            return false;
        }

        var selected = new HashSet<int>(entryIndices);
        var colors = new List<Color>();
        var aliases = new List<string>();
        foreach (int slot in colorSlots)
        {
            if (!_leaderSwitch.TryGetColorEntry(slot, out Color color, out string callWord))
            { error = "参加者の担当色が不正です"; return false; }
            colors.Add(color);
            aliases.Add(callWord);
            aliases.Add(_voiceSync.GetPlayerName(slot));
        }

        float maxStop = 0f;
        foreach (int index in selected)
        {
            if (index < 0 || index >= _settings.Entries.Count)
            { error = "配置候補が変更されました。設定を保存し直してください"; return false; }
            GimmickSpawnEntry entry = _settings.Entries[index];
            if (!entry.CanAppear(colors, aliases))
            { error = "現在の参加者では成立できない候補: " + entry.Name; return false; }
            maxStop = Mathf.Max(maxStop, entry.Prefab.StopDistance);
        }

        GimmickPlacementRules original = _settings.CreateRules(_stage.TotalLength);
        var entries = new List<GimmickEntryRule>(original.Entries.Count);
        for (int i = 0; i < original.Entries.Count; i++)
        {
            GimmickEntryRule entry = original.Entries[i];
            entries.Add(new GimmickEntryRule(selected.Contains(i) ? 1f : 0f, 1,
                entry.WordCount, entry.UsePlayerColor, entry.StopDistance));
        }

        int seed = _settings.FixedSeed;
        if (seed == 0)
        {
            unchecked { seed = (int)(DateTime.UtcNow.Ticks ^ Guid.NewGuid().GetHashCode()); }
            if (seed == 0) seed = 1;
        }

        if (_stage.UsesSectionLayout)
        {
            var sectionRules = new GimmickPlacementRules(entries, selected.Count, selected.Count,
                0f, 0f, _settings.SectionMinSpacing);
            return TryGenerateSectionPlan(sectionRules, colorSlots, fixedGimmicks, selected.Count, seed, roundId,
                out plan, out error);
        }

        // まず本番と同じ間隔で試し、全種類などで収まらない場合だけソロ用の間隔に詰める。
        var rules = new GimmickPlacementRules(entries, selected.Count, selected.Count,
            original.SectionStart, original.SectionEnd, original.MinSpacing);
        bool generated = GimmickPlacementGenerator.TryGenerate(rules, colorSlots, fixedGimmicks, seed, roundId,
            _settings.Signature(), out plan, out error);
        float compactSpacing = maxStop + 1f;
        if (!generated && compactSpacing < original.MinSpacing)
        {
            rules = new GimmickPlacementRules(entries, selected.Count, selected.Count,
                original.SectionStart, original.SectionEnd, compactSpacing);
            generated = GimmickPlacementGenerator.TryGenerate(rules, colorSlots, fixedGimmicks, seed, roundId,
                _settings.Signature(), out plan, out error);
        }

        if (!generated) return false;
        Debug.Log("[ソロ検証] 指定配置: " + plan.Items.Count + " 個 / 間隔 " + rules.MinSpacing + "m", this);
        return true;
    }
#endif

    /// <summary>受け取った計画が使えるか確認する（ゲスト用）。capacity は色表の人数。</summary>
    public bool ValidatePlan(GimmickPlacementPlan plan, int capacity, IReadOnlyList<(int id, float position)> fixedGimmicks, out string error)
    {
        if (_settings == null || _stage == null || plan == null)
        {
            error = "配置の設定が不足しています";
            return false;
        }

        if (plan.Signature != _settings.Signature())
        {
            error = "ホストと配置の設定が違います";
            return false;
        }

        if (plan.Items.Count + fixedGimmicks.Count > MaxGimmicks)
        {
            error = "ギミックの数が多すぎます";
            return false;
        }

        StageLayout layout = plan.Layout;
        if (_stage.UsesSectionLayout != (layout != null))
        { error = "ホストとステージ生成方式が異なります"; return false; }
        if (layout != null)
        {
            if (fixedGimmicks.Count != 0 || layout.SectionCount != plan.Items.Count ||
                layout.SectionLength != _settings.SectionLength || layout.StartMargin != _settings.StartMargin ||
                layout.EndMargin != _settings.EndMargin || layout.SectionLength < _settings.SectionMinSpacing ||
                layout.Positions[0] < _stage.LeaderStart + _settings.SectionMinSpacing * 0.5f ||
                layout.ExitTrackPosition - layout.Positions[layout.SectionCount - 1] < _settings.SectionMinSpacing * 0.5f)
            { error = "区間構成が設定と一致しません"; return false; }
            if (!_stage.ValidateLayout(layout, out error)) return false;
        }
        var ids = new HashSet<int>();
        foreach (var fixedGimmick in fixedGimmicks) ids.Add(fixedGimmick.id);
        float previous = 0f;
        int sectionIndex = 0;
        foreach (GimmickPlacement item in plan.Items)
        {
            if (item.EntryIndex < 0 || item.EntryIndex >= _settings.Entries.Count)
            {
                error = "候補の番号が不正です";
                return false;
            }

            GimmickSpawnEntry entry = _settings.Entries[item.EntryIndex];
            bool isWordValid = entry.Words.Count > 0
                ? item.WordIndex >= 0 && item.WordIndex < entry.Words.Count
                : item.WordIndex == -1;
            bool isColorValid = entry.UsePlayerColor
                ? item.ColorSlot >= 0 && item.ColorSlot < capacity
                : item.ColorSlot == -1;
            if (!isWordValid || !isColorValid)
            {
                error = "言葉または担当色の番号が不正です";
                return false;
            }

            bool isPositionValid = !float.IsNaN(item.TrackPosition) && !float.IsInfinity(item.TrackPosition) &&
                item.TrackPosition >= entry.Prefab.StopDistance && item.TrackPosition <= (layout != null ? layout.TotalLength : _stage.TotalLength) &&
                item.TrackPosition >= previous;
            if (item.Id < 0 || item.Id >= MaxGimmicks || !ids.Add(item.Id) || !isPositionValid)
            {
                error = "番号または位置が不正です";
                return false;
            }

            if (layout != null && (item.TrackPosition != layout.Positions[sectionIndex++] ||
                item.TrackPosition - entry.Prefab.StopDistance <= _stage.LeaderStart ||
                entry.Prefab.StopDistance + _settings.SectionMinSpacing * 0.5f >= layout.SectionLength))
            { error = "区間内の配置位置または停止距離が不正です"; return false; }
            previous = item.TrackPosition;
        }

        error = null;
        return true;
    }

    /// <summary>候補の停止距離（m）。</summary>
    public float GetStopDistance(int entryIndex) => _settings.Entries[entryIndex].Prefab.StopDistance;

    /// <summary>計画を使い始める。以前の計画のオブジェクトは片付ける。</summary>
    public void SetPlan(GimmickPlacementPlan plan)
    {
        Clear();
        _plan = plan;
        if (plan.Layout != null) _stage.ApplyLayout(plan.Layout);
        Refresh();
    }

    /// <summary>生成済みを全て片付け、計画を空にする。</summary>
    public void Clear()
    {
        foreach (KeyValuePair<int, Gimmick> pair in _spawned)
        {
            if (_voiceSync != null) _voiceSync.DetachGimmick(pair.Key);
            if (pair.Value != null) Destroy(pair.Value.gameObject);
        }

        _spawned.Clear();
        _plan = null;
        if (_stage != null) _stage.ResetLayout();
    }

    private void Awake()
    {
        // 非アクティブな親の下で生成し、設定を入れてからステージへ移す（Awakeを設定後にするため）。
        _holder = new GameObject("GimmickSpawnHolder");
        _holder.SetActive(false);
        _holder.transform.SetParent(transform, false);
    }

    private void LateUpdate()
    {
        Refresh();
    }

    private void Refresh()
    {
        if (_plan == null || _stage == null) return;
        float leader = _stage.LeaderTrackPosition;
        foreach (GimmickPlacement item in _plan.Items)
        {
            bool isVisible = item.TrackPosition < leader + _settings.SpawnAhead &&
                item.TrackPosition > leader - _settings.KeepBehind;
            bool exists = _spawned.TryGetValue(item.Id, out Gimmick gimmick);
            if (isVisible && !exists)
            {
                Spawn(item);
            }
            else if (exists && item.TrackPosition <= leader - _settings.KeepBehind &&
                (gimmick == null || gimmick.IsResolved))
            {
                _voiceSync.DetachGimmick(item.Id);
                if (gimmick != null) Destroy(gimmick.gameObject);
                _spawned.Remove(item.Id);
            }
        }
    }

    private void Spawn(GimmickPlacement item)
    {
        GimmickSpawnEntry entry = _settings.Entries[item.EntryIndex];
        Gimmick instance = Instantiate(entry.Prefab, _holder.transform);
        instance.name = "Gimmick_" + item.Id;
        instance.Setup(_train, _leaderSwitch, _voiceInput, item.Id, item.TrackPosition);

        Color? colorOverride = null;
        if (item.ColorSlot >= 0 && _leaderSwitch.TryGetColorEntry(item.ColorSlot, out Color color, out _))
            colorOverride = color;
        entry.ApplyOverrides(instance, item.WordIndex, colorOverride);
        _voiceSync.PrepareGimmickForRoster(instance);

        // ステージ直下へ移すとAwakeが走る。位置は道上の位置から決まる。
        instance.transform.SetParent(_stage.StageRoot, false);
        _spawned[item.Id] = instance;
        _voiceSync.AttachGimmick(item.Id, instance);
    }

    private void OnDestroy()
    {
        _spawned.Clear();
        _plan = null;
    }
}
