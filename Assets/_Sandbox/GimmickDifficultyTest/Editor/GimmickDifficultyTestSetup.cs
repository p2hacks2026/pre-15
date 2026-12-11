using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#188のソロ検証・設定反映用ツール。</summary>
public static class GimmickDifficultyTestSetup
{
    private const string Root = "Assets/_Sandbox/GimmickDifficultyTest/";
    private const string ScenePath = Root + "GimmickDifficultyTest.unity";
    private const string SettingsPath = Root + "GimmickPlacementSettings.asset";
    private const string ProductionScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string ProductionSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string Menu = "Tools/Gimmick Difficulty/";

    private static readonly Dictionary<string, int> Defaults = new Dictionary<string, int>
    {
        { "Door_Shout", 1 }, { "Door_Color", 2 }, { "Door_WordLoud", 2 },
        { "Door_Repeat", 3 }, { "Door_RepeatLoud", 4 }, { "Door_People2", 4 },
        { "Door_PeopleAll", 5 }, { "Door_People2Count3", 5 }, { "Door_PeopleGroup", 5 },
        { "Door_MultiWord", 5 }, { "Door_MultiWord3", 6 }, { "Door_DynamicRole", 7 },
        { "Door_ProgressDecay", 7 }, { "Door_Timing", 8 }, { "Door_Simultaneous", 9 },
        { "Door_Parallel", 10 }
    };

