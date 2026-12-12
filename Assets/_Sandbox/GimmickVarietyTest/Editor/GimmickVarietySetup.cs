using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Speaker = GimmickSpeechCondition.SpeakerMode;
using Position = GimmickSpeechCondition.PositionMode;
using Volume = VolumeRequirement;

// #224 専用の一時ツール。条件の判定・抽選・通信・表示の本番コードは変更しない。
public static class GimmickVarietySetup
{
    private const string Menu = "Tools/Gimmick Variety/";
    private const string SourceScene = "Assets/_Project/Scenes/EscapeStage.unity";
    private const string SourceSettings = "Assets/_Project/Data/GimmickPlacementSettings.asset";
    private const string SourcePrefab = "Assets/_Project/Prefabs/Stage/Gimmick_Door_Shout.prefab";
    private const string Sandbox = "Assets/_Sandbox/GimmickVarietyTest";
    private const string SandboxScene = Sandbox + "/GimmickVarietyTest.unity";
    private const string SandboxSettings = Sandbox + "/GimmickPlacementSettings.asset";
    private const string SandboxPrefabs = Sandbox + "/Prefabs";
    private const string ProductionPrefabs = "Assets/_Project/Prefabs/Stage";
    private const string Prefix = "Gimmick_Laser_224_";
    private static readonly string[] Keywords =
    {
        "ひらけ", "かいじょ", "とっぱ", "すすめ", "きどう", "とまれ", "でんげん",
        "じゅんび", "まかせろ", "たすけて", "りょうかい", "ふんばれ", "いくぞ"
    };

    private sealed class Palette
    {
        public readonly Color[] Colors = new Color[4];
        public readonly string[] Calls = new string[4];
    }

    private sealed class Recipe
    {
        public string Ideas;
        public string Key;
        public string Description;
        public int Difficulty;
        public int FixedColors;
        public bool RandomColor;
        public bool Symmetric;
        public float Weight;
        public string[] Words;
        public Func<int[], GimmickConditionNode> Build;
    }

    private sealed class Variant
    {
        public Recipe Recipe;
        public string Name;
        public GimmickConditionNode Root;
        public float Weight;
        public int WordNode = -1;
        public int ColorNode = -1;
    }

    [MenuItem(Menu + "Preview")]
    public static void Preview() => Run(() =>
    {
        Palette palette = ReadSourcePalette();
        List<Recipe> recipes = BuildRecipes(palette);
        List<Variant> variants = BuildVariants(recipes);
        foreach (Recipe recipe in recipes)
        {
            int count = variants.Count(v => v.Recipe == recipe);
            Debug.Log("[#224] Lv." + recipe.Difficulty + " No." + recipe.Ideas + " " +
                      recipe.Description + " / 登録候補 " + count);
        }
        Debug.Log("[#224] 50案（同型のキーワード差分を統合）＋既存条件の補完 " +
                  recipes.Count(r => r.Ideas.StartsWith("K", StringComparison.Ordinal)) +
                  "種類 / 条件構造 " + recipes.Count + " / 色展開後 " + variants.Count +
                  "件（上限256）");
    });

