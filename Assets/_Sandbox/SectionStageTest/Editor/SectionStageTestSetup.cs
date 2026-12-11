using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>#187の区間生成をシーンに設定し、計算を検証する一時ツール。</summary>
public static class SectionStageTestSetup
{
    private const string Source = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string Folder = "Assets/_Sandbox/SectionStageTest";
    private const string Test = Folder + "/EscapeStageSectionTest.unity";
    private const string Solo = "Assets/_Sandbox/SoloPlayTest/SoloPlayTest.unity";

    [MenuItem("Tools/Section Stage/1. Create Test Scene")]
    private static void CreateTest()
    {
        if (!CanEdit()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Test) == null && !AssetDatabase.CopyAsset(Source, Test))
        { Debug.LogError("[#187] 検証シーンの複製に失敗しました"); return; }
        Configure(Test);
    }

    [MenuItem("Tools/Section Stage/2. Check Layout")]
    private static void CheckLayout()
    {
        var stage = Object.FindAnyObjectByType<StageGenerator>();
        var spawner = Object.FindAnyObjectByType<GimmickSpawner>();
        if (stage == null || spawner == null)
        { Debug.LogError("[#187] 対象シーンを開いてください"); return; }
        var settings = new SerializedObject(spawner).FindProperty("_settings").objectReferenceValue as GimmickPlacementSettings;
        if (settings == null) { Debug.LogError("[#187] 配置設定がありません"); return; }
        for (int count = GameRuleSettings.MinSectionCount; count <= GameRuleSettings.MaxSectionCount; count++)
        {
            if (!StageLayoutGenerator.TryGenerate(count, settings.SectionLength, settings.StartMargin,
                    settings.EndMargin, stage.PanelLength, out StageLayout layout, out string error))
            { Debug.LogError("[#187] " + count + "区間: " + error); return; }
            var rules = settings.CreateRules(layout.TotalLength);
            var sectionRules = new GimmickPlacementRules(rules.Entries, count, count, 0f, layout.ExitTrackPosition,
                settings.SectionMinSpacing);
            for (int seed = 1; seed <= 20; seed++)
            {
                if (!GimmickPlacementGenerator.TryGenerateAtPositions(sectionRules, new[] { 0, 1 }, layout,
                        seed, 1, settings.Signature(), out GimmickPlacementPlan plan, out error) ||
                    plan.Items.Count != count)
                { Debug.LogError("[#187] " + count + "区間: " + error); return; }
                for (int i = 0; i < count; i++)
                    if (plan.Items[i].TrackPosition != layout.Positions[i])
                    { Debug.LogError("[#187] 配置位置が不一致です"); return; }
            }
        }
        Debug.Log("[#187] 5〜30区間・各20シードの生成計算に成功しました（実際の参加者条件・見た目はPlayで確認）");
    }

    [MenuItem("Tools/Section Stage/3. Apply To Production Scene")]
    private static void ApplyProduction()
    {
        if (CanEdit() && EditorUtility.DisplayDialog("#187", "本番シーンを区間生成に切り替えます。固定ギミックは削除せず無効にします。", "適用", "中止"))
            Configure(Source);
    }

    [MenuItem("Tools/Section Stage/4. Apply To Solo Scene")]
    private static void ApplySolo()
    {
        if (CanEdit() && EditorUtility.DisplayDialog("#187", "ソロ検証シーンを区間生成に切り替えます。固定ギミックは削除せず無効にします。", "適用", "中止"))
            Configure(Solo);
    }

    private static bool CanEdit() => !EditorApplication.isPlayingOrWillChangePlaymode &&
        EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();

    private static T Find<T>(Scene scene) where T : Component
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            T component = root.GetComponentInChildren<T>(true);
            if (component != null) return component;
        }
        return null;
    }

    private static void Configure(string path)
    {
        Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        var stage = Find<StageGenerator>(scene);
        var voice = Find<RunnerVoiceSync>(scene);
        var exit = Find<ExitPoint>(scene);
        var spawner = Find<GimmickSpawner>(scene);
        if (stage == null || voice == null || exit == null || spawner == null)
        { Debug.LogError("[#187] 必要なコンポーネントが見つかりません"); return; }
        var stageData = new SerializedObject(stage);
        var voiceData = new SerializedObject(voice);
        var fixedItems = voiceData.FindProperty("_gimmicks");
        // 旧固定障害物を残すと区間配置と重複するので、シーン内だけで無効化する。
        for (int i = 0; i < fixedItems.arraySize; i++)
        {
            var gimmick = fixedItems.GetArrayElementAtIndex(i).objectReferenceValue as Gimmick;
            if (gimmick == null) continue;
            Undo.RecordObject(gimmick.gameObject, "#187 固定ギミック無効化");
            gimmick.gameObject.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(gimmick.gameObject);
        }
        fixedItems.ClearArray();
        voiceData.ApplyModifiedProperties();
        stageData.FindProperty("_useSectionLayout").boolValue = true;
        stageData.FindProperty("_exitPoint").objectReferenceValue = exit;
        stageData.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(stage);
        PrefabUtility.RecordPrefabInstancePropertyModifications(voice);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[#187] 区間生成設定完了: " + path);
    }
}
