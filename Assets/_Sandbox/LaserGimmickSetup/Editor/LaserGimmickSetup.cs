using System;
using System.Collections.Generic;
using Pre15.Vfx;
using UnityEditor;
using UnityEngine;

/// <summary>Issue #217 専用。配置設定から既存の扉にレーザーを取り付ける一時ツール。</summary>
internal static class LaserGimmickSetup
{
    private const string SettingsPath = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string LaserPrefabPath = "Assets/_Project/Art/VFX/SciFiLaser/SciFiLaserDevice.prefab";
    private const string MenuPath = "Tools/Issue 217/Apply Laser Gimmicks";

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
