using System;
using System.Collections.Generic;
using Pre15.Vfx;
using UnityEditor;
using UnityEngine;

/// <summary>Issue #217 専用。配置設定から既存の扉にレーザーを取り付ける一時ツール。</summary>
internal sealed class LaserGimmickSetup : EditorWindow
{
    private const string SettingsPath = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string LaserPrefabPath = "Assets/_Project/Art/VFX/SciFiLaser/SciFiLaserDevice.prefab";
    private const string MenuPath = "Tools/Issue 217/Apply Laser Gimmicks";
    private const string AdjustMenuPath = "Tools/Issue 217/Adjust Laser Gimmicks";

    private const float DefaultScale = 1.4f;
    private const float DefaultHeight = 4.2f;
    private const float DefaultBeamWidth = 0.5f;
    private const float DefaultImpactDiameter = 1.5f;
    private const float DefaultImpactSurfaceOffset = 0.15f;

    [SerializeField] private float _deviceScale = DefaultScale;
    [SerializeField] private float _deviceHeight = DefaultHeight;
    [SerializeField] private float _beamWidth = DefaultBeamWidth;
    [SerializeField] private float _impactDiameter = DefaultImpactDiameter;
    [SerializeField] private float _impactSurfaceOffset = DefaultImpactSurfaceOffset;

    [MenuItem(MenuPath, true)]
    private static bool ValidateApply() => !EditorApplication.isPlayingOrWillChangePlaymode;

    [MenuItem(MenuPath)]
    private static void Apply()
    {
        int saved = 0;
        int unchanged = 0;
        try
        {
            var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath);
            var laserPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LaserPrefabPath);
            if (settings == null || settings.Entries == null || laserPrefab == null)
                throw new InvalidOperationException("配置設定またはレーザーPrefabが見つかりません。");

            var sourceLaser = laserPrefab.GetComponent<SciFiLaserEffect>();
            if (sourceLaser == null ||
                new SerializedObject(sourceLaser).FindProperty("_emitter").objectReferenceValue == null)
                throw new InvalidOperationException("レーザーPrefabの制御または照射元が未設定です。");

            var paths = GetTargetPaths(settings);

