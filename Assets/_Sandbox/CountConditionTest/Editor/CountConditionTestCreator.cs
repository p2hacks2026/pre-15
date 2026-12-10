using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 一時Editorツール(#102)。回数条件つきの仮ギミック2種を作り、ランダム配置の候補にした検証環境を作る。
/// 実行して確認したら、PR作成前に人がこのフォルダ(_Sandbox/CountConditionTest)を削除する。
/// </summary>
public static class CountConditionTestCreator
{
    private const string Folder = "Assets/_Sandbox/CountConditionTest";
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SourceSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string SourceDoor = "Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab";

    private const string ProductionSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string ProductionFolder = "Assets/_Project/Prefabs/Stage";

    /// <summary>
    /// 採用する変更を本番へ反映する。回数条件つきの扉2種(言葉x3回・言葉+大声x3回)を本番のプレハブにし、
    /// 本番の配置設定(GimmickPlacementSettings)の候補へ足す。何度実行しても同じ結果になる。
    /// 反映後は Tools/Solo Play Test/Create or Update Scene でソロ検証シーンを作り直す。
    /// </summary>
    [MenuItem("Tools/CountConditionTest/本番へ反映")]
    public static void ApplyToProduction()
    {
        if (!EditorUtility.DisplayDialog("本番へ反映",
            "本番のプレハブ(Gimmick_Door_Repeat / Gimmick_Door_RepeatLoud)を作り、GimmickPlacementSettings の候補へ足します。実行しますか？",
            "反映する", "キャンセル")) return;

        GameObject repeat = MakeVariant(ProductionFolder + "/Gimmick_Door_Repeat.prefab", loud: false);
        GameObject repeatLoud = MakeVariant(ProductionFolder + "/Gimmick_Door_RepeatLoud.prefab", loud: true);

        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(ProductionSettings);
        if (settings == null)
        {
            Debug.LogError("[本番反映] 配置設定が見つかりません: " + ProductionSettings);
            return;
        }

        var settingsObject = new SerializedObject(settings);
        SerializedProperty entries = settingsObject.FindProperty("_entries");
        UpsertEntry(entries, "Door_Repeat", repeat);
        UpsertEntry(entries, "Door_RepeatLoud", repeatLoud);
        settingsObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        Debug.Log("[本番反映] 完了。続けて Tools/Solo Play Test/Create or Update Scene を実行してください");
    }

    private static void UpsertEntry(SerializedProperty entries, string name, GameObject prefab)
    {
        int index = -1;
        for (int i = 0; i < entries.arraySize; i++)
        {
            if (entries.GetArrayElementAtIndex(i).FindPropertyRelative("_name").stringValue == name) index = i;
        }

        if (index < 0)
        {
            index = entries.arraySize;
            entries.arraySize = index + 1;
        }

        SetEntry(entries.GetArrayElementAtIndex(index), name, prefab);
    }

    [MenuItem("Tools/CountConditionTest/検証環境を作成")]
    public static void Create()
    {
        string scenePath = Folder + "/CountConditionTest.unity";
        string settingsPath = Folder + "/CountConditionSettings.asset";
        string repeatPath = Folder + "/Gimmick_Door_Repeat.prefab";
        string repeatLoudPath = Folder + "/Gimmick_Door_RepeatLoud.prefab";

        GameObject repeat = MakeVariant(repeatPath, loud: false);
        GameObject repeatLoud = MakeVariant(repeatLoudPath, loud: true);

        AssetDatabase.DeleteAsset(settingsPath);
        AssetDatabase.DeleteAsset(scenePath);
        if (!AssetDatabase.CopyAsset(SourceSettings, settingsPath) || !AssetDatabase.CopyAsset(SourceScene, scenePath))
        {
            Debug.LogError("[検証環境] シーンまたは設定データを複製できません");
            return;
        }

        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(settingsPath);
        var settingsObject = new SerializedObject(settings);
        SerializedProperty entries = settingsObject.FindProperty("_entries");
        entries.arraySize = 2;
        SetEntry(entries.GetArrayElementAtIndex(0), "Door_Repeat", repeat);
        SetEntry(entries.GetArrayElementAtIndex(1), "Door_RepeatLoud", repeatLoud);
        settingsObject.FindProperty("_minCount").intValue = 3;
        settingsObject.FindProperty("_maxCount").intValue = 5;
        settingsObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);

        var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        GimmickSpawner spawner = Object.FindAnyObjectByType<GimmickSpawner>();
        if (spawner == null)
        {
            Debug.LogError("[検証環境] 複製したシーンに GimmickSpawner がありません");
            return;
        }

        var spawnerObject = new SerializedObject(spawner);
        spawnerObject.FindProperty("_settings").objectReferenceValue = settings;
        spawnerObject.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[検証環境] 作成しました: " + scenePath + "。再生して、回数条件を確認してください");
    }

    // 担当色は外し、言葉を3回(間隔2秒・制限10秒)。loud なら大声のみの声量条件も付ける。
    private static GameObject MakeVariant(string path, bool loud)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(SourceDoor);
        try
        {
            foreach (ColorCondition color in root.GetComponents<ColorCondition>()) Object.DestroyImmediate(color);

            if (loud)
            {
                VolumeCondition volume = root.GetComponent<VolumeCondition>();
                if (volume == null) volume = root.AddComponent<VolumeCondition>();
                var volumeObject = new SerializedObject(volume);
                volumeObject.FindProperty("_requirement").enumValueIndex = 2;
                volumeObject.ApplyModifiedPropertiesWithoutUndo();
            }

            CountCondition count = root.GetComponent<CountCondition>();
            if (count == null) count = root.AddComponent<CountCondition>();
            var countObject = new SerializedObject(count);
            countObject.FindProperty("_requiredCount").intValue = 3;
            countObject.FindProperty("_maxIntervalSeconds").floatValue = 2f;
            countObject.FindProperty("_timeLimitSeconds").floatValue = 10f;
            countObject.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.DeleteAsset(path);
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void SetEntry(SerializedProperty entry, string name, GameObject prefab)
    {
        entry.FindPropertyRelative("_name").stringValue = name;
        entry.FindPropertyRelative("_prefab").objectReferenceValue = prefab.GetComponent<Gimmick>();
        entry.FindPropertyRelative("_weight").floatValue = 1f;
        entry.FindPropertyRelative("_maxCount").intValue = 0;
        entry.FindPropertyRelative("_words").arraySize = 0;
        entry.FindPropertyRelative("_usePlayerColor").boolValue = false;
    }
}
