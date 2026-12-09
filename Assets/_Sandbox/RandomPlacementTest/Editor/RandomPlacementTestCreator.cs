using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 【一時Editorツール】#100 ギミックのランダム配置の検証用。PR作成前に人が削除する。
/// 1. Sandboxに検証シーンを作る: EscapeStage.unity を Assets/_Sandbox/RandomPlacementTest/ へ複製し、
///    設定アセットとGimmickSpawnerを追加する。検証しやすいよう、複製側だけステージを120m・出口を100mへ延ばす。
/// 2. 本番へ反映: 検証OKのあと、本番の EscapeStage.unity にGimmickSpawnerと設定アセットを追加する(ステージ長・出口は変えない)。
/// 既存のファイルは上書きせず、作成先が存在すれば中止する。
/// </summary>
public static class RandomPlacementTestCreator
{
    private const string SrcScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string DoorPrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab";
    private const string SandboxDir = "Assets/_Sandbox/RandomPlacementTest";
    private const string SandboxScene = SandboxDir + "/RandomPlacementTest.unity";
    private const string SandboxSettings = SandboxDir + "/RandomPlacementSettings.asset";
    private const string SandboxFreeDoor = SandboxDir + "/Gimmick_Door_Free.prefab";
    private const string ProdSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const int SandboxPanelCount = 12;
    private const float SandboxExitDistance = 100f;

    [MenuItem("Tools/RandomPlacementTest/1. Sandboxに検証シーンを作る")]
    private static void CreateSandbox()
    {
        if (!Confirm("本番シーンを " + SandboxDir + " へ複製し、ランダム配置の設定とスポナーを追加します(複製側のステージは120m・出口100mに延ばします)。")) return;
        if (Exists(SandboxScene) || Exists(SandboxSettings) || Exists(SandboxFreeDoor)) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (!AssetDatabase.IsValidFolder(SandboxDir)) AssetDatabase.CreateFolder("Assets/_Sandbox", "RandomPlacementTest");
        if (!AssetDatabase.CopyAsset(SrcScene, SandboxScene))
        {
            Debug.LogError("[RandomPlacementTest] シーンの複製に失敗しました");
            return;
        }

        // 色を抽選しない候補用に、ColorConditionを外した扉を作る。
        if (!AssetDatabase.CopyAsset(DoorPrefab, SandboxFreeDoor))
        {
            Debug.LogError("[RandomPlacementTest] 扉の複製に失敗しました");
            return;
        }

        GameObject free = PrefabUtility.LoadPrefabContents(SandboxFreeDoor);
        try
        {
            Object.DestroyImmediate(free.GetComponent<ColorCondition>());
            PrefabUtility.SaveAsPrefabAsset(free, SandboxFreeDoor);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(free);
        }

        CreateSettings(SandboxSettings, true, 95f);
        Scene scene = EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
        ExtendStage();
        AddSpawner(SandboxSettings);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[RandomPlacementTest] 検証シーンを作りました: " + SandboxScene);
    }

    [MenuItem("Tools/RandomPlacementTest/2. 本番シーンへ反映")]
    private static void ApplyToProduction()
    {
        if (!Confirm("検証OKのあとに実行してください。設定アセット " + ProdSettings + " を作り、本番の EscapeStage.unity にGimmickSpawnerを追加します。")) return;
        if (Exists(ProdSettings)) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        CreateSettings(ProdSettings, false, 0f);
        Scene scene = EditorSceneManager.OpenScene(SrcScene, OpenSceneMode.Single);
        AddSpawner(ProdSettings);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[RandomPlacementTest] 本番へ反映しました: " + SrcScene);
    }

    private static bool Confirm(string message) =>
        EditorUtility.DisplayDialog("RandomPlacementTest(一時ツール)", message, "実行", "キャンセル");

    private static bool Exists(string path)
    {
        if (AssetDatabase.LoadMainAssetAtPath(path) == null) return false;
        Debug.LogError("[RandomPlacementTest] すでに存在するため中止しました(上書きしません): " + path);
        return true;
    }

