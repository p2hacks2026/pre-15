using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>#235の検証・本番適用用。一時利用後はUnityから削除する。</summary>
public sealed class PlayerRunMotionSetup : EditorWindow
{
    private const string Root = "Assets/_Sandbox/PlayerRunMotionTest";
    private const string ProductionScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string ProductionRoom = "Assets/_Project/Prefabs/UI/RoomWaitingScreen.prefab";
    private const string ProductionRunner = "Assets/_Project/Prefabs/Player/Runner_Mvp.prefab";
    private const string PlayerModel = "Assets/_Project/Art/Models/Player_01.fbx";
    private const string SandboxScene = Root + "/PlayerRunMotionTest.unity";
    private const string SandboxRunner = Root + "/Runner_Mvp.prefab";
    private const string SelectionRow = "RunMotionSelection";

    [SerializeField] private AnimationClip[] _clips = new AnimationClip[UserSettingsStore.RunMotionCount];
    [SerializeField] private bool _sandboxApplied;

    [MenuItem("Pre15/Issue 235/Player Run Motion Setup")]
    public static void Open() => GetWindow<PlayerRunMotionSetup>("Player Run Motion");

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("Player_01.fbxから走行モーション4種類を順番に指定してください。1が初期値です。Idle・Jumpは選ばないでください。", MessageType.Info);
        if (_clips == null || _clips.Length != UserSettingsStore.RunMotionCount)
            _clips = new AnimationClip[UserSettingsStore.RunMotionCount];
        var available = AssetDatabase.LoadAllAssetsAtPath(PlayerModel).OfType<AnimationClip>()
            .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal)).ToArray();
        string[] names = new[] { "未選択" }.Concat(available.Select(c => c.name)).ToArray();
        for (int i = 0; i < _clips.Length; i++)
        {
            int current = Array.IndexOf(available, _clips[i]) + 1;
            int selected = EditorGUILayout.Popup("Motion " + (i + 1), current, names);
            _clips[i] = selected == 0 ? null : available[selected - 1];
            if (_clips[i] != null && !_clips[i].isLooping)
                EditorGUILayout.HelpBox("Loop Timeをインポート設定で確認してください: " + _clips[i].name, MessageType.Warning);
        }
        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Apply to Sandbox")) ApplyToSandbox();
            using (new EditorGUI.DisabledScope(!_sandboxApplied && !AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene)))
                if (GUILayout.Button("Apply to Production")) ApplyToProduction();
        }
        EditorGUILayout.HelpBox("Sandboxで選択・走行・停止・ロビー帰還・UIを確認後、本番へ適用してください。本番ではソロモードを変更しません。", MessageType.None);
    }

    private void ValidateClips()
    {
        if (_clips == null || _clips.Length != UserSettingsStore.RunMotionCount ||
            _clips.Any(c => c == null || AssetDatabase.GetAssetPath(c) != PlayerModel) ||
            _clips.Distinct().Count() != UserSettingsStore.RunMotionCount)
            throw new InvalidOperationException("Player_01.fbxの異なる走行クリップを4種類指定してください。");
        if (_clips.Any(c => !c.isLooping))
            Debug.LogWarning("[#235] Loop Timeが無効なクリップがあります。UnityのAnimation設定と走行中のループを必ず確認してください。");
    }

    private void ApplyToSandbox()
    {
        try
        {
            ValidateClips();
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (!AssetDatabase.IsValidFolder(Root)) throw new InvalidOperationException("検証フォルダが見つかりません。");
            CopyIfMissing(ProductionScene, SandboxScene);
            CopyIfMissing(ProductionRunner, SandboxRunner);
            Scene scene = EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
            RoomWaitingScreen view = FindOne<RoomWaitingScreen>(scene);
            RunnerNetworkSync network = FindOne<RunnerNetworkSync>(scene);
            ValidateScene(view);
            if (PrefabUtility.IsPartOfPrefabInstance(view.gameObject))
            {
                GameObject instance = PrefabUtility.GetOutermostPrefabInstanceRoot(view.gameObject);
                if (instance != view.gameObject)
                    throw new InvalidOperationException("ロビーPrefabの構造が変わっています。");
                PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
            }
            ConfigureRunnerPrefab(SandboxRunner);
            ConfigureUi(view);
            LayoutScenePanels(view);
            RunnerMember runner = AssetDatabase.LoadAssetAtPath<GameObject>(SandboxRunner).GetComponent<RunnerMember>();
            var serialized = new SerializedObject(network);
            RequireProperty(serialized, "_runnerPrefab").objectReferenceValue = runner;
            RequireProperty(serialized, "_soloMode").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Record(network);
            SaveScene(scene);
            _sandboxApplied = true;
            Debug.Log("[#235] Sandboxへ適用しました: " + SandboxScene);
        }
        catch (Exception exception) { Debug.LogError("[#235] Sandbox適用を中止: " + exception); }
    }

    private void ApplyToProduction()
    {
        try
        {
            ValidateClips();
            if (!EditorUtility.DisplayDialog("#235 本番適用", "Sandboxで4種類の走行・UIを確認しましたか？ 本番PrefabとEscapeStageを更新します。", "適用", "キャンセル")) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Scene scene = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
            ValidateScene(FindOne<RoomWaitingScreen>(scene));
            ConfigureRunnerPrefab(ProductionRunner);
            GameObject root = PrefabUtility.LoadPrefabContents(ProductionRoom);
            try
            {
                RoomWaitingScreen view = root.GetComponent<RoomWaitingScreen>();
                if (view == null) throw new InvalidOperationException("ロビーPrefabのビューが見つかりません。");
                ConfigureUi(view);
                PrefabUtility.SaveAsPrefabAsset(root, ProductionRoom, out bool success);
                if (!success) throw new InvalidOperationException("ロビーPrefabを保存できませんでした。");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            // 最新のPrefabを再読み込みし、シーン固有の名前・マイク参照を維持する。
            scene = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
            RoomWaitingScreen room = FindOne<RoomWaitingScreen>(scene);
            LayoutPersonal(room);
            LayoutScenePanels(room);
            SaveScene(scene);
            Debug.Log("[#235] 本番へ適用しました。動作確認後、一時ツールと検証環境をUnityから削除してください。");
        }
        catch (Exception exception) { Debug.LogError("[#235] 本番適用を中止: " + exception); }
    }

    private static void CopyIfMissing(string source, string destination)
    {
        if (AssetDatabase.LoadMainAssetAtPath(destination) == null && !AssetDatabase.CopyAsset(source, destination))
            throw new InvalidOperationException("検証アセットを複製できません: " + source);
    }

    private void ConfigureRunnerPrefab(string path)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            RunnerAnimation runner = root.GetComponent<RunnerAnimation>();
            if (runner == null) throw new InvalidOperationException("RunnerAnimationが見つかりません: " + path);
            var serialized = new SerializedObject(runner);
            Animator animator = RequireProperty(serialized, "_animator").objectReferenceValue as Animator;
            if (animator == null || animator.runtimeAnimatorController == null)
                throw new InvalidOperationException("既存Animatorの参照がありません。");
            AnimationClip baseClip = animator.runtimeAnimatorController.animationClips
                .FirstOrDefault(c => c.name == "RunClip");
            if (baseClip == null) throw new InvalidOperationException("既存のRunClipを特定できません。");
            RequireProperty(serialized, "_baseRunClip").objectReferenceValue = baseClip;
            SerializedProperty motions = RequireProperty(serialized, "_runMotions");
            motions.arraySize = _clips.Length;
            for (int i = 0; i < _clips.Length; i++) motions.GetArrayElementAtIndex(i).objectReferenceValue = _clips[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
            if (!success) throw new InvalidOperationException("プレイヤーPrefabを保存できません: " + path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static void ConfigureUi(RoomWaitingScreen view)
    {
        RectTransform card = LayoutPersonal(view);
        var serialized = new SerializedObject(view);
        Button close = RequireProperty(serialized, "_closePersonalButton").objectReferenceValue as Button;
        if (close == null) throw new InvalidOperationException("閉じるボタンがありません。");
        TMP_Text heading = RequireChild(card, "PersonalHeading").GetComponent<TMP_Text>();
        if (heading == null) throw new InvalidOperationException("個人設定の見出しがありません。");

        RectTransform row = card.Find(SelectionRow) as RectTransform;
        if (row == null)
        {
            var go = new GameObject(SelectionRow, typeof(RectTransform));
            go.layer = card.gameObject.layer;
            row = (RectTransform)go.transform;
            row.SetParent(card, false);
        }
        SetRect(row, .065f, .145f, .935f, .31f);
        TMP_Text caption = GetOrCreateText(row, "Heading", heading);
        ConfigureText(caption, "走行モーション", 26f);
        SetRect(caption.rectTransform, .04f, .60f, .96f, .98f);
        TMP_Text value = GetOrCreateText(row, "Value", heading);
        ConfigureText(value, "モーション 1 / 4", 32f);
        SetRect(value.rectTransform, .20f, .02f, .80f, .57f);
        Button previous = GetOrCreateButton(row, "Previous", close, "＜");
        Button next = GetOrCreateButton(row, "Next", close, "＞");
        SetRect((RectTransform)previous.transform, .04f, .02f, .18f, .57f);
        SetRect((RectTransform)next.transform, .82f, .02f, .96f, .57f);
        RequireProperty(serialized, "_previousRunMotionButton").objectReferenceValue = previous;
        RequireProperty(serialized, "_nextRunMotionButton").objectReferenceValue = next;
        RequireProperty(serialized, "_runMotionLabel").objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        Record(view);
    }

    private static RectTransform LayoutPersonal(RoomWaitingScreen view)
    {
        var serialized = new SerializedObject(view);
        GameObject personal = RequireProperty(serialized, "_personalPanel").objectReferenceValue as GameObject;
        Button open = RequireProperty(serialized, "_openPersonalButton").objectReferenceValue as Button;
        if (personal == null || open == null) throw new InvalidOperationException("個人設定パネルの参照がありません。");
        RectTransform card = RequireChild(personal.transform, "Card");
        TMP_Text openLabel = open.GetComponentInChildren<TMP_Text>(true);
        TMP_Text heading = RequireChild(card, "PersonalHeading").GetComponent<TMP_Text>();
        if (openLabel == null || heading == null) throw new InvalidOperationException("個人設定の文字が見つかりません。");
        SetTitle(openLabel);
        SetTitle(heading);
        SetRect(card, .15f, .025f, .85f, .975f);
        SetRect(heading.rectTransform, .065f, .862f, .935f, .965f);
        SetRect(RequireChild(card, "HeadingLine"), .065f, .849f, .935f, .852f);
        SetRect(RequireChild(card, "SectionLine"), .065f, .605f, .935f, .608f);
        SetRect(RequireChild(card, "Close"), .34f, .035f, .66f, .12f);
        return card;
    }

    private static void ValidateScene(RoomWaitingScreen view)
    {
        var serialized = new SerializedObject(view);
        GameObject registration = RequireProperty(serialized, "_registrationPanel").objectReferenceValue as GameObject;
        GameObject calibration = RequireProperty(serialized, "_calibrationPanel").objectReferenceValue as GameObject;
        GameObject personal = RequireProperty(serialized, "_personalPanel").objectReferenceValue as GameObject;
        if (registration == null || calibration == null || personal == null ||
            !registration.transform.IsChildOf(personal.transform) || !calibration.transform.IsChildOf(personal.transform))
            throw new InvalidOperationException("シーン固有の名前・マイク設定の参照を確認してください。");
    }

    private static void LayoutScenePanels(RoomWaitingScreen view)
    {
        ValidateScene(view);
        var serialized = new SerializedObject(view);
        GameObject registration = (GameObject)RequireProperty(serialized, "_registrationPanel").objectReferenceValue;
        GameObject calibration = (GameObject)RequireProperty(serialized, "_calibrationPanel").objectReferenceValue;
        SetRect((RectTransform)registration.transform, .065f, .615f, .935f, .83f);
        SetRect((RectTransform)calibration.transform, .065f, .325f, .935f, .595f);
    }

    private static TMP_Text GetOrCreateText(RectTransform parent, string name, TMP_Text template)
    {
        Transform existing = parent.Find(name);
        if (existing != null)
            return existing.GetComponent<TMP_Text>() ?? throw new InvalidOperationException("文字の構造が不正です: " + name);
        GameObject go = Instantiate(template.gameObject, parent, false);
        go.name = name;
        return go.GetComponent<TMP_Text>();
    }

    private static Button GetOrCreateButton(RectTransform parent, string name, Button template, string text)
    {
        Transform existing = parent.Find(name);
        Button button;
        if (existing == null)
        {
            GameObject go = Instantiate(template.gameObject, parent, false);
            go.name = name;
            button = go.GetComponent<Button>();
        }
        else button = existing.GetComponent<Button>();
        if (button == null) throw new InvalidOperationException("ボタンの構造が不正です: " + name);
        // 閉じる処理を複製先へ残さず、ビュー側の実行時リスナーだけで動かす。
        button.onClick = new Button.ButtonClickedEvent();
        Navigation navigation = button.navigation;
        navigation.mode = Navigation.Mode.Automatic;
        button.navigation = navigation;
        button.interactable = true;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label == null) throw new InvalidOperationException("ボタンの文字がありません: " + name);
        ConfigureText(label, text, 32f);
        Record(button);
        return button;
    }

    private static void ConfigureText(TMP_Text text, string value, float max)
    {
        text.text = value;
        text.alignment = TextAlignmentOptions.Center;
        text.enableAutoSizing = true;
        text.fontSizeMin = 12f;
        text.fontSizeMax = max;
        text.raycastTarget = false;
        Record(text);
    }

    private static void SetTitle(TMP_Text text)
    {
        if (text.text == "プレイヤー設定") return;
        text.text = "プレイヤー設定";
        text.enableAutoSizing = true;
        Record(text);
    }

    private static RectTransform RequireChild(Transform parent, string path) =>
        parent.Find(path) as RectTransform ?? throw new InvalidOperationException("UIの構造が変わっています: " + path);

    private static void SetRect(RectTransform rect, float x0, float y0, float x1, float y1)
    {
        var min = new Vector2(x0, y0);
        var max = new Vector2(x1, y1);
        if (rect.anchorMin == min && rect.anchorMax == max &&
            rect.offsetMin == Vector2.zero && rect.offsetMax == Vector2.zero) return;
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        Record(rect);
    }

    private static void Record(UnityEngine.Object target)
    {
        EditorUtility.SetDirty(target);
        if (PrefabUtility.IsPartOfPrefabInstance(target))
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }

    private static SerializedProperty RequireProperty(SerializedObject target, string name) =>
        target.FindProperty(name) ?? throw new InvalidOperationException("参照が見つかりません: " + name);

    private static T FindOne<T>(Scene scene) where T : Component
    {
        T[] objects = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();
        if (objects.Length != 1) throw new InvalidOperationException(typeof(T).Name + " の個数が不正です: " + objects.Length);
        return objects[0];
    }

    private static void SaveScene(Scene scene)
    {
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("シーンを保存できません: " + scene.path);
        AssetDatabase.SaveAssets();
    }
}
