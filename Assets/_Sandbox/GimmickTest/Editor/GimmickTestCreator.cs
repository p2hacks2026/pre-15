using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 【一時Editorツール】#99 ギミック共通基盤の検証用。PR作成前に人が削除する。
/// 既存の扉(WordObstacle + WordObstacleView)を Gimmick + 条件 + DoorGimmickEffect に差し替える。
/// 1. Sandboxに検証シーンを作る: 本番シーンとプレハブを Assets/_Sandbox/GimmickTest/ へ複製して差し替える。
/// 2. 本番へ反映: 検証OKのあと、本番の EscapeStage.unity に同じ差し替えを行い Gimmick_Door.prefab を作る。
/// 既存のファイルは上書きせず、複製先が存在すれば中止する。
/// </summary>
public static class GimmickTestCreator
{
    private const string SrcScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SrcPrefab = "Assets/_Project/Prefabs/Stage/WordObstacle.prefab";
    private const string SandboxDir = "Assets/_Sandbox/GimmickTest";
    private const string SandboxScene = SandboxDir + "/GimmickTest.unity";
    private const string SandboxPrefab = SandboxDir + "/Gimmick_Door.prefab";
    private const string ProdPrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door.prefab";

    [MenuItem("Tools/GimmickTest/1. Sandboxに検証シーンを作る")]
    private static void CreateSandbox()
    {
        if (!Confirm("本番シーンとWordObstacleプレハブを " + SandboxDir + " へ複製し、扉をGimmickへ差し替えます。")) return;
        if (Exists(SandboxScene) || Exists(SandboxPrefab)) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (!BuildPrefab(SrcPrefab, SandboxPrefab)) return;
        if (!AssetDatabase.CopyAsset(SrcScene, SandboxScene))
        {
            Debug.LogError("[GimmickTest] シーンの複製に失敗しました");
            return;
        }

        Migrate(SandboxScene, SandboxPrefab);
    }

    [MenuItem("Tools/GimmickTest/2. 本番シーンとプレハブへ反映")]
    private static void ApplyToProduction()
    {
        if (!Confirm("検証OKのあとに実行してください。本番の EscapeStage.unity の扉をGimmickへ差し替え、" + ProdPrefab + " を作ります。")) return;
        if (Exists(ProdPrefab)) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (!BuildPrefab(SrcPrefab, ProdPrefab)) return;
        Migrate(SrcScene, ProdPrefab);
    }

    private static bool Confirm(string message) =>
        EditorUtility.DisplayDialog("GimmickTest(一時ツール)", message, "実行", "キャンセル");

    private static bool Exists(string path)
    {
        if (AssetDatabase.LoadMainAssetAtPath(path) == null) return false;
        Debug.LogError("[GimmickTest] すでに存在するため中止しました(上書きしません): " + path);
        return true;
    }