    [MenuItem(Menu + "Apply to Sandbox")]
    public static void ApplyToSandbox() => Run(() =>
    {
        if (!EditorUtility.DisplayDialog("#224 検証環境",
            "本番のシーン・Prefab・設定は変更せず、Issue専用の検証アセットを生成します。" +
            "\n既に生成済みの設定がある場合は調整内容を保持します。",
            "検証環境を作成・開く", "キャンセル")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        Palette palette = ReadSourcePalette();
        EnsureFolder(SandboxPrefabs);
        GimmickPlacementSettings settings = AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(SandboxSettings);
        if (settings == null)
        {
            var variants = BuildVariants(BuildRecipes(palette));
            settings = UnityEngine.Object.Instantiate(LoadSettings(SourceSettings));
            settings.name = "GimmickPlacementSettings";
            try
            {
                WriteEntries(settings, variants);
                ValidateData(settings, palette, false);
                AssetDatabase.CreateAsset(settings, SandboxSettings);
                AssetDatabase.SaveAssetIfDirty(settings);
            }
            catch
            {
                if (!AssetDatabase.Contains(settings)) UnityEngine.Object.DestroyImmediate(settings);
                throw;
            }
        }
        else ValidateData(settings, palette, false);

        // 本番の保存済みシーンを複製し、検証シーン側の参照だけを差し替える。
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SandboxScene) == null &&
            !AssetDatabase.CopyAsset(SourceScene, SandboxScene))
            throw new InvalidOperationException("検証シーンを複製できませんでした。");

        Scene scene = EditorSceneManager.OpenScene(SandboxScene, OpenSceneMode.Single);
        var network = FindSingle<RunnerNetworkSync>(scene);
        var spawner = FindSingle<GimmickSpawner>(scene);
        SetSceneProperty(network, "_soloMode", p => p.boolValue = true);
        SetSceneProperty(spawner, "_settings", p => p.objectReferenceValue = settings);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("検証シーンの保存に失敗しました。");
        EditorApplication.ExecuteMenuItem("Tools/Solo Play Test/Debug Window");
        Debug.Log("[#224] 検証環境を生成しました。Selected で少数ずつ検証し、Random で出現傾向を確認してください。");
    });

    [MenuItem(Menu + "Validate")]
    public static void ValidateGeneratedSettings() => Run(() =>
    {
        Palette palette = ReadSourcePalette();
        var sandbox = LoadSettings(SandboxSettings);
        ValidateData(sandbox, palette, false);
        var production = LoadSettings(SourceSettings);
        if (production.Entries.Any(e => e != null && e.Name.StartsWith(Prefix, StringComparison.Ordinal)))
            ValidateData(production, palette, true);
        Debug.Log("[#224] 設定・条件ツリー・参照・参加色の静的検証が完了しました。音声認識とゲーム内表示はプレイで確認してください。");
    });

    [MenuItem(Menu + "Apply to Production")]
    public static void ApplyToProduction() => Run(() =>
    {
        Palette palette = ReadSourcePalette();
        var sandbox = LoadSettings(SandboxSettings);
        ValidateData(sandbox, palette, false);
        if (!EditorUtility.DisplayDialog("#224 本番反映",
            "検証済みのPrefabと設定を本番へ反映します。\n既存の本番設定アセットのGUIDは維持します。" +
            "\n音声認識・条件・UI・難易度の動作確認を済ませてから実行してください。",
            "本番へ反映", "キャンセル")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var production = LoadSettings(SourceSettings);
        var copy = UnityEngine.Object.Instantiate(sandbox);
        try
        {
            var serialized = new SerializedObject(copy);
            var entries = RequireProperty(serialized, "_entries");
            var mapped = new Dictionary<string, Gimmick>(StringComparer.Ordinal);
            for (int i = 0; i < entries.arraySize; i++)
            {
                var item = entries.GetArrayElementAtIndex(i);
                var prefab = item.FindPropertyRelative("_prefab");
                string source = AssetDatabase.GetAssetPath(prefab.objectReferenceValue);
                if (!mapped.TryGetValue(source, out Gimmick destination))
                {
                    destination = CopyProductionPrefab(source);
                    mapped.Add(source, destination);
                }
                prefab.objectReferenceValue = destination;
            }
            // 検証専用のシードと認識待機設定は本番に持ち込まない。
            RequireProperty(serialized, "_fixedSeed").intValue = production.FixedSeed;
            RequireProperty(serialized, "_waitForRecognizer").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            ValidateData(copy, palette, true);
            string originalName = production.name;
            EditorUtility.CopySerialized(copy, production);
            production.name = originalName;
            EditorUtility.SetDirty(production);
            AssetDatabase.SaveAssetIfDirty(production);
            AssertNoSandboxDependencies(SourceSettings, false);
            Debug.Log("[#224] 本番に " + production.Entries.Count + " 件反映しました。本番シーンは編集していません。");
        }
        finally { UnityEngine.Object.DestroyImmediate(copy); }
    });

    private static void Run(Action action)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("[#224] Play Modeを終了してから実行してください。");
            return;
        }
        try { action(); }
        catch (Exception e) { Debug.LogError("[#224] 処理を中止しました。 " + e); }
    }

    private static Palette ReadSourcePalette()
    {
        Scene scene = SceneManager.GetSceneByPath(SourceScene);
        bool opened = !scene.IsValid() || !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Additive);
        try
        {
            if (scene.isDirty) throw new InvalidOperationException("本番シーンを保存してから実行してください。");
            var spawner = FindSingle<GimmickSpawner>(scene);
            var serialized = new SerializedObject(spawner);
            if (AssetDatabase.GetAssetPath(RequireProperty(serialized, "_settings").objectReferenceValue) != SourceSettings)
                throw new InvalidOperationException("本番スポナーの設定参照が想定と異なります。");
            var leader = RequireProperty(serialized, "_leaderSwitch").objectReferenceValue as LeaderSwitch;
            if (leader == null) throw new InvalidOperationException("担当色の設定が見つかりません。");
            var palette = new Palette();
            for (int i = 0; i < 4; i++)
                if (!leader.TryGetColorEntry(i, out palette.Colors[i], out palette.Calls[i]))
                    throw new InvalidOperationException("担当色 " + i + " の設定が取得できません。");
            for (int i = 0; i < 4; i++)
                for (int j = i + 1; j < 4; j++)
                    if (GimmickSpeechCondition.SameColor(palette.Colors[i], palette.Colors[j]))
                        throw new InvalidOperationException("担当色が重複しています。");
            // 非アクティブで登録もされていない旧固定配置は、現行ゲームで使用しない。
            // 一方、RunnerVoiceSync に登録済みの固定配置は非アクティブでも語彙登録されるため検証する。
            var fixedGimmicks = new HashSet<Gimmick>(
                FindAll<Gimmick>(scene).Where(g => g.gameObject.activeInHierarchy));
            var voiceSync = FindSingle<RunnerVoiceSync>(scene);
            var registered = RequireProperty(new SerializedObject(voiceSync), "_gimmicks");
            for (int i = 0; i < registered.arraySize; i++)
                if (registered.GetArrayElementAtIndex(i).objectReferenceValue is Gimmick gimmick)
                    fixedGimmicks.Add(gimmick);
            foreach (var gimmick in fixedGimmicks)
            {
                var words = new List<string>();
                gimmick.CollectRecognitionWords(words);
                string[] unknown = words.Where(w => !Keywords.Contains(w)).Distinct().ToArray();
                if (unknown.Length > 0)
                    throw new InvalidOperationException("使用中の固定配置に未調整のキーワードがあります: " +
                        gimmick.name + " / " + string.Join("、", unknown));
            }
            return palette;
        }
        finally { if (opened && scene.IsValid()) EditorSceneManager.CloseScene(scene, true); }
    }

    private static T[] FindAll<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

    private static T FindSingle<T>(Scene scene) where T : Component
    {
        T[] found = FindAll<T>(scene);
        if (found.Length != 1)
            throw new InvalidOperationException(typeof(T).Name + " が一つに特定できません: " + scene.path);
        return found[0];
    }

    private static SerializedProperty RequireProperty(SerializedObject target, string name) =>
        target.FindProperty(name) ?? throw new InvalidOperationException("設定項目が見つかりません: " + name);

    private static void SetSceneProperty(Component target, string name, Action<SerializedProperty> configure)
    {
        var serialized = new SerializedObject(target);
        configure(RequireProperty(serialized, name));
        serialized.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        string parent = path.Substring(0, slash);
        EnsureFolder(parent);
        if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, path.Substring(slash + 1))))
            throw new InvalidOperationException("フォルダを作成できません: " + path);
    }

    private static GimmickPlacementSettings LoadSettings(string path) =>
        AssetDatabase.LoadAssetAtPath<GimmickPlacementSettings>(path) ??
        throw new InvalidOperationException("設定が見つかりません: " + path);

    private static GimmickSpeechCondition Speech(string word, Color? color = null,
        Volume volume = Volume.Any, int count = 1, int people = 1, bool all = false,
        Position position = Position.Any, string role = null, bool except = false, bool continuous = false)
    {
        var node = new GimmickSpeechCondition();
        ConfigureSpeech(node, word, color, volume, count, people, all, position, role, except, continuous);
        return node;
    }

    private static void ConfigureSpeech(GimmickSpeechCondition node, string word, Color? color = null,
        Volume volume = Volume.Any, int count = 1, int people = 1, bool all = false,
        Position position = Position.Any, string role = null, bool except = false, bool continuous = false)
    {
        Speaker speaker = role != null ? (except ? Speaker.ExceptRole : Speaker.Role) :
            color.HasValue ? Speaker.Color : Speaker.Any;
        node.ConfigureSpeech(word, speaker, color ?? Color.white, role ?? "", volume, position);
        node.ConfigureProgress(count, continuous, 0f);
        node.ConfigurePeople(all ? PeopleRequirement.All : PeopleRequirement.Specified, people);
    }

    private static GimmickConditionGroup And(params GimmickConditionNode[] children)
    {
        var node = new GimmickConditionGroup();
        node.SetChildren(children);
        return node;
    }

    private static GimmickConditionNode Or(params GimmickConditionNode[] children)
    {
        var node = new GimmickOrCondition();
        node.SetChildren(children);
        return node;
    }

    private static GimmickConditionNode Sequence(params GimmickConditionNode[] children)
    {
        var node = new GimmickSequenceCondition();
        node.SetChildren(children);
        return node;
    }

    private static GimmickConditionNode Parallel(params GimmickConditionNode[] children)
    {
        var node = new GimmickParallelCondition();
        node.SetChildren(children);
        node.ConfigureHold(1f);
        return node;
    }

    private static GimmickConditionNode Recruit(string word, string role, int members = 1)
    {
        var node = new GimmickRoleCondition();
        ConfigureSpeech(node, word);
        node.ConfigureRole(role, members);
        return node;
    }

    private static GimmickConditionNode Timing(string word, Color? color = null,
        Volume volume = Volume.Any, int count = 1)
    {
        var node = new GimmickTimingCondition();
        ConfigureSpeech(node, word, color, volume, count);
        node.ConfigureTiming(4f, 2f, 2f);
        return node;
    }

    private static GimmickConditionNode Decay(Color? color = null, bool maintain = true, string role = null)
    {
        var node = new GimmickDecayCondition();
        ConfigureSpeech(node, "ふんばれ", color, Volume.Any, role: role);
        node.ConfigureTargetProgress(100);
        node.ConfigureDecay(40, 5f, 3f, maintain);
        return node;
    }

    private static GimmickConditionNode Simultaneous(string word, Volume volume = Volume.Any,
        int people = 1, bool all = true, string role = null, bool except = false)
    {
        var node = new GimmickSimultaneousCondition();
        ConfigureSpeech(node, word, volume: volume, people: people, all: all, role: role, except: except);
        node.ConfigureSimultaneous(2f);
        return node;
    }

    private static List<Recipe> BuildRecipes(Palette palette)
    {
        var result = new List<Recipe>();
        Color C(int[] slots, int index = 0) => palette.Colors[slots[index]];
        void R(string ideas, int lv, string key, string description, Func<int[], GimmickConditionNode> build,
            int fixedColors = 0, bool randomColor = false, bool symmetric = false, string[] words = null,
            float weight = 1f)
        {
            result.Add(new Recipe
            {
                Ideas = ideas, Difficulty = lv, Key = key, Description = description, Build = build,
                FixedColors = fixedColors, RandomColor = randomColor, Symmetric = symmetric,
                Words = words ?? Array.Empty<string>(), Weight = weight
            });
        }

        // 01〜40: 合意した基本候補。41〜50: 「いくぞ」の追加候補。
        // 同じ条件構造で言葉だけ異なるものは一つの登録候補にまとめる。
        R("01,41", 1, "Basic", "基本解除・いくぞ", _ => Speech("ひらけ"),
            words: new[] { "ひらけ", "かいじょ", "とっぱ", "すすめ", "きどう", "とまれ", "いくぞ" });
        R("02", 1, "Shout", "言葉不問の大声", _ => Speech("", volume: Volume.Loud));
        R("03", 1, "Choice", "ひらけ／とっぱ", _ => Or(Speech("ひらけ"), Speech("とっぱ")));
        R("04,42", 2, "WordLoud", "大声でとっぱ／いくぞ", _ => Speech("とっぱ", volume: Volume.Loud),
            words: new[] { "とっぱ", "いくぞ" });
        R("05", 2, "NormalVoice", "普通の声でかいじょ", _ => Speech("かいじょ", volume: Volume.Normal));
        R("06", 2, "Leader", "先頭がすすめ", _ => Speech("すすめ", position: Position.Leader));
        R("07", 2, "Color", "指定色がひらけ", s => Speech("ひらけ", C(s)), randomColor: true);
        R("08", 3, "Repeat", "かいじょを2回", _ => Speech("かいじょ", count: 2));
        R("09", 3, "ShoutRepeat", "大声を2回", _ => Speech("", volume: Volume.Loud, count: 2));
        R("10", 3, "PowerOn", "でんげん→きどう", _ => Sequence(Speech("でんげん"), Speech("きどう")));
        R("11", 3, "Support", "先頭以外がたすけて", _ => Speech("たすけて", position: Position.NonLeader));
        R("43", 3, "ReadyGo", "じゅんび→いくぞ", _ => Sequence(Speech("じゅんび"), Speech("いくぞ")));
        R("12,44", 4, "ColorLoud", "指定色が大声でとっぱ／いくぞ", s => Speech("とっぱ", C(s), Volume.Loud),
            randomColor: true, words: new[] { "とっぱ", "いくぞ" });
        R("13", 4, "ColorRepeat", "指定色がひらけを2回", s => Speech("ひらけ", C(s), count: 2), randomColor: true);
        R("14", 4, "ColorChoice", "色AまたはBがかいじょ", s => Or(Speech("かいじょ", C(s)), Speech("かいじょ", C(s, 1))),
            fixedColors: 2, symmetric: true);
        R("15", 4, "People2", "異なる2人がすすめ", _ => Speech("すすめ", people: 2), words: new[] { "すすめ", "ひらけ" });
        R("16", 4, "TimingStop", "受付時間内にとまれ", _ => Timing("とまれ"));

        R("17", 5, "ColorPowerOn", "色Aでんげん→色Bきどう",
            s => Sequence(Speech("でんげん", C(s)), Speech("きどう", C(s, 1))), fixedColors: 2);
        R("18", 5, "PersonalPowerOn", "指定色がでんげん→きどう",
            s => Sequence(Speech("でんげん", C(s)), Speech("きどう", C(s))), fixedColors: 1);
        R("19", 5, "VoiceSwitch", "指定色が普通の声でじゅんび→大声でとっぱ",
            s => Sequence(Speech("じゅんび", C(s), Volume.Normal), Speech("とっぱ", C(s), Volume.Loud)), fixedColors: 1);
        R("20", 5, "AllLoud", "全員が大声でとっぱ", _ => Speech("とっぱ", volume: Volume.Loud, all: true));
        R("45", 5, "ColorGoReply", "色Aいくぞ→色Bりょうかい",
            s => Sequence(Speech("いくぞ", C(s)), Speech("りょうかい", C(s, 1))), fixedColors: 2);

        R("21", 6, "Rescue", "色Aたすけて→色Bまかせろ",
            s => Sequence(Speech("たすけて", C(s)), Speech("まかせろ", C(s, 1))), fixedColors: 2);
        R("22", 6, "Reply", "色Aじゅんび→色Bりょうかい",
            s => Sequence(Speech("じゅんび", C(s)), Speech("りょうかい", C(s, 1))), fixedColors: 2);
        R("23", 6, "TwoColorRepeat", "色A・Bがそれぞれ大声でふんばれを2回",
            s => And(Speech("ふんばれ", C(s), Volume.Loud, 2), Speech("ふんばれ", C(s, 1), Volume.Loud, 2)),
            fixedColors: 2, symmetric: true);
        R("24", 6, "Recruit", "まかせろで担当者決定→担当者が大声でとっぱ",
            _ => Sequence(Recruit("まかせろ", "突破役"), Speech("とっぱ", volume: Volume.Loud, role: "突破役")));
        R("46", 6, "ColorReadyGo", "色Aじゅんび→色Bりょうかい→色Aいくぞ",
            s => Sequence(Speech("じゅんび", C(s)), Speech("りょうかい", C(s, 1)), Speech("いくぞ", C(s))), fixedColors: 2);

        R("25", 7, "ThreeColorPower", "色Aでんげん→色Bきどう→色Cかいじょ",
            s => Sequence(Speech("でんげん", C(s)), Speech("きどう", C(s, 1)), Speech("かいじょ", C(s, 2))), fixedColors: 3);
        R("26", 7, "ColorTimingLoud", "指定色が受付時間内に大声でかいじょ",
            s => Timing("かいじょ", C(s), Volume.Loud), randomColor: true);
        R("27", 7, "ColorCharge", "指定色がふんばれを繰り返して充填",
            s => Decay(C(s), maintain: false), randomColor: true);
        R("28", 7, "DynamicRescue", "たすけて→別の人がまかせろ",
            _ => Sequence(Recruit("たすけて", "要請者"), Speech("まかせろ", role: "要請者", except: true)));
        R("47", 7, "ColorGoAll", "指定色いくぞ→全員とっぱ",
            s => Sequence(Speech("いくぞ", C(s)), Speech("とっぱ", all: true)), randomColor: true);

        R("29", 8, "ColorCommand", "色Aじゅんび→色Bりょうかい→色Aすすめ",
            s => Sequence(Speech("じゅんび", C(s)), Speech("りょうかい", C(s, 1)), Speech("すすめ", C(s))), fixedColors: 2);
        R("30", 8, "TwoCharge", "色A・Bが別々のゲージを満たす",
            s => And(Decay(C(s), maintain: false), Decay(C(s, 1), maintain: false)), fixedColors: 2, symmetric: true);
        R("31", 8, "FastPower", "指定色が短い間隔ででんげん→きどう→かいじょ",
            s => Sequence(Speech("でんげん", C(s)), Speech("きどう", C(s)), Speech("かいじょ", C(s))), fixedColors: 1);
        R("32", 8, "AllSync", "全員が同時にとっぱ", _ => Simultaneous("とっぱ"));
        R("48", 8, "StopReleaseGo", "色Aとまれ→色Bかいじょ→色Aいくぞ",
            s => Sequence(Speech("とまれ", C(s)), Speech("かいじょ", C(s, 1)), Speech("いくぞ", C(s))), fixedColors: 2);

        R("33", 9, "MaintainRelease", "色Aが電力維持・色Bかいじょ2回",
            s => Parallel(Decay(C(s)), Speech("かいじょ", C(s, 1), count: 2)), fixedColors: 2);
        R("34", 9, "TwoMaintain", "色A・Bが同時に電力維持",
            s => Parallel(Decay(C(s)), Decay(C(s, 1))), fixedColors: 2, symmetric: true);
        R("35", 9, "CommandSync", "指定色じゅんび→全員同時とっぱ",
            s => Sequence(Speech("じゅんび", C(s)), Simultaneous("とっぱ")), randomColor: true);
        R("36,49", 9, "AllLoudSync", "全員が同時に大声でとっぱ／いくぞ",
            _ => Simultaneous("とっぱ", Volume.Loud), words: new[] { "とっぱ", "いくぞ" });

        R("37", 10, "TripleStop", "色A・Bが電力維持・色Cが受付時間内にとまれ",
            s => Parallel(Decay(C(s)), Decay(C(s, 1)), Timing("とまれ", C(s, 2))), fixedColors: 3);
        R("38", 10, "FourSequence", "色Aでんげん→色Bきどう→色Cかいじょ→色Dすすめ",
            s => Sequence(Speech("でんげん", C(s)), Speech("きどう", C(s, 1)), Speech("かいじょ", C(s, 2)),
                Speech("すすめ", C(s, 3))), fixedColors: 4);
        R("39", 10, "RescueMaintain", "色Aたすけて→色Bまかせろ→色A維持・色Bひらけ",
            s => Sequence(Speech("たすけて", C(s)), Speech("まかせろ", C(s, 1)),
                Parallel(Decay(C(s)), Speech("ひらけ", C(s, 1)))), fixedColors: 2);
        R("40", 10, "DynamicEscape", "担当者が電力維持・担当者以外の2人が同調とっぱ",
            _ => Sequence(Recruit("まかせろ", "維持役"),
                Parallel(Decay(role: "維持役"), Simultaneous("とっぱ", people: 2, all: false, role: "維持役", except: true))));
        R("50", 10, "FourEscape", "色A・Bが電力維持・色Cかいじょ→色Dいくぞ",
            s => Parallel(Decay(C(s)), Decay(C(s, 1)), Sequence(Speech("かいじょ", C(s, 2)), Speech("いくぞ", C(s, 3)))),
            fixedColors: 4);

        // 既存16種類のうち、50案だけでは薄くなる条件を補完する。
        // 旧Prefabのファイル・GUIDは変更せず、登録候補の条件を新しい語彙で再構成する。
        R("K01", 4, "LeaderColor", "既存の色＋先頭指定", s => Speech("ひらけ", C(s), position: Position.Leader),
            randomColor: true, weight: 0.7f);
        R("K02", 3, "LeaderLoudRepeat", "既存の先頭＋大声＋回数",
            _ => Speech("とっぱ", volume: Volume.Loud, count: 2, position: Position.Leader, continuous: true), weight: 0.7f);
        R("K03", 5, "AllWord", "既存の全員発話（声量不問）",
            _ => Speech("ひらけ", all: true), weight: 0.7f);
        R("K04", 5, "PeopleCount", "既存の2人以上・合計3回（回数と人数の複合）",
            _ => Speech("ふんばれ", count: 3, people: 2, continuous: true), weight: 0.7f);
        R("K05", 5, "PeopleGroup", "既存のグループ全体で異なる2人",
            _ => { var node = And(Speech("かいじょ"), Speech("ひらけ"));
                node.ConfigurePeople(PeopleRequirement.Specified, 2); return node; }, weight: 0.7f);
        R("K06", 7, "TwoRecruits", "既存の2人募集と担当者以外の応答",
            _ => Sequence(Recruit("まかせろ", "突破役", 2),
                Speech("ふんばれ", role: "突破役"), Speech("ひらけ", role: "突破役", except: true)), weight: 0.7f);
        R("K07", 7, "TwoSync", "既存の異なる2人が同時にひらけ",
            _ => Simultaneous("ひらけ", people: 2, all: false), weight: 0.7f);
        R("K08", 8, "TimingRepeat", "既存の周期受付を2回",
            _ => Timing("かいじょ", count: 2), weight: 0.7f);
        R("K09", 9, "RoleMaintain", "既存の担当者が電力維持・別の人がひらけを2回",
            _ => Sequence(Recruit("まかせろ", "維持役"),
                Parallel(Decay(role: "維持役"), Speech("ひらけ", count: 2, role: "維持役", except: true))), weight: 0.7f);

        // 50案の番号をすべて保持し、語彙の違いだけを統合したことを確認する。
        var ideas = result.Where(r => !r.Ideas.StartsWith("K", StringComparison.Ordinal))
            .SelectMany(r => r.Ideas.Split(',')).Select(int.Parse).OrderBy(i => i).ToArray();
        if (!ideas.SequenceEqual(Enumerable.Range(1, 50)))
            throw new InvalidOperationException("承認済み50案に欠番・重複があります。");
        return result;
    }

    private static List<int[]> ColorTuples(Recipe recipe)
    {
        if (recipe.RandomColor) return new List<int[]> { new[] { 0 } };
        if (recipe.FixedColors == 0) return new List<int[]> { Array.Empty<int>() };
        var result = new List<int[]>();
        // 任意の参加色に対応するため、1〜3色は全組合せを用意する。
        // 順序が不要な2色は重複を省き、3・4色は巡回順で役割を均等化する。
        for (int mask = 1; mask < 16; mask++)
        {
            int[] combination = Enumerable.Range(0, 4).Where(i => (mask & (1 << i)) != 0).ToArray();
            if (combination.Length != recipe.FixedColors) continue;
            int rotations = recipe.Symmetric ? 1 : combination.Length;
            for (int offset = 0; offset < rotations; offset++)
                result.Add(Enumerable.Range(0, combination.Length)
                    .Select(i => combination[(offset + i) % combination.Length]).ToArray());
        }
        return result;
    }

    private static List<Variant> BuildVariants(List<Recipe> recipes)
    {
        var variants = new List<Variant>();
        foreach (Recipe recipe in recipes)
        {
            List<int[]> tuples = ColorTuples(recipe);
            float totalWeight = recipe.Weight * (recipe.Difficulty >= 4 &&
                (recipe.FixedColors > 0 || recipe.RandomColor) ? 1.5f : 1f);
            foreach (int[] slots in tuples)
            {
                GimmickConditionNode root = recipe.Build(slots);
                // 現在のHUDは単一発話を簡易表示する。特殊条件の詳細表示には
                // 既存のANDグループを1段かぶせ、タイミング・同時発話・充填の表示を維持する。
                if (root is GimmickTimingCondition || root is GimmickDecayCondition || root is GimmickSimultaneousCondition)
                    root = And(root);
                if (!GimmickConditionEvaluator.TryFlatten(root, out var nodes, out string error))
                    throw new InvalidOperationException(recipe.Ideas + ": " + error);
                string suffix = recipe.FixedColors > 0 ? "_" + string.Join("", slots.Select(s => (s + 1).ToString())) : "";
                var variant = new Variant
                {
                    Recipe = recipe, Root = root, Weight = totalWeight / tuples.Count,
                    Name = Prefix + recipe.Ideas.Split(',')[0] + "_" + recipe.Key + suffix
                };
                if (recipe.Words.Length > 0)
                    variant.WordNode = nodes.FindIndex(n => n is GimmickSpeechCondition speech && speech.Word.Length > 0);
                if (recipe.RandomColor)
                    variant.ColorNode = nodes.FindIndex(n => n is GimmickSpeechCondition speech && speech.Speaker == Speaker.Color);
                if ((recipe.Words.Length > 0 && variant.WordNode < 0) || (recipe.RandomColor && variant.ColorNode < 0))
                    throw new InvalidOperationException("抽選の上書き先がありません: " + variant.Name);
                variants.Add(variant);
            }
        }
        if (variants.Count > 256 || variants.Select(v => v.Name).Distinct().Count() != variants.Count)
            throw new InvalidOperationException("登録数の上限超過または名前の重複があります: " + variants.Count);
        return variants;
    }

    private static void WriteEntries(GimmickPlacementSettings settings, List<Variant> variants)
    {
        var serialized = new SerializedObject(settings);
        SerializedProperty entries = RequireProperty(serialized, "_entries");
        entries.arraySize = variants.Count;
        for (int i = 0; i < variants.Count; i++)
        {
            Variant variant = variants[i];
            Gimmick prefab = CreateSandboxPrefab(variant);
            var entry = entries.GetArrayElementAtIndex(i);
            entry.FindPropertyRelative("_name").stringValue = variant.Name;
            entry.FindPropertyRelative("_prefab").objectReferenceValue = prefab;
            entry.FindPropertyRelative("_weight").floatValue = variant.Weight;
            entry.FindPropertyRelative("_difficulty").intValue = variant.Recipe.Difficulty;
            entry.FindPropertyRelative("_maxCount").intValue = variant.Recipe.Difficulty >= 9 ? 1 : 0;
            entry.FindPropertyRelative("_usePlayerColor").boolValue = variant.Recipe.RandomColor;
            entry.FindPropertyRelative("_wordNodeId").intValue = variant.WordNode;
            entry.FindPropertyRelative("_colorNodeId").intValue = variant.ColorNode;
            var words = entry.FindPropertyRelative("_words");
            words.arraySize = variant.Recipe.Words.Length;
            for (int j = 0; j < words.arraySize; j++)
                words.GetArrayElementAtIndex(j).stringValue = variant.Recipe.Words[j];
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static Gimmick CreateSandboxPrefab(Variant variant)
    {
        string path = SandboxPrefabs + "/" + variant.Name + ".prefab";
        // 初回生成が途中で止まった場合は既存の生成済みアセットを再利用する。
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null)
        {
            var prior = existing.GetComponent<Gimmick>();
            if (prior == null || !prior.HasConditionTree)
                throw new InvalidOperationException("生成済みPrefabが不正です: " + path);
            return prior;
        }
        var root = PrefabUtility.LoadPrefabContents(SourcePrefab);
        try
        {
            root.name = variant.Name;
            var gimmick = root.GetComponent<Gimmick>();
            var effect = root.GetComponent<DoorGimmickEffect>();
            if (gimmick == null || effect == null ||
                RequireProperty(new SerializedObject(effect), "_laser").objectReferenceValue == null)
                throw new InvalidOperationException("レーザーの元Prefabの参照が不正です。");
            gimmick.SetConditionRoot(variant.Root);
            EditorUtility.SetDirty(gimmick);
            if (variant.Recipe.Key == "FastPower")
            {
                var so = new SerializedObject(gimmick);
                SerializedProperty interval = RequireProperty(so, "_conditionRoot").FindPropertyRelative("_maxInputIntervalSeconds");
                if (interval == null) throw new InvalidOperationException("順序条件の間隔設定が見つかりません。");
                interval.floatValue = 2f;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            // 既存の順序ビューは単純な順序に使用する。声量切替等は扉側の詳細表示を維持する。
            if (gimmick.ConditionRoot is GimmickSequenceCondition sequence &&
                sequence.Children.All(n => n != null && n.GetType() == typeof(GimmickSpeechCondition) &&
                    n is GimmickSpeechCondition speech && speech.Volume == Volume.Any &&
                    speech.RequiredCount == 1 && !speech.HasPeopleCondition &&
                    speech.Position != Position.NonLeader))
            {
                var view = root.GetComponent<GimmickSequenceView>() ?? root.AddComponent<GimmickSequenceView>();
                var viewData = new SerializedObject(view);
                RequireProperty(viewData, "_label").objectReferenceValue =
                    RequireProperty(new SerializedObject(effect), "_label").objectReferenceValue;
                viewData.ApplyModifiedPropertiesWithoutUndo();
            }
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
            if (!success || saved == null || saved.GetComponent<Gimmick>() == null)
                throw new InvalidOperationException("Prefabを保存できません: " + path);
            return saved.GetComponent<Gimmick>();
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static Gimmick CopyProductionPrefab(string source)
    {
        if (!source.StartsWith(SandboxPrefabs + "/" + Prefix, StringComparison.Ordinal))
            throw new InvalidOperationException("検証用の生成Prefab以外を反映しようとしました: " + source);
        AssertNoSandboxDependencies(source, true);
        string destination = ProductionPrefabs + "/" + source.Substring(source.LastIndexOf('/') + 1);
        if (AssetDatabase.LoadAssetAtPath<GameObject>(destination) == null)
        {
            if (!AssetDatabase.CopyAsset(source, destination))
                throw new InvalidOperationException("本番Prefabを作成できません: " + destination);
        }
        else
        {
            // 再適用時は既存の本番PrefabのGUIDを維持する。
            GameObject root = PrefabUtility.LoadPrefabContents(source);
            try
            {
                PrefabUtility.SaveAsPrefabAsset(root, destination, out bool success);
                if (!success) throw new InvalidOperationException("本番Prefabを更新できません: " + destination);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        AssertNoSandboxDependencies(destination, false);
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(destination);
        return asset != null && asset.GetComponent<Gimmick>() != null ? asset.GetComponent<Gimmick>() :
            throw new InvalidOperationException("本番Prefabの読み込みに失敗しました: " + destination);
    }

    private static void AssertNoSandboxDependencies(string path, bool allowSelf)
    {
        foreach (string dependency in AssetDatabase.GetDependencies(path, true))
            if (dependency.StartsWith("Assets/_Sandbox/", StringComparison.Ordinal) && (!allowSelf || dependency != path))
                throw new InvalidOperationException("Sandboxへの依存が残っています: " + path + " → " + dependency);
    }

    private static void ValidateData(GimmickPlacementSettings settings, Palette palette, bool production)
    {
        if (!settings.Validate(out string error)) throw new InvalidOperationException("配置設定: " + error);
        if (settings.Entries.Count > 256) throw new InvalidOperationException("出現候補の上限256件を超えています。");
        var names = new HashSet<string>(StringComparer.Ordinal);
        string folder = production ? ProductionPrefabs : SandboxPrefabs;
        foreach (var entry in settings.Entries)
        {
            if (!names.Add(entry.Name)) throw new InvalidOperationException("名前の重複: " + entry.Name);
            string path = AssetDatabase.GetAssetPath(entry.Prefab);
            if (!path.StartsWith(folder + "/" + Prefix, StringComparison.Ordinal))
                throw new InvalidOperationException("想定外のPrefab参照: " + entry.Name + " / " + path);
            var effect = entry.Prefab.GetComponent<DoorGimmickEffect>();
            if (effect == null || RequireProperty(new SerializedObject(effect), "_laser").objectReferenceValue == null)
                throw new InvalidOperationException("レーザーの参照切れ: " + entry.Name);
            if (production) AssertNoSandboxDependencies(path, false);
            var words = new List<string>();
            entry.CollectRecognitionWords(words);
            if (words.Any(w => !Keywords.Contains(w)))
                throw new InvalidOperationException("採用語彙以外のキーワード: " + entry.Name);
        }
        // 途中参加・退出で色の並びが欠けた場合も含め、全ての2〜4人の色集合を検証する。
        var feasible = new HashSet<string>(StringComparer.Ordinal);
        for (int mask = 1; mask < 16; mask++)
        {
            int[] slots = Enumerable.Range(0, 4).Where(i => (mask & (1 << i)) != 0).ToArray();
            if (slots.Length < 2) continue;
            Color[] colors = slots.Select(i => palette.Colors[i]).ToArray();
            string[] aliases = slots.SelectMany(i => new[] { palette.Calls[i], "" }).ToArray();
            var available = settings.Entries.Where(e => e.Weight > 0f && e.CanAppear(colors, aliases)).ToArray();
            if (!available.Any(e => e.Difficulty == 1 && e.MaxCount == 0))
                throw new InvalidOperationException("低難易度の無制限候補が不足: " + string.Join(",", slots));
            foreach (var entry in available) feasible.Add(entry.Name);
            foreach (int lv in new[] { 4, 7, 10 })
            {
                double total = 0d, withColor = 0d;
                foreach (var entry in available)
                {
                    double weight = GimmickDifficultyCalculator.CalculateWeight(entry.Weight, entry.Difficulty, lv);
                    total += weight;
                    if (entry.Prefab.GetConditionNodes().OfType<GimmickSpeechCondition>().Any(n => n.Speaker == Speaker.Color))
                        withColor += weight;
                }
                Debug.Log("[#224] 色 " + string.Join(",", slots.Select(i => palette.Calls[i])) + " Lv." + lv +
                    " / 出現可能 " + available.Length + "件 / 色指定の理論重み割合 " +
                    (total > 0 ? (withColor / total).ToString("P0") : "なし"));
            }
        }
        foreach (var entry in settings.Entries)
            if (entry.Weight > 0f && !feasible.Contains(entry.Name))
                throw new InvalidOperationException("どの参加色でも出現できない候補: " + entry.Name);
        var vocabulary = new List<string>();
        settings.CollectRecognitionWords(vocabulary);
        string[] missing = Keywords.Where(w => !vocabulary.Contains(w)).ToArray();
        if (missing.Length > 0) Debug.LogWarning("[#224] 現在の登録候補に含まれない初期語彙: " + string.Join("、", missing));
        Debug.Log("[#224] " + (production ? "本番" : "検証") + "設定の確認完了: " +
                  settings.Entries.Count + "件 / 語彙 " + string.Join("、", vocabulary.Distinct()));
    }
}
