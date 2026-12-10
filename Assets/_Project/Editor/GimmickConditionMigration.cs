using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Issue #128の移行・検証用の一時ツール。人がメニューを実行する場合のみアセットを変更する。</summary>
public static class GimmickConditionMigration
{
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SourceSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string Sandbox = "Assets/_Sandbox/GimmickConditionStructureTest";
    private const string TestScene = Sandbox + "/GimmickConditionStructureTest.unity";
    private const string TestSettings = Sandbox + "/GimmickPlacementSettings.asset";
    private const string TestVoiceSettings = Sandbox + "/VoiceSettings.asset";
    private const string PrefabFolder = "Assets/_Project/Prefabs/Stage/";
    private static readonly string[] PrefabNames =
    {
        "Gimmick_Door", "Gimmick_Door_Shout", "Gimmick_Door_WordLoud",
        "Gimmick_Door_Repeat", "Gimmick_Door_RepeatLoud"
    };

    [MenuItem("Tools/Gimmick Conditions/Create 128 Test Scene")]
    public static void CreateTestScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.IsValidFolder(Sandbox))
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) != null &&
                EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
                SoloPlayTestWindow.Open();
            }
            else Debug.LogWarning("[条件移行] 検証フォルダが既にあります。上書きはしません。");
            return;
        }
        if (!EditorUtility.DisplayDialog("条件構造の検証環境",
            "本番シーン・Prefab・設定を検証用に複製します。本番アセットは変更しません。", "作成", "キャンセル") ||
            !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        try
        {
            CheckSources();
            AssetDatabase.CreateFolder("Assets/_Sandbox", "GimmickConditionStructureTest");
            foreach (string name in PrefabNames)
            {
                string path = Sandbox + "/" + name + ".prefab";
                Copy(PrefabFolder + name + ".prefab", path);
                MigratePrefab(path);
            }
            string compositePath = Sandbox + "/Gimmick_Door_Composite.prefab";
            Copy(Sandbox + "/Gimmick_Door.prefab", compositePath);
            EditPrefab(compositePath, gimmick => SetRoot(gimmick, CreateComposite()));
            Copy(SourceSettings, TestSettings);

            var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(TestSettings);
            var serialized = new SerializedObject(settings);
            var entries = serialized.FindProperty("_entries");
            for (int i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                var oldPrefab = (Gimmick)entry.FindPropertyRelative("_prefab").objectReferenceValue;
                string source = AssetDatabase.GetAssetPath(oldPrefab);
                string name = System.IO.Path.GetFileNameWithoutExtension(source);
                if (!PrefabNames.Contains(name)) throw new InvalidOperationException("未対応の出現候補: " + name);
                entry.FindPropertyRelative("_prefab").objectReferenceValue = LoadGimmick(Sandbox + "/" + name + ".prefab");
                entry.FindPropertyRelative("_weight").floatValue = 1f;
                entry.FindPropertyRelative("_maxCount").intValue = 1;
            }
            int newIndex = entries.arraySize;
            entries.InsertArrayElementAtIndex(newIndex);
            var composite = entries.GetArrayElementAtIndex(newIndex);
            composite.FindPropertyRelative("_name").stringValue = "Door_Composite";
            composite.FindPropertyRelative("_prefab").objectReferenceValue = LoadGimmick(compositePath);
            composite.FindPropertyRelative("_weight").floatValue = 1f;
            composite.FindPropertyRelative("_maxCount").intValue = 1;
            composite.FindPropertyRelative("_words").arraySize = 0;
            composite.FindPropertyRelative("_usePlayerColor").boolValue = false;
            composite.FindPropertyRelative("_wordNodeId").intValue = -1;
            composite.FindPropertyRelative("_colorNodeId").intValue = -1;
            serialized.FindProperty("_minCount").intValue = entries.arraySize;
            serialized.FindProperty("_maxCount").intValue = entries.arraySize;
            serialized.FindProperty("_fixedSeed").intValue = 128;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
            // アセットのインポート・シーン切替前に配置設定を確定させる。
            AssetDatabase.SaveAssets();

            Copy(SourceScene, TestScene);
            Scene scene = EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
            var voice = FindOne<VoiceAbilityInput>(scene);
            var voiceObject = new SerializedObject(voice);
            string voicePath = AssetDatabase.GetAssetPath(voiceObject.FindProperty("_settings").objectReferenceValue);
            Copy(voicePath, TestVoiceSettings);
            // 固定配置のシーン固有の言葉・色を保ち、元PrefabへのApplyを防止する。
            foreach (Gimmick gimmick in FindAll<Gimmick>(scene))
            {
                var instance = PrefabUtility.GetOutermostPrefabInstanceRoot(gimmick.gameObject);
                if (instance != null)
                    PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
                SetRoot(gimmick, ReadLegacy(gimmick));
            }
            WireTestScene(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("検証シーンを保存できません");
            AssetDatabase.SaveAssets();
            Debug.Log("[条件移行] 検証環境を生成しました: " + TestScene);
            SoloPlayTestWindow.Open();
        }
        catch (Exception e)
        {
            Debug.LogError("[条件移行] 検証環境の作成を中断しました。途中生成物は上書きしません: " + e.Message);
        }
    }

    [MenuItem("Tools/Gimmick Conditions/Repair 128 Test Scene")]
    public static void RepairTestScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(TestScene) == null)
        {
            Debug.LogWarning("[条件移行] 先に Create 128 Test Scene を実行してください。");
            return;
        }
        if (!EditorUtility.DisplayDialog("検証シーンの参照修復",
            "Issue #128の検証シーンの参照のみ再設定します。Prefab・条件設定・本番シーンは変更しません。",
            "修復", "キャンセル") || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        try
        {
            Scene scene = EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
            WireTestScene(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("検証シーンを保存できません");
            Debug.Log("[条件移行] 検証シーンの参照修復が完了しました: " + TestScene);
            SoloPlayTestWindow.Open();
        }
        catch (Exception e)
        {
            Debug.LogError("[条件移行] 検証シーンの参照修復に失敗: " + e.Message);
        }
    }

    // 複製したアセットを再取得し、シーン内の参照を明示的に揃えてから検証する。
    private static void WireTestScene(Scene scene)
    {
        if (scene.path != TestScene) throw new InvalidOperationException("検証シーン以外は修復できません");
        var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(TestSettings);
        var voiceSettings = AssetDatabase.LoadAssetAtPath<VoiceSettings>(TestVoiceSettings);
        if (settings == null || voiceSettings == null)
            throw new InvalidOperationException("検証用の配置設定または音声設定アセットが見つかりません");
        if (!settings.Validate(out string settingsError))
            throw new InvalidOperationException("検証用の配置設定が不正です: " + settingsError);

        var network = FindOne<RunnerNetworkSync>(scene);
        var sync = FindOne<RunnerVoiceSync>(scene);
        var spawner = FindOne<GimmickSpawner>(scene);
        var stage = FindOne<StageGenerator>(scene);
        var train = FindOne<RunnerTrain>(scene);
        var leader = FindOne<LeaderSwitch>(scene);
        var voice = FindOne<VoiceAbilityInput>(scene);

        SetProperty(network, "_soloMode", p => p.boolValue = true);
        SetProperty(spawner, "_settings", p => p.objectReferenceValue = settings);
        SetProperty(spawner, "_stage", p => p.objectReferenceValue = stage);
        SetProperty(spawner, "_train", p => p.objectReferenceValue = train);
        SetProperty(spawner, "_leaderSwitch", p => p.objectReferenceValue = leader);
        SetProperty(spawner, "_voiceInput", p => p.objectReferenceValue = voice);
        SetProperty(spawner, "_voiceSync", p => p.objectReferenceValue = sync);
        SetProperty(sync, "_spawner", p => p.objectReferenceValue = spawner);
        SetProperty(voice, "_settings", p => p.objectReferenceValue = voiceSettings);
        if (!spawner.IsConfiguredFor(train, leader, out string error) || !spawner.ValidateSettings(out error))
            throw new InvalidOperationException("ランダム配置の参照・設定が不正です: " + error);
    }

    [MenuItem("Tools/Gimmick Conditions/Apply Migration To Production")]
    public static void MigrateProduction()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!EditorUtility.DisplayDialog("本番への条件移行",
            "5種類の扉PrefabとEscapeStageの固定配置を新構造に変換します。旧コンポーネントは残します。" +
            "固定配置は旧設定の言葉・色を引き継ぎます。新構造を個別編集した後は再実行しないでください。",
            "移行する", "キャンセル") || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        try
        {
            CheckSources();
            // 元Prefabの条件を変更しても、旧コンポーネント上のシーン固有の上書きは残る。
            foreach (string name in PrefabNames) MigratePrefab(PrefabFolder + name + ".prefab");
            Scene scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
            foreach (Gimmick gimmick in FindAll<Gimmick>(scene))
            {
                if (gimmick.ConditionRoot != null && !(gimmick.ConditionRoot is GimmickSpeechCondition))
                    throw new InvalidOperationException("手動設定された固定ギミックを上書きしません: " + gimmick.name);
                SetRoot(gimmick, ReadLegacy(gimmick));
            }
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("本番シーンを保存できません");
            AssetDatabase.SaveAssets();
            Debug.Log("[条件移行] 本番Prefab・固定配置の移行が完了しました。Unityで確認してから変更をコミットしてください。");
        }
        catch (Exception e)
        {
            Debug.LogError("[条件移行] 移行を中断しました。既に保存された変更はGitHub Desktopで確認してください: " + e.Message);
        }
    }

    private static GimmickSpeechCondition ReadLegacy(Gimmick gimmick)
    {
        var conditions = gimmick.GetComponents<GimmickCondition>();
        foreach (var condition in conditions)
            if (!(condition is WordCondition || condition is ColorCondition || condition is VolumeCondition ||
                condition is LeaderCondition || condition is CountCondition))
                throw new InvalidOperationException("未対応の旧条件: " + condition.GetType().Name);
        if (conditions.GroupBy(c => c.GetType()).Any(group => group.Count() > 1))
            throw new InvalidOperationException("同種の旧条件が複数あります: " + gimmick.name);

        var word = gimmick.GetComponent<WordCondition>();
        var color = gimmick.GetComponent<ColorCondition>();
        var volume = gimmick.GetComponent<VolumeCondition>();
        var leader = gimmick.GetComponent<LeaderCondition>();
        var count = gimmick.GetComponent<CountCondition>();
        var speech = new GimmickSpeechCondition();
        speech.ConfigureSpeech(word != null ? word.Word : "",
            color != null ? GimmickSpeechCondition.SpeakerMode.Color : GimmickSpeechCondition.SpeakerMode.Any,
            color != null ? color.RequiredColor : Color.white, "",
            volume != null ? volume.Requirement : VolumeRequirement.Any,
            leader != null ? GimmickSpeechCondition.PositionMode.Leader : GimmickSpeechCondition.PositionMode.Any);
        speech.ConfigureProgress(count != null ? count.Required : 1,
            count != null && count.MaxIntervalSeconds > 0f, count != null ? count.TimeLimitSeconds : 0f);
        return speech;
    }

    private static GimmickConditionNode CreateComposite()
    {
        var red = new GimmickSpeechCondition();
        red.ConfigureSpeech("おせ", GimmickSpeechCondition.SpeakerMode.Color,
            new Color(0.9f, 0.2f, 0.2f), "", VolumeRequirement.Any, GimmickSpeechCondition.PositionMode.Leader);
        red.ConfigureProgress(2, true, 0f);
        var blue = new GimmickSpeechCondition();
        blue.ConfigureSpeech("ひけ", GimmickSpeechCondition.SpeakerMode.Color,
            new Color(0.2f, 0.4f, 0.9f), "", VolumeRequirement.Loud, GimmickSpeechCondition.PositionMode.NonLeader);
        var inner = new GimmickConditionGroup();
        inner.SetChildren(new GimmickConditionNode[] { red, blue });
        var root = new GimmickConditionGroup();
        root.SetChildren(new GimmickConditionNode[] { inner });
        root.ConfigureProgress(2, false, 0f);
        return root;
    }

    private static void SetRoot(Gimmick gimmick, GimmickConditionNode root)
    {
        var serialized = new SerializedObject(gimmick);
        var property = serialized.FindProperty("_conditionRoot");
        // 既に移行済みのPrefabインスタンスは同じ型の各フィールドに上書きを記録する。
        if (property.managedReferenceValue is GimmickSpeechCondition && root is GimmickSpeechCondition speech)
        {
            property.FindPropertyRelative("_word").stringValue = speech.Word;
            property.FindPropertyRelative("_speakerMode").enumValueIndex = (int)speech.Speaker;
            property.FindPropertyRelative("_requiredColor").colorValue = speech.RequiredColor;
            property.FindPropertyRelative("_speakerKey").stringValue = speech.SpeakerKey;
            property.FindPropertyRelative("_volume").enumValueIndex = (int)speech.Volume;
            property.FindPropertyRelative("_position").enumValueIndex = (int)speech.Position;
            property.FindPropertyRelative("_requiredCount").intValue = speech.RequiredCount;
            property.FindPropertyRelative("_requiresContinuousInput").boolValue = speech.RequiresContinuousInput;
            property.FindPropertyRelative("_timeLimitSeconds").floatValue = speech.TimeLimitSeconds;
        }
        else property.managedReferenceValue = root;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(gimmick);
        EditorUtility.SetDirty(gimmick);
    }

    private static void MigratePrefab(string path) => EditPrefab(path, gimmick =>
    {
        if (!gimmick.HasConditionTree) SetRoot(gimmick, ReadLegacy(gimmick));
    });

    private static void EditPrefab(string path, Action<Gimmick> edit)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var gimmicks = root.GetComponentsInChildren<Gimmick>(true);
            if (gimmicks.Length != 1) throw new InvalidOperationException("Gimmickが1個ではありません: " + path);
            edit(gimmicks[0]);
            if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                throw new InvalidOperationException("Prefabの保存に失敗: " + path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static void CheckSources()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScene) == null ||
            AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SourceSettings) == null)
            throw new InvalidOperationException("本番シーンまたは配置設定がありません");
        foreach (string name in PrefabNames) LoadGimmick(PrefabFolder + name + ".prefab");
    }

    private static Gimmick LoadGimmick(string path)
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var gimmick = root != null ? root.GetComponentInChildren<Gimmick>(true) : null;
        if (gimmick == null) throw new InvalidOperationException("Prefabが見つかりません: " + path);
        return gimmick;
    }

    private static void Copy(string from, string to)
    {
        if (string.IsNullOrEmpty(from) || !AssetDatabase.CopyAsset(from, to))
            throw new InvalidOperationException("複製できません: " + from + " -> " + to);
    }

    private static T[] FindAll<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

    private static T FindOne<T>(Scene scene) where T : Component
    {
        var all = FindAll<T>(scene);
        if (all.Length != 1) throw new InvalidOperationException(typeof(T).Name + " が1個ではありません");
        return all[0];
    }

    private static void SetProperty(Component component, string name, Action<SerializedProperty> set)
    {
        var serialized = new SerializedObject(component);
        var property = serialized.FindProperty(name);
        if (property == null) throw new InvalidOperationException("設定が見つかりません: " + name);
        set(property);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(component);
        EditorUtility.SetDirty(component);
    }

    [MenuItem("Tools/Gimmick Conditions/Run Logic Checks")]
    public static void RunLogicChecks()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var obj = new GameObject("ConditionTestSpeaker") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var speaker = obj.AddComponent<RunnerMember>();
            var first = new GimmickSpeechCondition();
            first.ConfigureSpeech("おせ", GimmickSpeechCondition.SpeakerMode.Any, Color.white, "",
                VolumeRequirement.Loud, GimmickSpeechCondition.PositionMode.Any);
            first.ConfigureProgress(2, true, 0f);
            var second = new GimmickSpeechCondition();
            second.ConfigureSpeech("おせ", GimmickSpeechCondition.SpeakerMode.Any, Color.white, "",
                VolumeRequirement.Loud, GimmickSpeechCondition.PositionMode.Any);
            var inner = new GimmickConditionGroup();
            inner.SetChildren(new GimmickConditionNode[] { first, second });
            var group = new GimmickConditionGroup();
            group.SetChildren(new GimmickConditionNode[] { inner });
            group.ConfigureProgress(2, false, 0f);

            var engine = new GimmickConditionEvaluator(group, 2f, null);
            var loud = new GimmickContext("おせ", speaker, null, 1f);
            var quiet = new GimmickContext("おせ", speaker, null, 0f);
            Check(engine.IsValid && !engine.Advance(quiet, 0f), "無効な声量を拒否");
            Check(engine.Advance(loud, 0f) && engine.GetProgress()[2].Current == 1 &&
                engine.GetProgress()[3].Current == 0, "1発話の重複計上を防止");
            Check(engine.Tick(3f) && engine.GetProgress()[2].Current == 0, "共通間隔で時間切れ");
            for (int i = 0; i < 3; i++) Check(engine.Advance(loud, 4f + i * 0.5f), "1セット目");
            Check(engine.GetProgress()[0].Current == 1 && engine.GetProgress()[2].Current == 0, "セットの初期化");
            for (int i = 0; i < 3; i++) Check(engine.Advance(loud, 6f + i * 0.5f), "2セット目");
            Check(engine.IsComplete, "グループ2セットの完了");
            var remote = new GimmickConditionEvaluator(group, 2f, null);
            remote.ApplyRemoteProgress(engine.GetProgress());
            Check(remote.GetProgress()[0].IsComplete && !remote.Advance(loud, 10f), "ゲスト表示のみ");
            engine.Reset();
            Check(!engine.IsComplete && engine.GetProgress().All(p => !p.HasProgress), "リセット");
            var infinite = new GimmickSpeechCondition();
            infinite.ConfigureProgress(0, true, 0f);
            var repeat = new GimmickConditionEvaluator(infinite, 2f, null);
            Check(repeat.Advance(loud, 0f) && repeat.GetProgress()[0].IsActive && !repeat.IsComplete, "上限なし");
            Check(repeat.Tick(3f) && !repeat.GetProgress()[0].IsActive, "上限なしの成立解除");
            Debug.Log("[条件検証] Logic Checks: 全項目成功");
        }
        catch (Exception e) { Debug.LogError("[条件検証] Logic Checks: " + e.Message); }
        finally { UnityEngine.Object.DestroyImmediate(obj); }
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }
}
