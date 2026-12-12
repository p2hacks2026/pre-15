using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>音素材の整理と検証・本番シーンへの音響設定を作業者が行う一時ツール。</summary>
public sealed class GameAudioSetup : EditorWindow
{
    private const string Root = "Assets/_Project/Audio/";
    private const string Production = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string Sandbox = "Assets/_Sandbox/GameAudioTest/GameAudioTest.unity";

    private sealed class Entry
    {
        public readonly string OldPath;
        public readonly string NewPath;
        public readonly string Field;
        public AudioClip Clip;
        public float Volume;
        public Entry(string folder, string oldName, string newName, string field, float volume = 0f)
        {
            OldPath = Root + folder + "/" + oldName + ".mp3";
            NewPath = Root + folder + "/" + newName + ".mp3";
            Field = field;
            Volume = volume;
        }
    }

    private Entry[] _entries;
    private Vector2 _scroll;
    private bool _isScanned;
    private bool _overwriteExisting;
    private bool _isSoloSandbox = true;
    private float _successAttackFraction = .5f;
    private float _successAttackTrimSeconds = 1f;
    private float _failureAttackTrimSeconds = 3f;
    private float _heartbeatStartTime = 10f;
    private float _passionInterval = 1.5f;

    [MenuItem("Tools/P2hacks/#160 Game Audio")]
    private static void Open() => GetWindow<GameAudioSetup>("Game Audio");

