using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

internal static class DoorSecurityTextureSetup
{
    private const string MenuPath = "Tools/Tripo/テクスチャを設定";
    private const string ShaderName = "Universal Render Pipeline/Lit";
    private const string BaseMap = "_BaseMap";
    private const int MaxTextureSize = 1024;

    private static readonly Regex PartName = new Regex(@"^tripo_part_(?<number>[0-9]+)$");
    private static readonly Regex BaseColorName = new Regex(
        @"^(?:(?<prefix>.+)_)?tripo_part_(?<number>[0-9]+)_basecolor\.jpg$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [MenuItem(MenuPath, true)]
    private static bool CanRun() => TryGetSelectedModelPath(out _);

    [MenuItem(MenuPath)]
    private static void Run()
    {
        try
        {
            if (!TryGetSelectedModelPath(out string modelPath)) return;

            if (!TryBuildPlan(modelPath, out List<PartAssignment> assignments, out string error))
            {
                Debug.LogError($"[Tripo] 処理を中止しました。{error}");
                return;
            }

            string modelFolder = GetFolder(modelPath);
            string materialsFolder = modelFolder + "/Materials";
            EnsureFolder(modelFolder, "Materials");

            foreach (PartAssignment part in assignments)
            {
                string folder = GetFolder(part.MaterialPath);
                if (folder != materialsFolder) EnsureFolder(materialsFolder, Path.GetFileName(folder));
            }

            foreach (PartAssignment part in assignments)
            {
                ApplyTextureSettings((TextureImporter)AssetImporter.GetAtPath(part.TexturePath));
            }

            Shader shader = Shader.Find(ShaderName);
            var materials = new Dictionary<int, Material>(assignments.Count);
            foreach (PartAssignment part in assignments)
            {
                materials.Add(part.Number, GetOrCreateMaterial(part, shader));
            }

            ApplyMaterialRemaps((ModelImporter)AssetImporter.GetAtPath(modelPath), assignments, materials);
            Debug.Log($"[Tripo] {Path.GetFileName(modelPath)} のBaseColorを{assignments.Count}件確認しました。最大1024pxです。");
        }
        catch (Exception exception)
        {
            Debug.LogError($"[Tripo] 処理中に停止しました。原因を解消後、同じメニューで再実行できます。\n{exception}");
        }
    }

    private static bool TryGetSelectedModelPath(out string modelPath)
    {
        modelPath = Selection.objects.Length == 1 ? AssetDatabase.GetAssetPath(Selection.activeObject) : string.Empty;
        return !string.IsNullOrEmpty(modelPath) && modelPath.StartsWith("Assets/", StringComparison.Ordinal) &&
               modelPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) &&
               Selection.activeObject == AssetDatabase.LoadMainAssetAtPath(modelPath);
    }

    private static bool TryBuildPlan(string modelPath, out List<PartAssignment> assignments, out string error)
    {
        assignments = new List<PartAssignment>();
        error = string.Empty;
        string textureFolder = Path.ChangeExtension(modelPath, ".fbm");
        if (!(AssetImporter.GetAtPath(modelPath) is ModelImporter importer) ||
            !AssetDatabase.IsValidFolder(textureFolder))
        {
            error = $"選択したFBXと同名のテクスチャフォルダが必要です。{textureFolder}";
            return false;
        }

        Shader shader = Shader.Find(ShaderName);
        if (shader == null || shader.FindPropertyIndex(BaseMap) < 0)
        {
            error = $"{ShaderName} のBase Mapを使用できません。";
            return false;
        }

        string materialsFolder = GetFolder(modelPath) + "/Materials";
        string materialFolder = $"{materialsFolder}/Tripo_{AssetDatabase.AssetPathToGUID(modelPath)}";
        if (File.Exists(materialsFolder) || File.Exists(materialFolder))
        {
            error = $"マテリアルの保存先と同名のファイルがあります。{materialFolder}";
            return false;
        }

        var textures = new Dictionary<int, string>();
        foreach (string path in Directory.GetFiles(textureFolder, "*.jpg"))
        {
            string texturePath = path.Replace('\\', '/');
            string name = Path.GetFileName(texturePath);
            if (!name.EndsWith("_basecolor.jpg", StringComparison.OrdinalIgnoreCase)) continue;

            if (!TryGetPartNumber(BaseColorName.Match(name), out int number) ||
                !textures.TryAdd(number, texturePath) ||
                !(AssetImporter.GetAtPath(texturePath) is TextureImporter) ||
                AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath) == null)
            {
                error = $"BaseColorの番号またはインポート状態を確認してください。{texturePath}";
                return false;
            }
        }

        Dictionary<int, Renderer> renderers = FindPartRenderers(modelPath);
        if (textures.Count == 0 || renderers.Count == 0)
        {
            error = $"tripo_part_番号のパーツ、または対応するBaseColor画像を確認できません。パーツ {renderers.Count}件、BaseColor {textures.Count}件。";
            return false;
        }