    /// <summary>WordObstacleプレハブを複製し、中の部品をGimmick一式へ差し替える。</summary>
    private static bool BuildPrefab(string source, string destination)
    {
        if (!AssetDatabase.IsValidFolder(SandboxDir))
        {
            AssetDatabase.CreateFolder("Assets/_Sandbox", "GimmickTest");
        }

        if (!AssetDatabase.CopyAsset(source, destination))
        {
            Debug.LogError("[GimmickTest] プレハブの複製に失敗しました: " + destination);
            return false;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(destination);
        try
        {
            var oldView = root.GetComponent<WordObstacleView>();
            var oldObstacle = root.GetComponent<WordObstacle>();
            var viewSo = new SerializedObject(oldView);
            var obstacleSo = new SerializedObject(oldObstacle);
            float openHeight = viewSo.FindProperty("_openHeight").floatValue;
            float openSeconds = viewSo.FindProperty("_openSeconds").floatValue;
            Object label = viewSo.FindProperty("_label").objectReferenceValue;
            Object doorRenderer = viewSo.FindProperty("_doorRenderer").objectReferenceValue;
            Object door = viewSo.FindProperty("_door").objectReferenceValue;
            string word = obstacleSo.FindProperty("_word").stringValue;
            Color color = obstacleSo.FindProperty("_requiredColor").colorValue;
            float stop = obstacleSo.FindProperty("_stopDistance").floatValue;

            Object.DestroyImmediate(oldView);
            Object.DestroyImmediate(oldObstacle);

            var gimmick = root.AddComponent<Gimmick>();
            var wordCondition = root.AddComponent<WordCondition>();
            var colorCondition = root.AddComponent<ColorCondition>();
            root.AddComponent<LeaderCondition>();
            var effect = root.AddComponent<DoorGimmickEffect>();

            SetValue(gimmick, so => so.FindProperty("_stopDistance").floatValue = stop);
            SetValue(wordCondition, so => so.FindProperty("_word").stringValue = word);
            SetValue(colorCondition, so => so.FindProperty("_requiredColor").colorValue = color);
            SetValue(effect, so =>
            {
                so.FindProperty("_openHeight").floatValue = openHeight;
                so.FindProperty("_openSeconds").floatValue = openSeconds;
                so.FindProperty("_label").objectReferenceValue = label != null ? label : root.GetComponentInChildren<TMP_Text>(true);
                so.FindProperty("_doorRenderer").objectReferenceValue = doorRenderer;
                so.FindProperty("_door").objectReferenceValue = door;
            });

            PrefabUtility.SaveAsPrefabAsset(root, destination);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>シーンの扉を、新しいプレハブのインスタンスへ置き換え、RunnerVoiceSyncの配列を張り直す。</summary>
    private static void Migrate(string scenePath, string prefabPath)
    {
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        WordObstacle[] olds = Object.FindObjectsByType<WordObstacle>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var created = new System.Collections.Generic.List<Gimmick>();

        foreach (WordObstacle old in olds)
        {
            GameObject oldGo = old.gameObject;
            var so = new SerializedObject(old);
            var viewSo = oldGo.GetComponent<WordObstacleView>() != null ? new SerializedObject(oldGo.GetComponent<WordObstacleView>()) : null;

            var newGo = (GameObject)PrefabUtility.InstantiatePrefab(prefab, oldGo.transform.parent);
            newGo.name = oldGo.name;
            newGo.transform.localPosition = oldGo.transform.localPosition;
            newGo.transform.localRotation = oldGo.transform.localRotation;
            newGo.transform.localScale = oldGo.transform.localScale;
            newGo.transform.SetSiblingIndex(oldGo.transform.GetSiblingIndex());
            newGo.SetActive(oldGo.activeSelf);

            var gimmick = newGo.GetComponent<Gimmick>();
            SetValue(gimmick, g =>
            {
                g.FindProperty("_stopDistance").floatValue = so.FindProperty("_stopDistance").floatValue;
                g.FindProperty("_gimmickId").intValue = so.FindProperty("_obstacleId").intValue;
                g.FindProperty("_trackPosition").floatValue = so.FindProperty("_trackPosition").floatValue;
                g.FindProperty("_train").objectReferenceValue = so.FindProperty("_train").objectReferenceValue;
                g.FindProperty("_leaderSwitch").objectReferenceValue = so.FindProperty("_leaderSwitch").objectReferenceValue;
                g.FindProperty("_voiceInput").objectReferenceValue = so.FindProperty("_voiceInput").objectReferenceValue;
                g.FindProperty("_localSpeaker").objectReferenceValue = so.FindProperty("_localSpeaker").objectReferenceValue;
            });
            SetValue(newGo.GetComponent<WordCondition>(), w => w.FindProperty("_word").stringValue = so.FindProperty("_word").stringValue);
            SetValue(newGo.GetComponent<ColorCondition>(), c => c.FindProperty("_requiredColor").colorValue = so.FindProperty("_requiredColor").colorValue);
            if (viewSo != null)
            {
                SetValue(newGo.GetComponent<DoorGimmickEffect>(), e =>
                {
                    e.FindProperty("_openHeight").floatValue = viewSo.FindProperty("_openHeight").floatValue;
                    e.FindProperty("_openSeconds").floatValue = viewSo.FindProperty("_openSeconds").floatValue;
                });
            }

            created.Add(gimmick);
            Object.DestroyImmediate(oldGo);
        }

        created.Sort((a, b) => a.GimmickId.CompareTo(b.GimmickId));
        var sync = Object.FindFirstObjectByType<RunnerVoiceSync>(FindObjectsInactive.Include);
        if (sync == null)
        {
            Debug.LogError("[GimmickTest] RunnerVoiceSync が見つかりません。配列は未設定です");
        }
        else
        {
            var syncSo = new SerializedObject(sync);
            SerializedProperty array = syncSo.FindProperty("_gimmicks");
            array.arraySize = created.Count;
            for (int i = 0; i < created.Count; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = created[i];
            syncSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(sync);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[GimmickTest] 差し替え完了: " + scenePath + " / ギミック " + created.Count + " 個");
    }

    private static void SetValue(Object target, System.Action<SerializedObject> apply)
    {
        var so = new SerializedObject(target);
        apply(so);
        so.ApplyModifiedPropertiesWithoutUndo();
    }
}
