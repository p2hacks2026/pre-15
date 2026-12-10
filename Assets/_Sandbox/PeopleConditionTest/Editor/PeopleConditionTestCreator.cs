using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 一時Editorツール(#103)。人数条件つきの仮ギミック4種を作り、ランダム配置の候補にした検証環境を作る。
/// 実行して確認したら、PR作成前に人がこのフォルダ(_Sandbox/PeopleConditionTest)を削除する。
/// </summary>
public static class PeopleConditionTestCreator
{
    private const string Folder = "Assets/_Sandbox/PeopleConditionTest";
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SourceSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string SourceDoor = "Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab";

    private const string ProductionSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string ProductionFolder = "Assets/_Project/Prefabs/Stage";

    private const string FirstWord = "ひらけ";
    private const string SecondWord = "とびら";

    private enum Kind { All, Two, TwoCount, Group }

    private static readonly (Kind kind, string name)[] Variants =
    {
        (Kind.All, "Gimmick_Door_PeopleAll"),
        (Kind.Two, "Gimmick_Door_People2"),
        (Kind.TwoCount, "Gimmick_Door_People2Count3"),
        (Kind.Group, "Gimmick_Door_PeopleGroup"),
    };

    /// <summary>
    /// 採用する変更を本番へ反映する。人数条件つきの扉4種を本番のプレハブにし、
    /// 本番の配置設定(GimmickPlacementSettings)の候補へ足す。何度実行しても同じ結果になる。
    /// 反映後は Tools/Solo Play Test/Create or Update Scene でソロ検証シーンを作り直す。
    /// </summary>
    [MenuItem("Tools/PeopleConditionTest/本番へ反映")]
    public static void ApplyToProduction()
    {
        if (!EditorUtility.DisplayDialog("本番へ反映",
            "本番のプレハブ(Gimmick_Door_People*)を4つ作り、GimmickPlacementSettings の候補へ足します。実行しますか？",
            "反映する", "キャンセル")) return;

        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(ProductionSettings);
        if (settings == null)
        {
            Debug.LogError("[本番反映] 配置設定が見つかりません: " + ProductionSettings);
            return;
        }

        var settingsObject = new SerializedObject(settings);
        SerializedProperty entries = settingsObject.FindProperty("_entries");
        foreach ((Kind kind, string name) in Variants)
        {
            GameObject prefab = MakeVariant(ProductionFolder + "/" + name + ".prefab", kind);
            UpsertEntry(entries, name.Replace("Gimmick_", ""), prefab);
        }

        settingsObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        Debug.Log("[本番反映] 完了。続けて Tools/Solo Play Test/Create or Update Scene を実行してください");
    }

    [MenuItem("Tools/PeopleConditionTest/検証環境を作成")]
    public static void Create()
    {
        string scenePath = Folder + "/PeopleConditionTest.unity";
        string settingsPath = Folder + "/PeopleConditionSettings.asset";

        var prefabs = new List<(string name, GameObject prefab)>();
        foreach ((Kind kind, string name) in Variants)
            prefabs.Add((name.Replace("Gimmick_", ""), MakeVariant(Folder + "/" + name + ".prefab", kind)));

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
        entries.arraySize = prefabs.Count;
        for (int i = 0; i < prefabs.Count; i++)
            SetEntry(entries.GetArrayElementAtIndex(i), prefabs[i].name, prefabs[i].prefab);
        settingsObject.FindProperty("_minCount").intValue = 4;
        settingsObject.FindProperty("_maxCount").intValue = 6;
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
        Debug.Log("[検証環境] 作成しました: " + scenePath + "。再生して、人数条件を確認してください");
    }

    // 本番の扉を複製し、条件ツリーだけを人数条件つきに差し替える。担当色は付けない。
    private static GameObject MakeVariant(string path, Kind kind)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(SourceDoor);
        try
        {
            Gimmick gimmick = root.GetComponent<Gimmick>();
            gimmick.SetConditionRoot(BuildTree(kind));
            AssetDatabase.DeleteAsset(path);
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static GimmickSpeechCondition Speech(string word, int count, bool continuous, float limit)
    {
        var speech = new GimmickSpeechCondition();
        speech.ConfigureSpeech(word, GimmickSpeechCondition.SpeakerMode.Any, Color.white, "",
            VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Any);
        speech.ConfigureProgress(count, continuous, limit);
        return speech;
    }

    private static GimmickConditionNode BuildTree(Kind kind)
    {
        switch (kind)
        {
            case Kind.All:
            {
                GimmickSpeechCondition node = Speech(FirstWord, 1, false, 0f);
                node.ConfigurePeople(PeopleRequirement.All, 1);
                return node;
            }
            case Kind.Two:
            {
                GimmickSpeechCondition node = Speech(FirstWord, 1, false, 0f);
                node.ConfigurePeople(PeopleRequirement.Specified, 2);
                return node;
            }
            case Kind.TwoCount:
            {
                // 3回(間隔は全体設定、制限10秒)かつ2人以上
                GimmickSpeechCondition node = Speech(FirstWord, 3, true, 10f);
                node.ConfigurePeople(PeopleRequirement.Specified, 2);
                return node;
            }
            default:
            {
                // 2つの言葉を別々の人が言う(グループで2人以上)
                var group = new GimmickConditionGroup();
                group.ConfigureProgress(1, false, 0f);
                group.ConfigurePeople(PeopleRequirement.Specified, 2);
                group.SetChildren(new GimmickConditionNode[]
                {
                    Speech(FirstWord, 1, false, 0f),
                    Speech(SecondWord, 1, false, 0f),
                });
                return group;
            }
        }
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

    private static void SetEntry(SerializedProperty entry, string name, GameObject prefab)
    {
        entry.FindPropertyRelative("_name").stringValue = name;
        entry.FindPropertyRelative("_prefab").objectReferenceValue = prefab.GetComponent<Gimmick>();
        entry.FindPropertyRelative("_weight").floatValue = 1f;
        entry.FindPropertyRelative("_maxCount").intValue = 0;
        entry.FindPropertyRelative("_words").arraySize = 0;
        entry.FindPropertyRelative("_usePlayerColor").boolValue = false;
        entry.FindPropertyRelative("_wordNodeId").intValue = -1;
        entry.FindPropertyRelative("_colorNodeId").intValue = -1;
    }
}