        var remaps = importer.GetExternalObjectMap();
        var sources = new HashSet<AssetImporter.SourceAssetIdentifier>();
        foreach (int number in renderers.Keys)
        {
            string partName = $"tripo_part_{number}";
            if (!textures.TryGetValue(number, out string texturePath))
            {
                error = $"{partName} に対応するBaseColorがありません。{textureFolder}";
                return false;
            }

            string materialPath = $"{materialFolder}/M_Tripo_Part_{number:D2}.mat";
            string previousPath = GetPreviousMaterialPath(materialsFolder, texturePath, number);
            if (AssetDatabase.LoadMainAssetAtPath(materialPath) == null && !File.Exists(materialPath) &&
                !string.IsNullOrEmpty(previousPath) &&
                AssetDatabase.LoadAssetAtPath<Material>(previousPath) is Material previous &&
                previous.shader == shader && AssetDatabase.GetAssetPath(previous.GetTexture(BaseMap)) == texturePath)
            {
                materialPath = previousPath;
            }

            Material[] slots = renderers[number].sharedMaterials;
            if (slots.Length != 1 || slots[0] == null ||
                !TryGetSourceMaterial(slots[0], modelPath, materialPath, remaps, out var source) ||
                !sources.Add(source))
            {
                error = $"{partName} の元マテリアルまたは既存の割り当てを確認してください。";
                return false;
            }

            Material existing = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (existing != null
                    ? existing.shader != shader ||
                      AssetDatabase.GetAssetPath(existing.GetTexture(BaseMap)) != texturePath
                    : File.Exists(materialPath) || AssetDatabase.LoadMainAssetAtPath(materialPath) != null)
            {
                error = $"別の素材と保存先が重複しています。{materialPath}";
                return false;
            }

            assignments.Add(new PartAssignment(number, source, texturePath, materialPath));
        }

        if (assignments.Count != textures.Count)
        {
            error = $"対応するパーツがないBaseColorがあります。{textureFolder}";
            return false;
        }

        // 専用画像やマテリアルを直接参照する別アセットがあれば変更前に中止する。
        var ownPaths = new HashSet<string>(StringComparer.Ordinal) { modelPath };
        var protectedPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (PartAssignment part in assignments)
        {
            ownPaths.Add(part.MaterialPath);
            protectedPaths.Add(part.TexturePath);
            protectedPaths.Add(part.MaterialPath);
        }

        var otherAssets = new List<string>();
        foreach (string filter in new[] { "t:Model", "t:Material", "t:Prefab", "t:Scene" })
        {
            foreach (string guid in AssetDatabase.FindAssets(filter, new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!ownPaths.Contains(path)) otherAssets.Add(path);
            }
        }

        foreach (string dependency in AssetDatabase.GetDependencies(otherAssets.ToArray(), false))
        {
            if (!protectedPaths.Contains(dependency)) continue;
            error = $"別のアセットから共有されている素材があります。{dependency}";
            return false;
        }