    private void OnEnable()
    {
        _entries = new[]
        {
            new Entry("BGM", "BGM_Title_01", "BGM_Title_01", "_title", 0.35f),
            new Entry("BGM", "BGM_Lobby_Neon_Standby", "BGM_Lobby_01", "_lobby", 0.25f),
            new Entry("BGM", "BGM_Escape_01", "BGM_Escape_01", "_escape", 0.25f),
            new Entry("SE", "se_ui", "SE_UIClick_01", "_uiClick", 0.25f),
            new Entry("SE", "se_start", "SE_Start_01", "_start", 0.5f),
            new Entry("SE", "SE_AbilityOk_01", "SE_AbilityOk_01", "_voiceSuccess", 0.35f),
            new Entry("SE", "se_change", "SE_LeaderSwitch_01", "_leaderSwitch", 0.4f),
            new Entry("SE", "se_criteria", "SE_GimmickCondition_01", "_gimmickCondition", 0.4f),
            new Entry("SE", "se_gimmick", "SE_GimmickComplete_01", "_gimmickComplete", 0.45f),
            new Entry("SE", "se_passion", "SE_Passion_01", "_passion", 0.35f),
            // 足音は使用しないが素材自体は保持する。
            new Entry("SE", "SE_Footstep_01", "SE_Footstep_01", null),
            new Entry("SE", "SE_MonsterFootstep_01", "SE_MonsterFootstep_01", null),
            new Entry("SE", "SE_LabAmbience_01", "SE_LabAmbience_01", "_ambience", 0.1f),
            new Entry("SE", "SE_MonsterNear_01", "SE_MonsterNear_01", "_noticeClip", 0.18f),
            new Entry("SE", "run_critical_no_laser", "SE_MonsterApproach_01", "_approachClip", 0.35f),
            new Entry("SE", "se_heartbeat", "SE_Heartbeat_01", "_heartbeatClip", 0.65f),
            new Entry("SE", "se_open_door", "SE_DoorOpen_01", "_doorOpen", 0.5f),
            new Entry("SE", "se_close_door", "SE_DoorClose_01", "_doorClose", 0.5f),
            new Entry("SE", "se_monster_attack", "SE_MonsterAttack_01", "_monsterAttack", 0.5f),
            new Entry("SE", "se_gameclear", "SE_Clear_01", "_clear", 0.5f),
            new Entry("SE", "se_gameover", "SE_Fail_01", null),
            // 同用途の旧素材は予備として保持し、二重に再生しない。
            new Entry("SE", "game_over", "SE_Fail_02", null),
            new Entry("BGM", "BGM_Result_01", "BGM_Result_01", "_result", 0.2f)
        };
        ScanAudioAssets();
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("素材の改名は作業者が実行します。Sandboxではシーンの参照設定だけを変更し、本番Prefabは編集しません。未設定素材は任意です。", MessageType.Info);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Scan Audio Assets")) ScanAudioAssets();
            _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.MinHeight(160));
            foreach (Entry entry in _entries)
            {
                if (entry.Field == null) continue;
                entry.Clip = (AudioClip)EditorGUILayout.ObjectField(
                    Path.GetFileNameWithoutExtension(entry.NewPath), entry.Clip, typeof(AudioClip), false);
                entry.Volume = EditorGUILayout.Slider("音量", entry.Volume, 0f, 1f);
            }
            EditorGUILayout.EndScrollView();
            _overwriteExisting = EditorGUILayout.ToggleLeft("既存の素材・音量設定を上書きする", _overwriteExisting);
            _isSoloSandbox = EditorGUILayout.ToggleLeft("SandboxをSolo Modeにする", _isSoloSandbox);
            _successAttackFraction = EditorGUILayout.Slider("成功時の攻撃音の再生割合", _successAttackFraction, .05f, 1f);
            _successAttackTrimSeconds = Mathf.Max(0f, EditorGUILayout.FloatField("成功時の追加短縮（秒）", _successAttackTrimSeconds));
            _failureAttackTrimSeconds = Mathf.Max(0f, EditorGUILayout.FloatField("失敗時の短縮（秒）", _failureAttackTrimSeconds));
            _heartbeatStartTime = Mathf.Max(0f, EditorGUILayout.FloatField("心拍音の開始猶予（秒）", _heartbeatStartTime));
            _passionInterval = EditorGUILayout.Slider("パッション最小間隔", _passionInterval, .1f, 5f);
            if (GUILayout.Button("Read Sandbox Settings")) Run(ReadSandboxSettings);
            if (GUILayout.Button("Rename / Import Audio Assets")) Run(RenameAndImport);
            if (GUILayout.Button("Validate")) Run(() => { if (ValidateSetup()) Debug.Log("[音響] 素材の検証完了。未設定は省略します。"); });
            if (GUILayout.Button("Apply to Sandbox")) Run(ApplyToSandbox);
            if (GUILayout.Button("Apply to Production")) Run(ApplyToProduction);
        }
    }

    private static void Run(Action action)
    {
        try { action(); }
        catch (Exception exception) { Debug.LogError("[#160] 適用を中止しました: " + exception); }
    }

    private void ScanAudioAssets()
    {
        foreach (Entry entry in _entries)
        {
            entry.Clip = AssetDatabase.LoadAssetAtPath<AudioClip>(entry.NewPath);
            if (entry.Clip == null) entry.Clip = AssetDatabase.LoadAssetAtPath<AudioClip>(entry.OldPath);
        }
        _isScanned = true;
    }

    private bool ValidateSetup()
    {
        if (!_isScanned) ScanAudioAssets();
        foreach (Entry entry in _entries)
        {
            if (entry.OldPath != entry.NewPath && File.Exists(entry.OldPath) && File.Exists(entry.NewPath))
                throw new InvalidOperationException("改名先と元の素材が両方存在します: " + entry.NewPath);
            if (entry.Clip == null) continue;
            string path = AssetDatabase.GetAssetPath(entry.Clip);
            if (string.IsNullOrEmpty(path) || path.StartsWith("Assets/_Sandbox/", StringComparison.Ordinal))
                throw new InvalidOperationException("本番から参照できない素材です: " + path);
        }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Production) == null)
            throw new InvalidOperationException("本番シーンがありません: " + Production);
        return true;
    }

    private void RenameAndImport()
    {
        if (!ValidateSetup() || !EditorUtility.DisplayDialog("音素材の整理",
            "既存GUIDを維持して改名し、BGMとSEの読み込み設定を適用します。", "実行", "中止")) return;
        foreach (Entry entry in _entries)
        {
            AudioClip old = AssetDatabase.LoadAssetAtPath<AudioClip>(entry.OldPath);
            if (entry.OldPath != entry.NewPath && old != null)
            {
                string guid = AssetDatabase.AssetPathToGUID(entry.OldPath);
                string error = AssetDatabase.MoveAsset(entry.OldPath, entry.NewPath);
                if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
                if (AssetDatabase.AssetPathToGUID(entry.NewPath) != guid)
                    throw new InvalidOperationException("GUIDが変化しました: " + entry.NewPath);
            }
            var importer = AssetImporter.GetAtPath(entry.NewPath) as AudioImporter;
            if (importer == null) continue;
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            bool isLong = entry.NewPath.Contains("/BGM/") || entry.Field == "_ambience" ||
                entry.Field == "_noticeClip"; // 短い接近音は展開済みの音源でループさせる。
            AudioClipLoadType loadType = isLong ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
            if (settings.loadType == loadType) continue;
            settings.loadType = loadType;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }
        AssetDatabase.SaveAssets();
        ScanAudioAssets();
        Debug.Log("[音響] 改名・インポート設定完了。");
    }

    private static SerializedProperty ClipProperty(Entry entry, SerializedObject audio, SerializedObject danger)
    {
        return entry.Field.EndsWith("Clip", StringComparison.Ordinal) ?
            danger.FindProperty(entry.Field) : audio.FindProperty(entry.Field + "._clip");
    }

    private static SerializedProperty VolumeProperty(Entry entry, SerializedObject audio, SerializedObject danger)
    {
        return entry.Field.EndsWith("Clip", StringComparison.Ordinal) ?
            danger.FindProperty(entry.Field.Substring(0, entry.Field.Length - 4) + "Volume") :
            audio.FindProperty(entry.Field + "._volume");
    }

    private void ReadSandboxSettings()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != Sandbox)
            throw new InvalidOperationException("先に検証シーンを開いてください: " + Sandbox);
        var audio = new SerializedObject(RequireOne<GameAudioDirector>(scene));
        var danger = new SerializedObject(RequireOne<ChaserCrisisView>(scene));
        foreach (Entry entry in _entries)
        {
            if (entry.Field == null) continue;
            entry.Clip = (AudioClip)ClipProperty(entry, audio, danger).objectReferenceValue;
            entry.Volume = VolumeProperty(entry, audio, danger).floatValue;
        }
        _successAttackFraction = audio.FindProperty("_successAttackFraction").floatValue;
        _successAttackTrimSeconds = audio.FindProperty("_successAttackTrimSeconds").floatValue;
        _failureAttackTrimSeconds = audio.FindProperty("_failureAttackTrimSeconds").floatValue;
        _heartbeatStartTime = danger.FindProperty("_heartbeatStartTime").floatValue;
        _passionInterval = audio.FindProperty("_passionInterval").floatValue;
        _overwriteExisting = true;
        Repaint();
        Debug.Log("[音響] Sandboxの素材・音量・間隔を読み取りました。");
    }

    private void ApplyToSandbox()
    {
        if (!ValidateSetup() || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Sandbox) == null &&
            !AssetDatabase.CopyAsset(Production, Sandbox))
            throw new InvalidOperationException("検証シーンの複製に失敗しました。");
        ApplyAudioSettings(EditorSceneManager.OpenScene(Sandbox, OpenSceneMode.Single));
    }

    private void ApplyToProduction()
    {
        if (!ValidateSetup() || !EditorUtility.DisplayDialog("本番反映",
            "Sandboxでの動作確認後に実行してください。本番シーンの音響設定だけを変更します。", "実行", "中止") ||
            !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        // Sandboxの調整結果を明示的に読み込み、最新本番のシーンそのものは上書きしない。
        if (SceneManager.GetActiveScene().path == Sandbox) ReadSandboxSettings();
        if (!ValidateSetup()) return;
        ApplyAudioSettings(EditorSceneManager.OpenScene(Production, OpenSceneMode.Single));
    }

    private static T[] Components<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

    private static T RequireOne<T>(Scene scene) where T : Component
    {
        T[] components = Components<T>(scene);
        if (components.Length != 1)
            throw new InvalidOperationException(typeof(T).Name + " を一意に特定できません: " + components.Length);
        return components[0];
    }

    private void ApplyAudioSettings(Scene scene)
    {
        RunnerNetworkSync network = RequireOne<RunnerNetworkSync>(scene);
        RunnerTrain train = RequireOne<RunnerTrain>(scene);
        ChaserCrisisView crisis = RequireOne<ChaserCrisisView>(scene);
        GameAudioDirector[] directors = Components<GameAudioDirector>(scene);
        if (directors.Length > 1) throw new InvalidOperationException("音響管理が重複しています。");

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Apply Game Audio");
        try
        {
            GameAudioDirector director = directors.Length == 1 ? directors[0] : null;
            if (director == null)
            {
                var root = new GameObject("GameAudio");
                Undo.RegisterCreatedObjectUndo(root, "Create Game Audio");
                SceneManager.MoveGameObjectToScene(root, scene);
                director = Undo.AddComponent<GameAudioDirector>(root);
            }
            var audio = new SerializedObject(director);
            var danger = new SerializedObject(crisis);
            audio.FindProperty("_network").objectReferenceValue = network;
            audio.FindProperty("_train").objectReferenceValue = train;
            foreach (Entry entry in _entries)
            {
                if (entry.Field == null) continue;
                SerializedProperty property = ClipProperty(entry, audio, danger);
                SerializedProperty volume = VolumeProperty(entry, audio, danger);
                if (property == null || volume == null)
                    throw new InvalidOperationException("設定項目がありません: " + entry.Field);
                if (!_overwriteExisting && property.objectReferenceValue != null)
                {
                    // 旧初期値だけ更新し、作業者が別途調整した音量は保持する。
                    if (entry.Field == "_heartbeatClip" &&
                        (Mathf.Approximately(volume.floatValue, .25f) || Mathf.Approximately(volume.floatValue, .45f)))
                        volume.floatValue = .65f;
                    continue;
                }
                property.objectReferenceValue = entry.Clip;
                volume.floatValue = entry.Volume;
            }
            if (directors.Length == 0 || _overwriteExisting)
            {
                audio.FindProperty("_successAttackFraction").floatValue = _successAttackFraction;
                audio.FindProperty("_successAttackTrimSeconds").floatValue = _successAttackTrimSeconds;
                audio.FindProperty("_failureAttackTrimSeconds").floatValue = _failureAttackTrimSeconds;
                danger.FindProperty("_heartbeatStartTime").floatValue = _heartbeatStartTime;
                audio.FindProperty("_passionInterval").floatValue = _passionInterval;
            }
            if (scene.path == Sandbox)
            {
                var networkSettings = new SerializedObject(network);
                SerializedProperty solo = networkSettings.FindProperty("_soloMode");
                if (solo == null) throw new InvalidOperationException("Solo Modeの設定が見つかりません。");
                solo.boolValue = _isSoloSandbox;
                networkSettings.ApplyModifiedProperties();
            }
            audio.ApplyModifiedProperties();
            danger.ApplyModifiedProperties();
            if (PrefabUtility.IsPartOfPrefabInstance(crisis))
                PrefabUtility.RecordPrefabInstancePropertyModifications(crisis);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("シーンの保存に失敗しました。");
            Undo.CollapseUndoOperations(group);
            Debug.Log("[音響] 適用完了: " + scene.path);
        }
        catch
        {
            Undo.RevertAllDownToGroup(group);
            throw;
        }
    }
}