            // 先に全対象を検査し、構成が異なる場合は変更せず終了する。
            foreach (string path in paths)
                ValidatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path), path);

            if (!EditorUtility.DisplayDialog("Issue #217",
                paths.Count + " 個の本番ギミックPrefabにレーザーを適用します。\n" +
                "条件・UI・Colliderは維持します。既に配置したレーザーの位置は変更しません。",
                "Apply", "Cancel")) return;

            foreach (string path in paths)
            {
                if (ApplyToPrefab(path, laserPrefab)) saved++;
                else unchanged++;
            }

            Debug.Log($"[#217] レーザー適用完了: 保存 {saved} / 変更なし {unchanged} / 対象 {paths.Count}");
            EditorUtility.DisplayDialog("Issue #217", $"適用完了: 保存 {saved}、変更なし {unchanged}。\nソロプレイで確認してください。", "OK");
        }
        catch (Exception exception)
        {
            Debug.LogError($"[#217] 適用中止: 保存済み {saved}、変更なし {unchanged}。\n{exception}");
            EditorUtility.DisplayDialog("Issue #217", $"適用を中止しました。保存済み {saved} 件。\n{exception.Message}\nConsoleを確認してください。", "OK");
        }
    }

    [MenuItem(AdjustMenuPath, true)]
    private static bool ValidateAdjust() => ValidateApply();

    [MenuItem(AdjustMenuPath)]
    private static void OpenAdjustWindow()
    {
        var window = GetWindow<LaserGimmickSetup>("Laser Gimmicks");
        window.minSize = new Vector2(460f, 350f);
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("レーザー外観の一括調整", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "配置済みの全ギミックPrefabに同じ調整値を適用します。高さは旧扉のCollider下端から装置の原点までの距離です。条件・UI・Colliderは変更しません。",
            MessageType.Info);

        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            _deviceScale = EditorGUILayout.Slider("装置倍率", _deviceScale, 0.5f, 2.5f);
            _deviceHeight = EditorGUILayout.Slider("設置高さ (m)", _deviceHeight, 3f, 6f);
            _beamWidth = EditorGUILayout.Slider("レーザー幅 (m)", _beamWidth, 0.1f, 1f);
            _impactDiameter = EditorGUILayout.Slider("着弾直径 (m)", _impactDiameter, 0.5f, 3f);
            _impactSurfaceOffset = EditorGUILayout.Slider("着弾面オフセット (m)", _impactSurfaceOffset, 0f, 0.6f);
            EditorGUILayout.HelpBox("着弾面だけを調整する場合は Apply Impact Offset Only を使用してください。", MessageType.Info);

            EditorGUILayout.Space();
            if (GUILayout.Button("Reset to Defaults"))
            {
                _deviceScale = DefaultScale;
                _deviceHeight = DefaultHeight;
                _beamWidth = DefaultBeamWidth;
                _impactDiameter = DefaultImpactDiameter;
                _impactSurfaceOffset = DefaultImpactSurfaceOffset;
            }
            if (GUILayout.Button("Apply to All"))
                ApplyAdjustments(_deviceScale, _deviceHeight, _beamWidth, _impactDiameter, _impactSurfaceOffset, false);
            if (GUILayout.Button("Apply Impact Offset Only"))
                ApplyAdjustments(_deviceScale, _deviceHeight, _beamWidth, _impactDiameter, _impactSurfaceOffset, true);
        }
    }

    private static SortedSet<string> GetTargetPaths(GimmickPlacementSettings settings)
    {
        if (settings == null || settings.Entries == null)
            throw new InvalidOperationException("配置設定が見つかりません。");
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in settings.Entries)
        {
            if (entry == null || entry.Prefab == null)
                throw new InvalidOperationException("配置設定に未設定のギミックがあります。");
            string path = AssetDatabase.GetAssetPath(entry.Prefab);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("ギミックのPrefabパスを取得できません: " + entry.Prefab.name);
            if (!path.StartsWith("Assets/_Project/Prefabs/", StringComparison.Ordinal))
                throw new InvalidOperationException("本番Prefab以外は変更しません: " + path);
            paths.Add(path);
        }
        if (paths.Count == 0)
            throw new InvalidOperationException("適用対象がありません。");
        return paths;
    }

    private static void ApplyAdjustments(float deviceScale, float deviceHeight, float beamWidth, float impactDiameter,
        float impactSurfaceOffset, bool isImpactOffsetOnly)
    {
        if (!ValidateApply()) return;
        int saved = 0;
        int unchanged = 0;
        try
        {
            var settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SettingsPath);
            var paths = GetTargetPaths(settings);
            // 未適用の対象や想定外の構成がある場合は保存前に中止する。
            foreach (string path in paths)
                ValidateAdjustmentTarget(AssetDatabase.LoadAssetAtPath<GameObject>(path), path);

            string details = isImpactOffsetOnly
                ? $"着弾面オフセット {impactSurfaceOffset:F3}m のみ変更します。\n装置の大きさ・位置・照射距離・太さ・着弾直径は維持します。"
                : $"装置倍率 {deviceScale:F2} / 設置高さ {deviceHeight:F2}m\n" +
                  $"レーザー幅 {beamWidth:F2}m / 着弾直径 {impactDiameter:F2}m\n" +
                  $"着弾面オフセット {impactSurfaceOffset:F3}m\n" +
                  "レーザーの長さは床の高さに合わせて再計算します。";
            if (!EditorUtility.DisplayDialog("Issue #217",
                $"{paths.Count} 個の本番ギミックPrefabのレーザーを調整します。\n" + details,
                "Apply", "Cancel")) return;

            foreach (string path in paths)
            {
                if (AdjustToPrefab(path, deviceScale, deviceHeight, beamWidth, impactDiameter,
                        impactSurfaceOffset, isImpactOffsetOnly)) saved++;
                else unchanged++;
            }

            Debug.Log($"[#217] レーザー調整完了: 保存 {saved} / 変更なし {unchanged} / 対象 {paths.Count}");
            EditorUtility.DisplayDialog("Issue #217",
                $"調整完了: 保存 {saved}、変更なし {unchanged}。\nソロプレイで確認してください。", "OK");
        }
        catch (Exception exception)
        {
            Debug.LogError($"[#217] 調整中止: 保存済み {saved}、変更なし {unchanged}。\n{exception}");
            EditorUtility.DisplayDialog("Issue #217",
                $"調整を中止しました。保存済み {saved} 件。\n{exception.Message}\nConsoleを確認してください。", "OK");
        }
    }

    private static SciFiLaserEffect ValidateAdjustmentTarget(GameObject root, string path)
    {
        ValidatePrefab(root, path);
        var laser = root.GetComponentInChildren<SciFiLaserEffect>(true);
        if (laser == null)
            throw new InvalidOperationException("先に Apply Laser Gimmicks を実行してください: " + path);

        var laserObject = new SerializedObject(laser);
        var emitter = laserObject.FindProperty("_emitter").objectReferenceValue as Transform;
        if (emitter == null || !emitter.IsChildOf(laser.transform) ||
            Vector3.Dot(emitter.forward, -root.transform.up) < 0.99f ||
            Quaternion.Angle(laser.transform.localRotation, Quaternion.identity) > 0.01f)
            throw new InvalidOperationException("既存レーザーの照射方向または向きが想定と異なります: " + path);
        return laser;
    }

    private static bool AdjustToPrefab(string path, float deviceScale, float deviceHeight, float beamWidth, float impactDiameter,
        float impactSurfaceOffset, bool isImpactOffsetOnly)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var laser = ValidateAdjustmentTarget(root, path);
            var laserObject = new SerializedObject(laser);
            bool transformChanged = false;

            if (!isImpactOffsetOnly)
            {
                var box = root.GetComponent<BoxCollider>();
                Vector3 scale = root.transform.lossyScale;
                Transform laserTransform = laser.transform;

                // 親の非均一スケールを補正した絶対倍率。再適用しても大きさは累積しない。
                Vector3 targetScale = new Vector3(deviceScale / scale.x, deviceScale / scale.y, deviceScale / scale.z);
                Vector3 targetPosition = laserTransform.localPosition;
                targetPosition.y = box.center.y - box.size.y * 0.5f + deviceHeight / scale.y;
                transformChanged = laserTransform.localScale != targetScale ||
                    laserTransform.localPosition != targetPosition;
                if (transformChanged)
                {
                    laserTransform.localScale = targetScale;
                    laserTransform.localPosition = targetPosition;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(laserTransform);
                }

                // 実際の照射元から旧扉下端の面までの距離を求める。
                var emitter = laserObject.FindProperty("_emitter").objectReferenceValue as Transform;
                Vector3 bottom = root.transform.TransformPoint(box.center - Vector3.up * (box.size.y * 0.5f));
                float downward = Vector3.Dot(emitter.forward, -root.transform.up);
                float length = Vector3.Dot(emitter.position - bottom, root.transform.up) / downward;
                if (length <= 0f)
                    throw new InvalidOperationException("照射元が床より低くなっています: " + path);

                laserObject.FindProperty("_beamLength").floatValue = length + 0.1f;
                laserObject.FindProperty("_beamWidth").floatValue = beamWidth;
                laserObject.FindProperty("_impactDiameter").floatValue = impactDiameter;
            }

            laserObject.FindProperty("_impactSurfaceOffset").floatValue = impactSurfaceOffset;
            bool visualChanged = laserObject.ApplyModifiedPropertiesWithoutUndo();
            if (visualChanged) PrefabUtility.RecordPrefabInstancePropertyModifications(laser);
            if (!transformChanged && !visualChanged) return false;

            PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
            if (!success) throw new InvalidOperationException("Prefabを保存できません: " + path);
            Debug.Log("[#217] 調整: " + path);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void ValidatePrefab(GameObject root, string path)
    {
        if (root == null) throw new InvalidOperationException("Prefabが見つかりません: " + path);
        var effect = root.GetComponent<DoorGimmickEffect>();
        var box = root.GetComponent<BoxCollider>();
        var renderer = root.GetComponent<MeshRenderer>();
        if (root.GetComponent<Gimmick>() == null || effect == null || box == null || renderer == null)
            throw new InvalidOperationException("既存の扉構成と異なります: " + path);

        var effectObject = new SerializedObject(effect);
        var door = effectObject.FindProperty("_door").objectReferenceValue;
        var doorRenderer = effectObject.FindProperty("_doorRenderer").objectReferenceValue;
        if ((door != null && door != root.transform) || (doorRenderer != null && doorRenderer != renderer))
            throw new InvalidOperationException("扉の参照がルートと異なります: " + path);

        Vector3 scale = root.transform.lossyScale;
        if (scale.x <= 0f || scale.y <= 0f || scale.z <= 0f || box.size.y <= 0f)
            throw new InvalidOperationException("扉のスケールまたは高さが不正です: " + path);

        var lasers = root.GetComponentsInChildren<SciFiLaserEffect>(true);
        var configured = effectObject.FindProperty("_laser").objectReferenceValue;
        // 未適用、または前回このツールで参照を設定した1台だけを扱う。
        if (lasers.Length > 1 ||
            (lasers.Length == 0 && configured != null) ||
            (lasers.Length == 1 && (configured != lasers[0] || lasers[0].transform.parent != root.transform)))
            throw new InvalidOperationException("既存レーザーの構成を確認してください: " + path);
    }

    private static bool ApplyToPrefab(string path, GameObject laserPrefab)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            ValidatePrefab(root, path);
            var effect = root.GetComponent<DoorGimmickEffect>();
            var renderer = root.GetComponent<MeshRenderer>();
            var laser = root.GetComponentInChildren<SciFiLaserEffect>(true);
            bool changed = false;

            if (laser == null)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(laserPrefab, root.transform);
                if (instance == null) throw new InvalidOperationException("レーザーを配置できません: " + path);
                laser = instance.GetComponent<SciFiLaserEffect>();
                ConfigureLaser(root, laser);
                changed = true;
            }

            // ルートのColliderは維持し、照射判定だけから除外する。
            var laserObject = new SerializedObject(laser);
            laserObject.FindProperty("_ignoredColliderRoot").objectReferenceValue = root.transform;
            laserObject.FindProperty("_state").enumValueIndex = (int)SciFiLaserEffect.LaserState.Danger;
            changed |= laserObject.ApplyModifiedPropertiesWithoutUndo();

            // 古い扉メッシュだけを隠す。子の条件表示やルートのColliderには触れない。
            if (renderer.enabled)
            {
                renderer.enabled = false;
                changed = true;
            }

            var effectObject = new SerializedObject(effect);
            effectObject.FindProperty("_laser").objectReferenceValue = laser;
            changed |= effectObject.ApplyModifiedPropertiesWithoutUndo();

            if (!changed) return false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(laser);
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
            if (!success) throw new InvalidOperationException("Prefabを保存できません: " + path);
            Debug.Log("[#217] 適用: " + path);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void ConfigureLaser(GameObject root, SciFiLaserEffect laser)
    {
        var box = root.GetComponent<BoxCollider>();
        Vector3 scale = root.transform.lossyScale;
        Transform laserTransform = laser.transform;
        // 旧扉の上端を基準にし、親の非均一スケールによる筐体の変形を打ち消す。
        laserTransform.localPosition = box.center + Vector3.up * (box.size.y * 0.5f);
        laserTransform.localRotation = Quaternion.identity;
        laserTransform.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);

        var laserObject = new SerializedObject(laser);
        var emitter = laserObject.FindProperty("_emitter").objectReferenceValue as Transform;
        if (emitter == null) throw new InvalidOperationException("照射元が未設定です。");
        Vector3 bottom = root.transform.TransformPoint(box.center - Vector3.up * (box.size.y * 0.5f));
        float length = Vector3.Dot(emitter.position - bottom, root.transform.up);
        // 旧扉の下端まで照射し、床の当たり判定を拾う余裕を少し持たせる。
        laserObject.FindProperty("_beamLength").floatValue = Mathf.Max(0.05f, length + 0.1f);
        laserObject.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(laserTransform);
    }
}