        return true;
    }

    private static bool TryGetPartNumber(Match match, out int number)
    {
        number = -1;
        return match.Success && int.TryParse(match.Groups["number"].Value, out number);
    }

    private static string GetFolder(string assetPath) => Path.GetDirectoryName(assetPath).Replace('\\', '/');

    private static void EnsureFolder(string parent, string name)
    {
        string path = $"{parent}/{name}";
        if (AssetDatabase.IsValidFolder(path)) return;

        string guid = AssetDatabase.CreateFolder(parent, name);
        if (AssetDatabase.GUIDToAssetPath(guid) != path)
        {
            throw new InvalidOperationException($"保存先を作成できません。{path}");
        }
    }

    private static string GetPreviousMaterialPath(string materialsFolder, string texturePath, int number)
    {
        // 旧ツールで作成済みの素材を、画像名とBase Mapで照合して再利用する。
        string prefix = BaseColorName.Match(Path.GetFileName(texturePath)).Groups["prefix"].Value;
        return Regex.IsMatch(prefix, @"^[A-Za-z0-9_]+$")
            ? $"{materialsFolder}/M_{prefix}_Part_{number:D2}.mat"
            : string.Empty;
    }

    private static bool TryGetSourceMaterial(
        Material material,
        string modelPath,
        string expectedMaterialPath,
        IReadOnlyDictionary<AssetImporter.SourceAssetIdentifier, UnityEngine.Object> remaps,
        out AssetImporter.SourceAssetIdentifier source)
    {
        string path = AssetDatabase.GetAssetPath(material);
        source = new AssetImporter.SourceAssetIdentifier(material);
        if (path == modelPath) return !remaps.ContainsKey(source);
        if (path != expectedMaterialPath) return false;

        bool found = false;
        foreach (var remap in remaps)
        {
            if (remap.Key.type != typeof(Material) || remap.Value != material) continue;
            if (found) return false;

            source = remap.Key;
            found = true;
        }

        return found;
    }

    private static Dictionary<int, Renderer> FindPartRenderers(string modelPath)
    {
        var parts = new Dictionary<int, Renderer>();
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        if (model == null) return parts;

        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            if (!TryGetPartNumber(PartName.Match(renderer.name), out int number) || !parts.TryAdd(number, renderer))
            {
                // 未知または重複したパーツがある場合は照合を成立させない。
                parts.Clear();
                break;
            }
        }

        return parts;
    }

    private static void ApplyTextureSettings(TextureImporter importer)
    {
        bool changed = importer.textureType != TextureImporterType.Default || !importer.sRGBTexture ||
                       !importer.mipmapEnabled || importer.isReadable;
        if (changed)
        {
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.mipmapEnabled = true;
            importer.isReadable = false;
        }

        changed |= SetCompression(importer, importer.GetDefaultPlatformTextureSettings(), MaxTextureSize);
        foreach (string name in GetPlatformNames(importer))
        {
            TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(name);
            if (settings.overridden)
            {
                changed |= SetCompression(importer, settings, Mathf.Min(MaxTextureSize, settings.maxTextureSize));
            }
        }

        if (changed) importer.SaveAndReimport();
    }

    private static HashSet<string> GetPlatformNames(TextureImporter importer)
    {
        // 登録済みのプラットフォーム名を列挙し、上書き設定はTextureImporterのAPIで更新する。
        var names = new HashSet<string>(StringComparer.Ordinal) { "Standalone" };
        using var serialized = new SerializedObject(importer);
        SerializedProperty platforms = serialized.FindProperty("m_PlatformSettings");
        for (int index = 0; platforms != null && index < platforms.arraySize; index++)
        {
            string name = platforms.GetArrayElementAtIndex(index).FindPropertyRelative("m_BuildTarget")?.stringValue;
            if (!string.IsNullOrEmpty(name) && name != "DefaultTexturePlatform") names.Add(name);
        }

        return names;
    }

    private static bool SetCompression(TextureImporter importer, TextureImporterPlatformSettings settings, int maxSize)
    {
        if (settings.maxTextureSize == maxSize && settings.format == TextureImporterFormat.Automatic &&
            settings.textureCompression == TextureImporterCompression.Compressed && !settings.crunchedCompression)
        {
            return false;
        }

        settings.maxTextureSize = maxSize;
        settings.format = TextureImporterFormat.Automatic;
        settings.textureCompression = TextureImporterCompression.Compressed;
        settings.crunchedCompression = false;
        importer.SetPlatformTextureSettings(settings);
        return true;
    }

    private static Material GetOrCreateMaterial(PartAssignment part, Shader shader)
    {
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(part.TexturePath);
        if (texture == null || Mathf.Max(texture.width, texture.height) > MaxTextureSize)
        {
            throw new InvalidOperationException($"BaseColorのインポート結果を確認してください。{part.TexturePath}");
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(part.MaterialPath);
        if (material != null) return material;

        material = new Material(shader) { name = Path.GetFileNameWithoutExtension(part.MaterialPath) };
        material.SetTexture(BaseMap, texture);
        AssetDatabase.CreateAsset(material, part.MaterialPath);
        return material;
    }

    private static void ApplyMaterialRemaps(
        ModelImporter importer,
        IReadOnlyList<PartAssignment> assignments,
        IReadOnlyDictionary<int, Material> materials)
    {
        string modelPath = importer.assetPath;
        var existingRemaps = importer.GetExternalObjectMap();
        bool changed = false;
        foreach (PartAssignment part in assignments)
        {
            Material material = materials[part.Number];
            if (existingRemaps.TryGetValue(part.Source, out UnityEngine.Object mapped) && mapped == material) continue;
            importer.AddRemap(part.Source, material);
            changed = true;
        }

        if (changed) importer.SaveAndReimport();

        Dictionary<int, Renderer> renderers = FindPartRenderers(modelPath);
        foreach (PartAssignment part in assignments)
        {
            if (!renderers.TryGetValue(part.Number, out Renderer renderer) ||
                renderer.sharedMaterial != materials[part.Number])
            {
                throw new InvalidOperationException($"tripo_part_{part.Number} の割り当てを確認できません。{part.MaterialPath}");
            }
        }
    }

    private readonly struct PartAssignment
    {
        public readonly int Number;
        public readonly AssetImporter.SourceAssetIdentifier Source;
        public readonly string TexturePath;
        public readonly string MaterialPath;

        public PartAssignment(int number, AssetImporter.SourceAssetIdentifier source, string texturePath, string materialPath)
        {
            Number = number;
            Source = source;
            TexturePath = texturePath;
            MaterialPath = materialPath;
        }
    }
}
