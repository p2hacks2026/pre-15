using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ShaderTest
{
    internal static class ToonSelectiveApplyMenu
    {
        private const string SandboxFolder = "Assets/_Sandbox/ShaderTest";
        private const string SourceScenePath = SandboxFolder + "/ShaderTest.unity";
        private const string MenuRoot = "Assets/ShaderTest/";
        private const string AdditionalMenu = MenuRoot + "推奨箇所と選択した材質にトゥーンを適用";
        private const string StageModelPath = "Assets/_Project/Art/Models/EscapeStage_Map.fbx";
        private const string ProjectMaterialsFolder = "Assets/_Project/Art/Materials/";

        private enum ToonStyle
        {
            Environment,
            Runner,
            Chaser,
            ChaserMud,
        }

        [MenuItem(MenuRoot + "推奨箇所にトゥーンを適用")]
        private static void ApplyRecommendedMaterials()
        {
            BuildPreview(Array.Empty<Material>());
        }

        [MenuItem(AdditionalMenu, true)]
        private static bool CanApplySelectedMaterials()
        {
            return Selection.objects.OfType<Material>().Any(AssetDatabase.Contains);
        }

        [MenuItem(AdditionalMenu)]
        private static void ApplyRecommendedAndSelectedMaterials()
        {
            BuildPreview(Selection.objects.OfType<Material>().Where(AssetDatabase.Contains));
        }

        private static void BuildPreview(IEnumerable<Material> selection)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("トゥーンの検証シーンは再生を停止してから作成してください。");
                return;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScenePath) == null ||
                SceneManager.GetSceneByPath(SourceScenePath).isDirty)
            {
                Debug.LogWarning($"先に元の検証シーンを保存してください。{SourceScenePath}");
                return;
            }

            var selected = new HashSet<Material>();
            foreach (Material material in selection)
            {
                string reason = IsTankLiquid(material) ? "培養液の表示を維持する材質です。" :
                    ToonMaterialCopyMenu.GetSkipReason(material);
                if (reason == null)
                    selected.Add(material);
                else
                    Debug.LogWarning($"{material.name} は追加対象から外しました。{reason}", material);
            }

            string outputFolder = null;
            Scene preview = default;
            try
            {
                outputFolder = CreateFolder(SandboxFolder, "ToonPreview");
                string materialFolder = CreateFolder(outputFolder, "Materials");
                string scenePath = outputFolder + "/ShaderTest_Toon.unity";
                if (!AssetDatabase.CopyAsset(SourceScenePath, scenePath))
                    throw new InvalidOperationException("比較用シーンを複製できませんでした。");

                var copies = new Dictionary<(Material, ToonStyle), Material>();
                Material GetCopy(Material source, ToonStyle style)
                {
                    var key = (source, style);
                    if (copies.TryGetValue(key, out Material existing))
                        return existing;

                    ToonMaterialCopyMenu.TryCreateToonCopy(source, out Material copy, materialFolder);
                    copies.Add(key, copy);
                    if (copy != null)
                        ApplyStyle(copy, style);
                    return copy;
                }

                preview = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                ApplyRunners(preview, outputFolder, selected, GetCopy);
                ApplyStages(preview, outputFolder, selected, GetCopy);
                ApplyGimmicks(preview, outputFolder, selected, GetCopy);

                foreach (ChaserMonster chaser in GetSceneComponents<ChaserMonster>(preview))
                {
                    var replacements = FindReplacements(GetRenderers(chaser.gameObject), IsChaserMaterial, source =>
                        GetCopy(source, source.name == "M_Enemy_VesperMud_01" ? ToonStyle.Chaser : ToonStyle.ChaserMud));
                    ReplaceMaterials(chaser.gameObject, replacements);
                }

                if (selected.Count > 0)
                {
                    foreach (GameObject root in preview.GetRootGameObjects())
                    {
                        var replacements = FindReplacements(GetRenderers(root), selected.Contains,
                            source => GetCopy(source, ToonStyle.Environment));
                        ReplaceMaterials(root, replacements);
                    }

                    foreach (Material material in selected)
                    {
                        if (!copies.Any(pair => pair.Key.Item1 == material && pair.Value != null))
                            Debug.LogWarning($"{material.name} を使う対象 Renderer は検証シーン内にありません。", material);
                    }
                }

                int materialCount = copies.Values.Count(material => material != null);
                if (materialCount == 0)
                    throw new InvalidOperationException("適用できるマテリアルが見つかりませんでした。");
                if (!EditorSceneManager.SaveScene(preview))
                    throw new InvalidOperationException("適用後のシーンを保存できませんでした。");

                SceneAsset result = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
                Debug.Log($"トゥーン検証シーンを作成しました。マテリアル {materialCount} 件。{scenePath}", result);
                EditorGUIUtility.PingObject(result);
            }
            catch (Exception exception)
            {
                Debug.LogError($"トゥーンの一括適用が完了しませんでした。生成先: {outputFolder}\n{exception}");
            }
            finally
            {
                if (preview.IsValid() && preview.isLoaded)
                    EditorSceneManager.CloseScene(preview, true);
            }
        }

        private static void ApplyRunners(Scene scene, string folder, HashSet<Material> selected,
            Func<Material, ToonStyle, Material> getCopy)
        {
            var prefabs = new Dictionary<RunnerMember, RunnerMember>();
            foreach (RunnerNetworkSync network in GetSceneComponents<RunnerNetworkSync>(scene))
            {
                var networkData = new SerializedObject(network);
                SerializedProperty prefabProperty = networkData.FindProperty("_runnerPrefab");
                if (prefabProperty.objectReferenceValue is not RunnerMember source)
                    continue;

                if (!prefabs.TryGetValue(source, out RunnerMember copy))
                {
                    RunnerIdentity identity = source.GetComponent<RunnerIdentity>();
                    var colorMaterials = identity != null
                        ? new HashSet<Material>(ReferenceArray<Material>(new SerializedObject(identity).FindProperty("_colorMaterials")))
                        : new HashSet<Material>();
                    var replacements = FindReplacements(GetRenderers(source.gameObject),
                        material => colorMaterials.Contains(material) || selected.Contains(material),
                        material => getCopy(material, ToonStyle.Runner));

                    if (replacements.Count > 0)
                    {
                        GameObject prefab = CopyPrefab(source.gameObject, folder, root =>
                        {
                            ReplaceMaterials(root, replacements);
                            RunnerIdentity copiedIdentity = root.GetComponent<RunnerIdentity>();
                            if (copiedIdentity != null)
                            {
                                // 担当色の判定は Renderer スロットと同じマテリアル参照を使う。
                                var identityData = new SerializedObject(copiedIdentity);
                                ReplaceReferences(identityData.FindProperty("_colorMaterials"), replacements);
                                identityData.ApplyModifiedPropertiesWithoutUndo();
                            }
                        });
                        copy = prefab.GetComponent<RunnerMember>();
                    }

                    prefabs.Add(source, copy);
                }

                if (copy != null)
                {
                    prefabProperty.objectReferenceValue = copy;
                    networkData.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }

        private static void ApplyStages(Scene scene, string folder, HashSet<Material> selected,
            Func<Material, ToonStyle, Material> getCopy)
        {
            var prefabs = new Dictionary<GameObject, GameObject>();
            foreach (StageGenerator stage in GetSceneComponents<StageGenerator>(scene))
            {
                var stageData = new SerializedObject(stage);
                SerializedProperty sequence = stageData.FindProperty("_sequence");
                foreach (GameObject source in ReferenceArray<GameObject>(sequence).Distinct())
                {
                    if (prefabs.ContainsKey(source))
                        continue;

                    var replacements = FindReplacements(GetRenderers(source),
                        material => IsCorridorMaterial(material) || selected.Contains(material),
                        material => getCopy(material, ToonStyle.Environment));
                    GameObject copy = replacements.Count > 0
                        ? CopyPrefab(source, folder, root => ReplaceMaterials(root, replacements)) : null;
                    prefabs.Add(source, copy);
                }

                ReplaceReferences(sequence, prefabs);
                stageData.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void ApplyGimmicks(Scene scene, string folder, HashSet<Material> selected,
            Func<Material, ToonStyle, Material> getCopy)
        {
            var prefabs = new Dictionary<(Gimmick, bool), Gimmick>();
            var settingsCopies = new Dictionary<GimmickPlacementSettings, GimmickPlacementSettings>();
            foreach (GimmickSpawner spawner in GetSceneComponents<GimmickSpawner>(scene))
            {
                var spawnerData = new SerializedObject(spawner);
                SerializedProperty settingsProperty = spawnerData.FindProperty("_settings");
                if (settingsProperty.objectReferenceValue is not GimmickPlacementSettings settings)
                    continue;

                if (!settingsCopies.TryGetValue(settings, out GimmickPlacementSettings copy))
                {
                    var entryReplacements = new Dictionary<int, Gimmick>();
                    for (int index = 0; index < settings.Entries.Count; index++)
                    {
                        GimmickSpawnEntry entry = settings.Entries[index];
                        if (entry?.Prefab == null)
                            continue;

                        var key = (entry.Prefab, entry.Name == "Door_Color");
                        if (!prefabs.TryGetValue(key, out Gimmick replacement))
                        {
                            replacement = CopyGimmickMaterials(key.Item1, key.Item2, folder, selected, getCopy);
                            prefabs.Add(key, replacement);
                        }

                        if (replacement != null)
                            entryReplacements.Add(index, replacement);
                    }

                    if (entryReplacements.Count > 0)
                    {
                        string path = CopyAsset(settings, folder);
                        copy = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(path);
                        var copyData = new SerializedObject(copy);
                        SerializedProperty entries = copyData.FindProperty("_entries");
                        foreach (var pair in entryReplacements)
                            entries.GetArrayElementAtIndex(pair.Key).FindPropertyRelative("_prefab").objectReferenceValue = pair.Value;
                        copyData.ApplyModifiedPropertiesWithoutUndo();
                        AssetDatabase.SaveAssetIfDirty(copy);
                    }

                    settingsCopies.Add(settings, copy);
                }

                if (copy != null)
                {
                    settingsProperty.objectReferenceValue = copy;
                    spawnerData.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }

        private static Gimmick CopyGimmickMaterials(Gimmick source, bool isColorDoor, string folder,
            HashSet<Material> selected, Func<Material, ToonStyle, Material> getCopy)
        {
            var additional = FindReplacements(GetRenderers(source.gameObject), selected.Contains,
                material => getCopy(material, ToonStyle.Environment));
            Renderer door = isColorDoor ? source.GetComponent<MeshRenderer>() : null;
            var doorReplacements = FindReplacements(door != null ? new[] { door } : Array.Empty<Renderer>(),
                material => true, material => getCopy(material, ToonStyle.Environment));
            if (additional.Count == 0 && doorReplacements.Count == 0)
                return null;

            GameObject prefab = CopyPrefab(source.gameObject, folder, root =>
            {
                if (doorReplacements.Count > 0 && root.TryGetComponent(out MeshRenderer doorRenderer))
                    ReplaceRendererMaterials(doorRenderer, doorReplacements);
                ReplaceMaterials(root, additional);
            });
            return prefab.GetComponent<Gimmick>();
        }

        private static IEnumerable<Renderer> GetRenderers(GameObject root)
        {
            return root.GetComponentsInChildren<Renderer>(true).Where(renderer =>
                (renderer is MeshRenderer || renderer is SkinnedMeshRenderer) &&
                renderer.GetComponentInParent<Canvas>(true) == null);
        }

        private static Dictionary<Material, Material> FindReplacements(IEnumerable<Renderer> renderers,
            Func<Material, bool> include, Func<Material, Material> getCopy)
        {
            var replacements = new Dictionary<Material, Material>();
            foreach (Material source in renderers.SelectMany(renderer => renderer.sharedMaterials).Distinct())
            {
                if (source != null && include(source))
                {
                    Material copy = getCopy(source);
                    if (copy != null)
                        replacements.Add(source, copy);
                }
            }

            return replacements;
        }

        private static int ReplaceMaterials(GameObject root, IReadOnlyDictionary<Material, Material> replacements)
        {
            return replacements.Count == 0 ? 0 : GetRenderers(root).Sum(renderer => ReplaceRendererMaterials(renderer, replacements));
        }

        private static int ReplaceRendererMaterials(Renderer renderer, IReadOnlyDictionary<Material, Material> replacements)
        {
            Material[] materials = renderer.sharedMaterials;
            int count = 0;
            for (int index = 0; index < materials.Length; index++)
            {
                Material source = materials[index];
                if (source != null && replacements.TryGetValue(source, out Material copy))
                {
                    materials[index] = copy;
                    count++;
                }
            }

            if (count > 0)
            {
                renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                EditorUtility.SetDirty(renderer);
            }

            return count;
        }

        private static IEnumerable<T> GetSceneComponents<T>(Scene scene) where T : Component
        {
            return scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true));
        }

        private static IEnumerable<T> ReferenceArray<T>(SerializedProperty array) where T : UnityEngine.Object
        {
            for (int index = 0; index < array.arraySize; index++)
            {
                if (array.GetArrayElementAtIndex(index).objectReferenceValue is T value)
                    yield return value;
            }
        }

        private static void ReplaceReferences<T>(SerializedProperty array, IReadOnlyDictionary<T, T> replacements)
            where T : UnityEngine.Object
        {
            for (int index = 0; index < array.arraySize; index++)
            {
                SerializedProperty element = array.GetArrayElementAtIndex(index);
                if (element.objectReferenceValue is T value && replacements.TryGetValue(value, out T copy) && copy != null)
                    element.objectReferenceValue = copy;
            }
        }

        private static string CreateFolder(string parent, string name)
        {
            string path = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(parent, name));
            if (!AssetDatabase.IsValidFolder(path))
                throw new IOException($"保存先のフォルダを作成できませんでした。{parent}/{name}");
            return path;
        }

        private static string CopyAsset(UnityEngine.Object source, string folder)
        {
            string sourcePath = AssetDatabase.GetAssetPath(source);
            string name = Path.GetFileNameWithoutExtension(sourcePath);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}_Toon{Path.GetExtension(sourcePath)}");
            if (!AssetDatabase.CopyAsset(sourcePath, path))
                throw new IOException($"検証用の複製を作成できませんでした。{sourcePath}");
            return path;
        }

        private static GameObject CopyPrefab(GameObject source, string folder, Action<GameObject> apply)
        {
            string path = CopyAsset(source, folder);
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                apply(contents);
                PrefabUtility.SaveAsPrefabAsset(contents, path, out bool saved);
                if (!saved)
                    throw new IOException($"検証用 Prefab を保存できませんでした。{path}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }

            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        private static bool IsCorridorMaterial(Material material)
        {
            return (material.name == "tripo_mat_11ab337d" || material.name == "tripo_mat_3c7206a6.001") &&
                IsStageMaterial(material);
        }

        private static bool IsTankLiquid(Material material)
        {
            return (material.name == "tripo_mat_1f23d354" || material.name == "tripo_mat_950adee8") &&
                IsStageMaterial(material);
        }

        private static bool IsStageMaterial(Material material)
        {
            string path = AssetDatabase.GetAssetPath(material);
            return path == StageModelPath || path == ProjectMaterialsFolder + material.name + ".mat";
        }

        private static bool IsChaserMaterial(Material material)
        {
            return (material.name == "M_Enemy_VesperMud_01" || material.name == "M_Enemy_GroundedMud_01" ||
                material.name == "M_Enemy_WetMud_01") && AssetDatabase.GetAssetPath(material) == ProjectMaterialsFolder + material.name + ".mat";
        }

        private static void ApplyStyle(Material material, ToonStyle style)
        {
            var settings = style switch
            {
                ToonStyle.Runner => (Texture: 1f, Rim: .12f, Width: .8f, Outline: .75f, Highlight: .08f),
                ToonStyle.Chaser => (Texture: .9f, Rim: .16f, Width: 1.1f, Outline: .85f, Highlight: .12f),
                ToonStyle.ChaserMud => (Texture: .9f, Rim: 0f, Width: 0f, Outline: 0f, Highlight: .10f),
                _ => (Texture: .8f, Rim: 0f, Width: 0f, Outline: 0f, Highlight: .10f),
            };
            material.SetFloat("_TextureInfluence", settings.Texture);
            material.SetFloat("_RimStrength", settings.Rim);
            material.SetFloat("_OutlineWidth", settings.Width);
            material.SetFloat("_OutlineStrength", settings.Outline);
            material.SetFloat("_HighlightStrength", settings.Highlight);
            material.SetFloat("_BumpScale", material.GetFloat("_BumpScale") * .5f);
            new ToonLitShaderGUI().ValidateMaterial(material);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
        }
    }
}
