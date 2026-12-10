using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 一時Editorツール(#101)。本番シーンを複製し、声量条件つきの仮ギミック2種をランダム配置の候補にした検証環境を作る。
/// 実行して確認したら、PR作成前に人がこのフォルダのEditorツールを削除する。
/// </summary>
public static class VolumeConditionTestCreator
{
    private const string Folder = "Assets/_Sandbox/VolumeConditionTest";
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SourceSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string SourceDoor = "Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab";

    [MenuItem("Tools/VolumeConditionTest/検証環境を作成")]
    public static void Create()
    {
        string scenePath = Folder + "/VolumeConditionTest.unity";
        string settingsPath = Folder + "/VolumeConditionSettings.asset";
        string shoutPath = Folder + "/Gimmick_Door_Shout.prefab";
        string wordVolumePath = Folder + "/Gimmick_Door_WordVolume.prefab";

        // 大声のみ(言葉不問): 言葉・担当色を外し、大声のみの声量だけ付ける。
        GameObject shout = MakeVariant(shoutPath, removeWord: true, requirement: 2);
        // 言葉+普通の声のみ: 言葉は残し、境目未満の声だけ成立。両方可・大声のみへの切り替えは Requirement で確認する。
        GameObject wordVolume = MakeVariant(wordVolumePath, removeWord: false, requirement: 1);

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
        SetEntry(entries.GetArrayElementAtIndex(0), "Door_Shout", shout);
        SetEntry(entries.GetArrayElementAtIndex(1), "Door_WordVolume", wordVolume);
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
        Debug.Log("[検証環境] 作成しました: " + scenePath + "。再生して、声量条件を確認してください");
    }

    private static GameObject MakeVariant(string path, bool removeWord, int requirement)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(SourceDoor);
        try
        {
            foreach (ColorCondition color in root.GetComponents<ColorCondition>()) Object.DestroyImmediate(color);
            if (removeWord)
            {
                foreach (WordCondition word in root.GetComponents<WordCondition>()) Object.DestroyImmediate(word);
            }

            VolumeCondition volume = root.GetComponent<VolumeCondition>();
            if (volume == null) volume = root.AddComponent<VolumeCondition>();
            var volumeObject = new SerializedObject(volume);
            volumeObject.FindProperty("_requirement").enumValueIndex = requirement;
            volumeObject.ApplyModifiedPropertiesWithoutUndo();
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
