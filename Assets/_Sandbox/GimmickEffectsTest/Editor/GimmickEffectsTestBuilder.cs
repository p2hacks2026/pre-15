using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>本番の複製と仮演出の検証用設定。人がToolsから実行する。</summary>
public static class GimmickEffectsTestBuilder
{
    private const string Root = "Assets/_Sandbox/GimmickEffectsTest";
    private const string ScenePath = Root + "/GimmickEffectsTest.unity";
    private const string SourcePath = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string MaterialPath = Root + "/M_VFX_Test_URP.mat";
    private const string ParticleShaderName = "Universal Render Pipeline/Particles/Unlit";

    [MenuItem("Tools/Gimmick Effects Test/Create Scene")]
    public static void CreateScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
        {
            Debug.LogWarning("[演出検証] 既存の検証シーンを上書きしません: " + ScenePath);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return;
        }

        Material material = GetOrCreateParticleMaterial();
        if (material == null) return;

        Scene source = EditorSceneManager.OpenScene(SourcePath, OpenSceneMode.Single);
        if (!EditorSceneManager.SaveScene(source, ScenePath, true)) return;
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var network = Find<RunnerNetworkSync>(scene).SingleOrDefault();
        if (network == null) { Debug.LogError("[演出検証] 通信管理が見つかりません"); return; }
        var net = new SerializedObject(network);
        net.FindProperty("_soloMode").boolValue = true;
        net.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(network);

        var cues = new[] { "_onWaiting", "_onProgressChanged", "_onConditionCompleted", "_onResolved", "_onReset" };
        var colors = new[] { Color.yellow, Color.cyan, Color.magenta, Color.green, Color.white };
        var prefabs = new GameObject[cues.Length];
        var clips = new AudioClip[cues.Length];
        for (int i = 0; i < cues.Length; i++)
        {
            prefabs[i] = MakeEffect(i, colors[i], material);
            clips[i] = MakeTone(i);
        }
        foreach (Gimmick gimmick in Find<Gimmick>(scene)) Configure(gimmick, cues, prefabs, clips);
        foreach (GimmickSpawner spawner in Find<GimmickSpawner>(scene))
        {
            var serialized = new SerializedObject(spawner);
            var property = serialized.FindProperty("_settings");
            var original = property.objectReferenceValue as GimmickPlacementSettings;
            if (original == null) continue;
            var copy = Object.Instantiate(original);
            AssetDatabase.CreateAsset(copy, AssetDatabase.GenerateUniqueAssetPath(Root + "/PlacementSettings.asset"));
            var settings = new SerializedObject(copy);
            var entries = settings.FindProperty("_entries");
            for (int i = 0; i < entries.arraySize; i++)
            {
                var reference = entries.GetArrayElementAtIndex(i).FindPropertyRelative("_prefab");
                var prefab = reference.objectReferenceValue as Gimmick;
                if (prefab == null) continue;
                string originalPath = AssetDatabase.GetAssetPath(prefab);
                var contents = PrefabUtility.LoadPrefabContents(originalPath);
                try
                {
                    var gimmick = contents.GetComponentInChildren<Gimmick>(true);
                    if (gimmick == null) continue;
                    Configure(gimmick, cues, prefabs, clips);
                    string path = AssetDatabase.GenerateUniqueAssetPath(Root + "/Gimmick_" + i + ".prefab");
                    var saved = PrefabUtility.SaveAsPrefabAsset(contents, path);
                    if (saved != null) reference.objectReferenceValue = saved.GetComponentInChildren<Gimmick>(true);
                }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
            }
            settings.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(copy);
            property.objectReferenceValue = copy;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(spawner);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[演出検証] 作成完了。Tools > Solo Play Test > Debug Window で操作できます。");
    }

    private static T[] Find<T>(Scene scene) where T : Component => scene.GetRootGameObjects()
        .SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