    /// <summary>設定アセットを作る。検証用は扉2種(色あり・言葉上書き+色なし)、本番は扉(色あり)のみ。</summary>
    private static void CreateSettings(string path, bool isSandbox, float sectionEnd)
    {
        var settings = ScriptableObject.CreateInstance<GimmickPlacementSettings>();
        AssetDatabase.CreateAsset(settings, path);
        var door = AssetDatabase.LoadAssetAtPath<GameObject>(DoorPrefab).GetComponent<Gimmick>();
        var so = new SerializedObject(settings);
        SerializedProperty entries = so.FindProperty("_entries");
        entries.arraySize = isSandbox ? 2 : 1;
        SetEntry(entries.GetArrayElementAtIndex(0), "Door_Color", door, 3f, 0, null, true);
        if (isSandbox)
        {
            var freeDoor = AssetDatabase.LoadAssetAtPath<GameObject>(SandboxFreeDoor).GetComponent<Gimmick>();
            SetEntry(entries.GetArrayElementAtIndex(1), "Door_Free", freeDoor, 1f, 1, new[] { "あけろ" }, false);
        }

        so.FindProperty("_minCount").intValue = isSandbox ? 3 : 2;
        so.FindProperty("_maxCount").intValue = isSandbox ? 5 : 3;
        so.FindProperty("_sectionStart").floatValue = 35f;
        so.FindProperty("_sectionEnd").floatValue = sectionEnd;
        so.FindProperty("_minSpacing").floatValue = 8f;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
    }

    private static void SetEntry(SerializedProperty entry, string name, Object prefab, float weight, int maxCount, string[] words, bool usePlayerColor)
    {
        entry.FindPropertyRelative("_name").stringValue = name;
        entry.FindPropertyRelative("_prefab").objectReferenceValue = prefab;
        entry.FindPropertyRelative("_weight").floatValue = weight;
        entry.FindPropertyRelative("_maxCount").intValue = maxCount;
        SerializedProperty list = entry.FindPropertyRelative("_words");
        list.arraySize = words != null ? words.Length : 0;
        for (int i = 0; i < list.arraySize; i++) list.GetArrayElementAtIndex(i).stringValue = words[i];
        entry.FindPropertyRelative("_usePlayerColor").boolValue = usePlayerColor;
    }

    /// <summary>検証シーンだけ、パネルを12枚・出口を100mにする。</summary>
    private static void ExtendStage()
    {
        var stage = Object.FindFirstObjectByType<StageGenerator>(FindObjectsInactive.Include);
        if (stage != null)
        {
            var so = new SerializedObject(stage);
            SerializedProperty sequence = so.FindProperty("_sequence");
            Object panel = sequence.arraySize > 0 ? sequence.GetArrayElementAtIndex(0).objectReferenceValue : null;
            sequence.arraySize = SandboxPanelCount;
            for (int i = 0; i < SandboxPanelCount; i++) sequence.GetArrayElementAtIndex(i).objectReferenceValue = panel;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        else Debug.LogError("[RandomPlacementTest] StageGenerator が見つかりません");

        var exit = Object.FindFirstObjectByType<ExitPoint>(FindObjectsInactive.Include);
        if (exit != null)
        {
            var so = new SerializedObject(exit);
            so.FindProperty("_distance").floatValue = SandboxExitDistance;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        else Debug.LogError("[RandomPlacementTest] ExitPoint が見つかりません");
    }

    /// <summary>GimmickSpawner を作り、シーンの参照を張って RunnerVoiceSync に渡す。</summary>
    private static void AddSpawner(string settingsPath)
    {
        var sync = Object.FindFirstObjectByType<RunnerVoiceSync>(FindObjectsInactive.Include);
        var stage = Object.FindFirstObjectByType<StageGenerator>(FindObjectsInactive.Include);
        var train = Object.FindFirstObjectByType<RunnerTrain>(FindObjectsInactive.Include);
        var leader = Object.FindFirstObjectByType<LeaderSwitch>(FindObjectsInactive.Include);
        var voice = Object.FindFirstObjectByType<VoiceAbilityInput>(FindObjectsInactive.Include);
        if (sync == null || stage == null || train == null || leader == null || voice == null)
        {
            Debug.LogError("[RandomPlacementTest] RunnerVoiceSync・StageGenerator・RunnerTrain・LeaderSwitch・VoiceAbilityInput のいずれかが見つかりません");
            return;
        }

        if (Object.FindFirstObjectByType<GimmickSpawner>(FindObjectsInactive.Include) != null)
        {
            Debug.LogError("[RandomPlacementTest] すでに GimmickSpawner があるため中止しました");
            return;
        }

        var go = new GameObject("GimmickSpawner");
        var spawner = go.AddComponent<GimmickSpawner>();
        var so = new SerializedObject(spawner);
        so.FindProperty("_settings").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(settingsPath);
        so.FindProperty("_stage").objectReferenceValue = stage;
        so.FindProperty("_train").objectReferenceValue = train;
        so.FindProperty("_leaderSwitch").objectReferenceValue = leader;
        so.FindProperty("_voiceInput").objectReferenceValue = voice;
        so.FindProperty("_voiceSync").objectReferenceValue = sync;
        so.ApplyModifiedPropertiesWithoutUndo();

        var syncSo = new SerializedObject(sync);
        syncSo.FindProperty("_spawner").objectReferenceValue = spawner;
        syncSo.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(sync);
    }
}