    [MenuItem(Menu + "1. Setup Sandbox")]
    private static void SetupSandbox()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log("[#188] 既存の検証シーンを開きました。");
            return;
        }
        Scene source = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
        var sourceSpawners = FindInScene<GimmickSpawner>(source);
        var sourceNetworks = FindInScene<RunnerNetworkSync>(source);
        if (sourceSpawners.Length != 1 || sourceNetworks.Length != 1)
        { Debug.LogError("[#188] 本番のスポナー・通信管理を確認してください。"); return; }
        var sourceProperty = new SerializedObject(sourceSpawners[0]).FindProperty("_settings");
        if (sourceProperty == null || AssetDatabase.GetAssetPath(sourceProperty.objectReferenceValue) != ProductionSettings)
        { Debug.LogError("[#188] 本番の配置設定参照が想定と異なります。"); return; }
        if (AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath) == null &&
            !AssetDatabase.CopyAsset(ProductionSettings, SettingsPath))
        { Debug.LogError("[#188] 配置設定を複製できません。"); return; }
        if (!EditorSceneManager.SaveScene(source, ScenePath, true))
        { Debug.LogError("[#188] シーンを複製できません。"); return; }

        Scene test = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var spawners = FindInScene<GimmickSpawner>(test);
        var networks = FindInScene<RunnerNetworkSync>(test);
        if (spawners.Length != 1 || networks.Length != 1)
        { Debug.LogError("[#188] 複製先のスポナー・通信管理が不正です。"); return; }
        var spawner = new SerializedObject(spawners[0]);
        spawner.FindProperty("_settings").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath);
        spawner.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(spawners[0]);
        var network = new SerializedObject(networks[0]);
        network.FindProperty("_soloMode").boolValue = true;
        network.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(networks[0]);
        EditorSceneManager.MarkSceneDirty(test);
        if (!EditorSceneManager.SaveScene(test)) { Debug.LogError("[#188] シーンを保存できません。"); return; }
        Debug.Log("[#188] 検証シーンと専用配置設定を生成しました。");
    }

    [MenuItem(Menu + "2. Initialize Difficulty")]
    private static void Initialize()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath);
        if (settings == null) { Debug.LogError("[#188] 先にSetup Sandboxを実行してください。"); return; }
        if (!EditorUtility.DisplayDialog("#188", "検証用の個別難易度と3段階の初期値を設定します。", "設定", "中止")) return;
        var so = new SerializedObject(settings);
        var entries = so.FindProperty("_entries");
        for (int i = 0; i < entries.arraySize; i++)
        {
            var entry = entries.GetArrayElementAtIndex(i);
            string name = entry.FindPropertyRelative("_name").stringValue;
            if (!Defaults.ContainsKey(name)) { Debug.LogError("[#188] 未定義の候補: " + name); return; }
            entry.FindPropertyRelative("_difficulty").intValue = Defaults[name];
        }
        SetProfile(so, "_easy", 1f, 4f, 4f);
        SetProfile(so, "_normal", 2f, 6f, 7f);
        SetProfile(so, "_hard", 4f, 8f, 10f);
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        Debug.Log("[#188] 初期難易度を設定しました。");
    }

    [MenuItem(Menu + "3. Validate Distribution")]
    private static void ValidateDistribution()
    {
        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath);
        if (settings == null) { Debug.LogError("[#188] 検証用設定がありません。"); return; }
        if (!settings.Validate(out string error)) { Debug.LogError("[#188] " + error); return; }
        int signature = settings.Signature();
        // 純粋な抽選の集計。実参加条件はソロプレイで別途確認する。
        foreach (GameDifficulty mode in Enum.GetValues(typeof(GameDifficulty)))
        {
            var profile = settings.GetDifficultyProfile(mode);
            var histogram = new int[10];
            double early = 0, late = 0;
            int samples = 0;
            foreach (int sectionCount in new[] { 5, 10, 30 })
            {
                if (!StageLayoutGenerator.TryGenerate(sectionCount, settings.SectionLength, settings.StartMargin,
                    settings.EndMargin, settings.SectionLength, out StageLayout layout, out error))
                { Debug.LogError("[#188] " + error); return; }
                var entries = settings.CreateRules(layout.TotalLength).Entries;
                var rules = new GimmickPlacementRules(entries, sectionCount, sectionCount, 0f,
                    layout.ExitTrackPosition, settings.SectionMinSpacing, profile, 0f);
                for (int seed = 1; seed <= 200; seed++)
                {
                    int[] colors = { 0, 1, 2, 3 };
                    if (!GimmickPlacementGenerator.TryGenerateAtPositions(rules, colors, layout, seed, 1, signature, out var plan, out error) ||
                        !GimmickPlacementGenerator.TryGenerateAtPositions(rules, colors, layout, seed, 1, signature, out var repeat, out error))
                    { Debug.LogError("[#188] " + mode + " / " + sectionCount + " / " + seed + ": " + error); return; }
                    var counts = new int[entries.Count];
                    for (int i = 0; i < plan.Items.Count; i++)
                    {
                        var item = plan.Items[i];
                        var entry = entries[item.EntryIndex];
                        float current = GimmickDifficultyCalculator.CalculateDifficulty(profile,
                            GimmickDifficultyCalculator.CalculateProgress(item.TrackPosition, 0f, layout.ExitTrackPosition));
                        counts[item.EntryIndex]++;
                        if (!item.Equals(repeat.Items[i]) || entry.Difficulty > current || current > profile.Limit ||
                            entry.Weight <= 0f || (entry.MaxCount > 0 && counts[item.EntryIndex] > entry.MaxCount) ||
                            item.TrackPosition != layout.Positions[i] ||
                            (entry.UsePlayerColor && Array.IndexOf(colors, item.ColorSlot) < 0))
                        { Debug.LogError("[#188] 再現性・難易度・配置制約の検証に失敗しました。"); return; }
                        histogram[entry.Difficulty - 1]++;
                    }
                    early += entries[plan.Items[0].EntryIndex].Difficulty;
                    late += entries[plan.Items[plan.Items.Count - 1].EntryIndex].Difficulty;
                    samples++;
                }
            }
            Debug.Log($"[#188] {mode}: {samples}ステージ / 序盤平均 {early / samples:F2} / 終盤平均 {late / samples:F2} / 難易度1〜10の出現数: {string.Join(", ", histogram)}");
        }
        Debug.Log("[#188] 抽選・上限・再現性の集計完了。参加条件はソロプレイで確認してください。");
    }

    [MenuItem(Menu + "4. Apply To Production")]
    private static void ApplyProduction()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var source = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath);
        var target = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(ProductionSettings);
        if (source == null || target == null)
        { Debug.LogError("[#188] 配置設定が見つかりません。"); return; }
        if (!source.Validate(out string error)) { Debug.LogError("[#188] " + error); return; }
        var byName = new Dictionary<string, GimmickSpawnEntry>();
        foreach (var entry in source.Entries)
        {
            if (byName.ContainsKey(entry.Name)) { Debug.LogError("[#188] 候補名が重複しています。"); return; }
            byName.Add(entry.Name, entry);
        }
        if (byName.Count != target.Entries.Count || target.Entries.Any(x => !byName.ContainsKey(x.Name) ||
            byName[x.Name].Prefab != x.Prefab) || target.Entries.Select(x => x.Name).Distinct().Count() != byName.Count)
        { Debug.LogError("[#188] 本番と検証用で候補が一致しません。"); return; }
        if (!EditorUtility.DisplayDialog("#188", "検証済みの個別難易度・基本重み・3段階の設定だけを本番に反映します。", "反映", "中止")) return;
        var so = new SerializedObject(target);
        var entries = so.FindProperty("_entries");
        for (int i = 0; i < entries.arraySize; i++)
        {
            var entry = entries.GetArrayElementAtIndex(i);
            var tested = byName[entry.FindPropertyRelative("_name").stringValue];
            entry.FindPropertyRelative("_difficulty").intValue = tested.Difficulty;
            entry.FindPropertyRelative("_weight").floatValue = tested.Weight;
        }
        foreach (var pair in new[] { (GameDifficulty.Easy, "_easy"), (GameDifficulty.Normal, "_normal"), (GameDifficulty.Hard, "_hard") })
        {
            var profile = source.GetDifficultyProfile(pair.Item1);
            SetProfile(so, pair.Item2, profile.Initial, profile.Rise, profile.Limit);
        }
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(target);
        AssetDatabase.SaveAssets();
        Debug.Log("[#188] 本番配置設定に反映しました。シーン・固定シード・最大数は変更していません。");
    }

    private static void SetProfile(SerializedObject so, string name, float initial, float rise, float limit)
    {
        var profile = so.FindProperty(name);
        profile.FindPropertyRelative("_initial").floatValue = initial;
        profile.FindPropertyRelative("_rise").floatValue = rise;
        profile.FindPropertyRelative("_limit").floatValue = limit;
    }

    private static T[] FindInScene<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
}