    private static void Configure(Gimmick gimmick, string[] cues, GameObject[] prefabs, AudioClip[] clips)
    {
        var effect = gimmick.GetComponent<GimmickPresentationEffect>();
        if (effect == null) effect = Undo.AddComponent<GimmickPresentationEffect>(gimmick.gameObject);
        var serialized = new SerializedObject(effect);
        for (int i = 0; i < cues.Length; i++)
        {
            var cue = serialized.FindProperty(cues[i]);
            cue.FindPropertyRelative("_effectPrefab").objectReferenceValue = prefabs[i];
            cue.FindPropertyRelative("_soundClip").objectReferenceValue = clips[i];
            cue.FindPropertyRelative("_volume").floatValue = 0.35f;
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(effect);
        EditorUtility.SetDirty(effect);
    }

    [MenuItem("Tools/Gimmick Effects Test/Repair Particle Materials")]
    public static void RepairParticleMaterials()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        Material material = GetOrCreateParticleMaterial();
        if (material == null) return;

        int count = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            // このツールが検証フォルダ直下に生成した演出Prefabだけを修正する。
            if (!string.Equals(Path.GetDirectoryName(path)?.Replace('\\', '/'), Root, System.StringComparison.Ordinal) ||
                !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(path), @"^VFX_Test_[0-4]( [0-9]+)?$")) continue;

            GameObject prefab = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var renderers = prefab.GetComponentsInChildren<ParticleSystemRenderer>(true);
                if (prefab.GetComponent<EffectLifetime>() == null || renderers.Length == 0) continue;
                foreach (var renderer in renderers) renderer.sharedMaterial = material;
                PrefabUtility.SaveAsPrefabAsset(prefab, path, out bool success);
                if (success) count++;
                else Debug.LogError("[演出検証] パーティクルPrefabを保存できません: " + path);
            }
            finally { PrefabUtility.UnloadPrefabContents(prefab); }
        }

        AssetDatabase.SaveAssets();
        if (count == 0) Debug.LogWarning("[演出検証] 修正できる検証用パーティクルPrefabがありません");
        else Debug.Log("[演出検証] パーティクルのマテリアル修正完了: " + count + "件");
    }

    private static Material GetOrCreateParticleMaterial()
    {
        Shader shader = Shader.Find(ParticleShaderName);
        if (shader == null || !shader.isSupported)
        {
            Debug.LogError("[演出検証] URP用パーティクルシェーダーを利用できません: " + ParticleShaderName);
            return null;
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material != null)
        {
            if (material.shader != shader)
            {
                Debug.LogError("[演出検証] 既存の検証用マテリアルのシェーダーが異なります: " + MaterialPath);
                return null;
            }
            return material;
        }
        if (AssetDatabase.LoadMainAssetAtPath(MaterialPath) != null)
        {
            Debug.LogError("[演出検証] 検証用マテリアルの保存先が使用されています: " + MaterialPath);
            return null;
        }

        // 白色を基準にし、ParticleSystemのStart Colorで状態ごとの色を出す。
        material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        AssetDatabase.CreateAsset(material, MaterialPath);
        return material;
    }

    private static GameObject MakeEffect(int index, Color color, Material material)
    {
        var go = new GameObject("VFX_Test_" + index);
        var particle = go.AddComponent<ParticleSystem>();
        go.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
        var main = particle.main;
        main.loop = false;
        main.duration = 0.25f;
        main.startLifetime = 0.6f;
        main.startSpeed = 2f;
        main.startSize = 0.22f;
        main.startColor = color;
        main.playOnAwake = true;
        var emission = particle.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)30) });
        go.AddComponent<EffectLifetime>();
        string path = AssetDatabase.GenerateUniqueAssetPath(Root + "/VFX_Test_" + index + ".prefab");
        var saved = PrefabUtility.SaveAsPrefabAsset(go, path);
        Object.DestroyImmediate(go);
        return saved;
    }

    private static AudioClip MakeTone(int index)
    {
        const int rate = 22050;
        const int length = 4410;
        string path = AssetDatabase.GenerateUniqueAssetPath(Root + "/SE_Test_" + index + ".wav");
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write(new byte[] { 82, 73, 70, 70 }); writer.Write(36 + length * 2);
            writer.Write(new byte[] { 87, 65, 86, 69, 102, 109, 116, 32 });
            writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
            writer.Write(new byte[] { 100, 97, 116, 97 }); writer.Write(length * 2);
            for (int n = 0; n < length; n++)
            {
                float envelope = 1f - n / (float)length;
                writer.Write((short)(Mathf.Sin(2f * Mathf.PI * (330 + index * 110) * n / rate) * envelope * 8000));
            }
        }
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
    }
}
