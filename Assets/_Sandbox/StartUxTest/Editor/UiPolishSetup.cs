using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>#250の追加UI調整用。一時的なEditorツール。本番にはスクリプトを残さない。</summary>
public sealed class UiPolishSetup : EditorWindow
{
    private const string ProductionScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SandboxScene = "Assets/_Sandbox/StartUxTest/EscapeStage.unity";
    private const string ProductionHud = "Assets/_Project/Prefabs/UI/HUD.prefab";
    private const string ProductionResult = "Assets/_Project/Prefabs/UI/ResultScreen.prefab";
    private const string HandleSprite = "Assets/_Project/Art/Sprites/UI/Settings/SettingsSliderHandle.png";
    private static readonly Color Cyan = new Color32(101, 217, 240, 255);

    [MenuItem("Tools/P2hacks/#250 UI Polish")]
    private static void Open()
    {
        GetWindow<UiPolishSetup>("#250 UI Polish");
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("スライダーの配色・退出ボタン・音量ゲージ・RESULTの配置を一括調整します。頭上マーカーはスクリプトで変更済みです。", MessageType.Info);
        EditorGUILayout.LabelField("検証シーン", SandboxScene);
        EditorGUILayout.LabelField("コピー元", "main 06fe058");
        EditorGUILayout.HelpBox("既存のSandboxは上書きしません。本番ではHUDとResultのPrefab、EscapeStageのスライダーだけを保存します。タイトル・ロビーのPrefabは編集しません。", MessageType.None);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling))
        {
            if (GUILayout.Button("Apply to Sandbox", GUILayout.Height(30)))
                Run(ApplyToSandbox);
            if (GUILayout.Button("Apply to Production", GUILayout.Height(30)))
                Run(ApplyToProduction);
        }
    }

    private static void Run(Action action)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
        try
        {
            action();
        }
        catch (Exception exception)
        {
            Debug.LogError("[#250] UIの適用を中止しました: " + exception);
            EditorUtility.DisplayDialog("#250", "適用中にエラーが発生しました。ConsoleとGitの差分を確認してください。", "OK");
        }
    }

    private static void ApplyToSandbox()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ProductionScene) == null ||
                !AssetDatabase.CopyAsset(ProductionScene, SandboxScene))
                throw new InvalidOperationException("本番シーンをSandboxに複製できません。");
        }

        Scene scene = EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
        var calibration = FindOne<VoiceCalibrationPanel>(scene);
        var room = FindOne<RoomWaitingScreen>(scene);
        var hud = FindOne<InGameExitView>(scene);
        var result = FindOne<ResultScreen>(scene);
        Button close = ReadReference<Button>(room, "_closePersonalButton");

        // 参照を先に検証し、編集対象が異なるシーンへの誤適用を防ぐ。
        ValidateSliders(calibration.gameObject);
        ValidateSliders(room.gameObject);
        ValidateExitButton(hud.gameObject, close);
        var microphone = FindOne<MicrophoneStatusView>(scene, view =>
            TryReadReference<Image>(view, "_passionFill") != null);
        ValidateVoiceGauge(microphone.gameObject);
        ValidateResult(result.gameObject);

        AdjustSliders(calibration.gameObject);
        AdjustSliders(room.gameObject);
        AdjustExitButton(hud.gameObject, close);
        AdjustVoiceGauge(microphone.gameObject);
        AdjustResult(result.gameObject);
        SaveScene(scene);
        Debug.Log("[#250] Sandboxへの適用が完了しました。16:9のGameビューで検証してください。");
    }

    private static void ApplyToProduction()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null)
            throw new InvalidOperationException("先にApply to Sandboxで検証してください。");
        if (!EditorUtility.DisplayDialog("#250", "Sandboxで確認済みのUI調整を本番に適用します。ロビーのPrefab本体には変更を加えません。", "適用", "キャンセル")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        Scene scene = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
        var calibration = FindOne<VoiceCalibrationPanel>(scene);
        var room = FindOne<RoomWaitingScreen>(scene);
        Button close = ReadReference<Button>(room, "_closePersonalButton");
        ValidateSliders(calibration.gameObject);
        ValidateSliders(room.gameObject);

        GameObject hud = null;
        GameObject result = null;
        try
        {
            hud = PrefabUtility.LoadPrefabContents(ProductionHud);
            result = PrefabUtility.LoadPrefabContents(ProductionResult);
            // 全対象の存在と参照を検証してから、本番に保存する。
            ValidateExitButton(hud, close);
            ValidateVoiceGauge(hud);
            ValidateResult(result);

            AdjustExitButton(hud, close);
            AdjustVoiceGauge(hud);
            AdjustResult(result);
            AdjustSliders(calibration.gameObject);
            AdjustSliders(room.gameObject);

            SavePrefab(hud, ProductionHud);
            SavePrefab(result, ProductionResult);
            SaveScene(scene);
        }
        finally
        {
            if (hud != null) PrefabUtility.UnloadPrefabContents(hud);
            if (result != null) PrefabUtility.UnloadPrefabContents(result);
        }
        Debug.Log("[#250] 本番への適用が完了しました。EscapeStageで確認してください。");
    }

    private static void ValidateSliders(GameObject root)
    {
        foreach (Slider slider in GetTargetSliders(root)) GetHandleImage(slider);
    }

    private static void AdjustSliders(GameObject root)
    {
        foreach (Slider slider in GetTargetSliders(root))
        {
            Image handle = GetHandleImage(slider);
            if (handle.color == Cyan) continue;
            Undo.RecordObject(handle, "#250 スライダーの色");
            handle.color = Cyan;
            MarkChanged(handle);
        }
    }

    private static Slider[] GetTargetSliders(GameObject root)
    {
        var calibration = root.GetComponent<VoiceCalibrationPanel>();
        if (calibration != null)
            return new[] { ReadReference<Slider>(calibration, "_minSlider"),
                ReadReference<Slider>(calibration, "_maxSlider") };
        var room = root.GetComponent<RoomWaitingScreen>();
        if (room != null) return new[] { ReadReference<Slider>(room, "_sectionSlider") };
        throw new InvalidOperationException("スライダーの対象パネルが見つかりません。");
    }

    private static Image GetHandleImage(Slider slider)
    {
        if (!(slider.targetGraphic is Image image) || image.sprite == null ||
            AssetDatabase.GetAssetPath(image.sprite) != HandleSprite ||
            slider.handleRect == null || !image.transform.IsChildOf(slider.handleRect))
            throw new InvalidOperationException("既存の！ハンドルを特定できません: " + slider.name);
        return image;
    }

    private static Button GetExitButton(GameObject hud)
    {
        return ReadReference<Button>(FindOne<InGameExitView>(hud), "_exitButton");
    }

    private static void ValidateExitButton(GameObject hud, Button close)
    {
        Button exit = GetExitButton(hud);
        if (!(exit.targetGraphic is Image) || !(close.targetGraphic is Image source) ||
            source.sprite == null || exit.GetComponent<Outline>() == null ||
            close.GetComponent<Outline>() == null)
            throw new InvalidOperationException("既存の退出ボタンまたは閉じるボタンの枠が見つかりません。");
    }

    private static void AdjustExitButton(GameObject hud, Button close)
    {
        ValidateExitButton(hud, close);
        Button exit = GetExitButton(hud);
        Image image = (Image)exit.targetGraphic;
        Image source = (Image)close.targetGraphic;
        Outline outline = exit.GetComponent<Outline>();
        Outline sourceOutline = close.GetComponent<Outline>();
        // 既存Buttonと参照、アイコン、文言、クリック領域は維持する。
        Undo.RecordObjects(new UnityEngine.Object[] { image, outline }, "#250 退出ボタンの枠");
        image.sprite = source.sprite;
        image.type = source.type;
        image.color = source.color;
        image.preserveAspect = source.preserveAspect;
        image.fillCenter = source.fillCenter;
        image.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
        outline.enabled = sourceOutline.enabled;
        outline.effectColor = sourceOutline.effectColor;
        outline.effectDistance = sourceOutline.effectDistance;
        outline.useGraphicAlpha = sourceOutline.useGraphicAlpha;
        MarkChanged(image);
        MarkChanged(outline);
    }

    private static MicrophoneStatusView GetVoiceGauge(GameObject hud)
    {
        var views = hud.GetComponentsInChildren<MicrophoneStatusView>(true)
            .Where(view => TryReadReference<Image>(view, "_passionFill") != null).ToArray();
        if (views.Length != 1)
            throw new InvalidOperationException("ゲーム内の音量ゲージを一意に特定できません。");
        return views[0];
    }

    private static Image GetGaugeBackground(MicrophoneStatusView view)
    {
        var child = view.transform.Find("PassionBackground/Fit/Artwork");
        Image image = child != null ? child.GetComponent<Image>() : null;
        if (image == null || image.sprite == null ||
            AssetDatabase.GetAssetPath(image.sprite) != "Assets/_Project/Art/Sprites/UI/HUD/HUDVoiceBackground.png")
            throw new InvalidOperationException("音量ゲージの背景画像が見つかりません。");
        return image;
    }

    private static void ValidateVoiceGauge(GameObject hud)
    {
        var view = GetVoiceGauge(hud);
        Image fill = ReadReference<Image>(view, "_passionFill");
        GetGaugeBackground(view);
        if (fill.sprite == null ||
            AssetDatabase.GetAssetPath(fill.sprite) != "Assets/_Project/Art/Sprites/UI/HUD/HUDVoiceFill.png" ||
            fill.type != Image.Type.Filled || fill.fillMethod != Image.FillMethod.Vertical ||
            fill.fillOrigin != (int)Image.OriginVertical.Bottom)
            throw new InvalidOperationException("既存の縦方向の音量ゲージを特定できません。");
        var serialized = new SerializedObject(view);
        if (serialized.FindProperty("_fillMin") == null || serialized.FindProperty("_fillMax") == null)
            throw new InvalidOperationException("音量ゲージの充填範囲が見つかりません。");
    }

    private static void AdjustVoiceGauge(GameObject hud)
    {
        ValidateVoiceGauge(hud);
        var view = GetVoiceGauge(hud);
        Image fill = ReadReference<Image>(view, "_passionFill");
        RectTransform back = GetGaugeBackground(view).rectTransform;
        RectTransform front = fill.rectTransform;

        // 元PNGはどちらも1024x1536。半透明の余白を除いた本体は
        // 背景Y=205..1427、発光Y=188..1409（上から数える）。
        // 縦17.5px・横8pxの補正で発光を下・右へ寄せる。
        // 図柄自体の微差は残す。素材や声量判定には触れない。
        Vector2 span = back.anchorMax - back.anchorMin;
        Vector2 shift = new Vector2(span.x * (8f / 1024f), -span.y * (17.5f / 1536f));
        Undo.RecordObject(front, "#250 音量ゲージの位置");
        front.anchorMin = back.anchorMin + shift;
        front.anchorMax = back.anchorMax + shift;
        front.offsetMin = back.offsetMin;
        front.offsetMax = back.offsetMax;
        MarkChanged(front);

        var serialized = new SerializedObject(view);
        serialized.FindProperty("_fillMin").floatValue = 126f / 1536f;
        serialized.FindProperty("_fillMax").floatValue = 1348f / 1536f;
        serialized.ApplyModifiedProperties();
        MarkChanged(view);
    }

    private static TMP_Text GetResultHeading(GameObject result)
    {
        var screen = FindOne<ResultScreen>(result);
        var panel = ReadReference<GameObject>(screen, "_panel");
        Transform child = panel.transform.Find("UI206ResultHeading");
        TMP_Text text = child != null ? child.GetComponent<TMP_Text>() : null;
        if (text == null || text.text != "RESULT")
            throw new InvalidOperationException("リザルトのRESULT見出しが見つかりません。");
        return text;
    }

    private static void ValidateResult(GameObject result)
    {
        GetResultHeading(result);
    }

    private static void AdjustResult(GameObject result)
    {
        TMP_Text heading = GetResultHeading(result);
        RectTransform rect = heading.rectTransform;
        Undo.RecordObjects(new UnityEngine.Object[] { heading, rect }, "#250 RESULT見出し");
        // 枠の中央のくぼみとアクセント線の間に配置する。
        rect.anchorMin = new Vector2(0.29166666f, 0.738f);
        rect.anchorMax = new Vector2(0.7083333f, 0.788f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        heading.enableAutoSizing = true;
        heading.fontSizeMin = 28f;
        heading.fontSizeMax = 58f;
        heading.fontSize = 58f;
        MarkChanged(rect);
        MarkChanged(heading);
    }

    private static T FindOne<T>(Scene scene, Func<T, bool> predicate = null) where T : Component
    {
        T[] items = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true))
            .Where(item => predicate == null || predicate(item)).ToArray();
        if (items.Length != 1)
            throw new InvalidOperationException(typeof(T).Name + "を一意に特定できません: " + items.Length);
        return items[0];
    }

    private static T FindOne<T>(GameObject root) where T : Component
    {
        T[] items = root.GetComponentsInChildren<T>(true);
        if (items.Length != 1)
            throw new InvalidOperationException(typeof(T).Name + "を一意に特定できません: " + items.Length);
        return items[0];
    }

    private static T TryReadReference<T>(Component owner, string name) where T : UnityEngine.Object
    {
        var property = new SerializedObject(owner).FindProperty(name);
        return property != null ? property.objectReferenceValue as T : null;
    }

    private static T ReadReference<T>(Component owner, string name) where T : UnityEngine.Object
    {
        T value = TryReadReference<T>(owner, name);
        if (value == null)
            throw new InvalidOperationException(owner.name + "の参照が見つかりません: " + name);
        return value;
    }

    private static void MarkChanged(UnityEngine.Object target)
    {
        EditorUtility.SetDirty(target);
        if (PrefabUtility.IsPartOfPrefabInstance(target))
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }

    private static void SavePrefab(GameObject root, string path)
    {
        PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
        if (!success) throw new InvalidOperationException("Prefabを保存できません: " + path);
    }

    private static void SaveScene(Scene scene)
    {
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("シーンを保存できません: " + scene.path);
    }
}
