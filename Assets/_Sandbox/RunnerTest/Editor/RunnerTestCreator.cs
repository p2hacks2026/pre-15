using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// #64 のプレハブ(RunnerPlayer・Panel_Test)・マテリアル・確認用シーン(RunnerTest.unity)を一括作成し、
/// スクリプトの配置と参照の設定まで行うエディタ拡張。作成後に Unity 上でこのファイルを含む Editor フォルダを削除し、PR には含めない。
/// </summary>
public static class RunnerTestCreator
{
    const string Folder = "Assets/_Sandbox/RunnerTest";
    const string ScenePath = Folder + "/RunnerTest.unity";
    const string PanelPath = Folder + "/Panel_Test.prefab";
    const string PlayerPath = "Assets/_Project/Prefabs/Player/RunnerPlayer.prefab";

    // 列の人数(2〜4)。変えてから作り直すと人数の確認ができる。
    const int MemberCount = 3;
    // ステージの道に並べるパネルの数(1枚10m)
    const int PanelCount = 6;
    // スタートのパネルの手前に敷く余白(最大4人が乗る長さ)
    const float LeadIn = 6f;

    static readonly Color[] MemberColors =
    {
        new Color(0.85f, 0.2f, 0.2f), new Color(0.2f, 0.4f, 0.9f),
        new Color(0.95f, 0.8f, 0.2f), new Color(0.2f, 0.7f, 0.3f),
    };

    [MenuItem("Tools/Create Runner Test")]
    static void CreateAll()
    {
        // 既にどれかがあれば上書きせず中止する
        string[] targets = { ScenePath, PanelPath, PlayerPath };
        foreach (string path in targets)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                Debug.LogWarning($"[RunnerTestCreator] 既にあるため中止しました: {path}");
                return;
            }
        }

        // 開いているシーンに未保存の変更があれば保存するか確認する(キャンセルなら中止)
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.Log("[RunnerTestCreator] キャンセルしました。");
            return;
        }

        EnsureFolder("Assets/_Sandbox", "RunnerTest");
        EnsureFolder("Assets/_Project/Prefabs", "Player");

        Material ground = CreateMaterial("M_RunnerTest_Ground", new Color(0.5f, 0.5f, 0.5f));
        Material wall = CreateMaterial("M_RunnerTest_Wall", new Color(0.3f, 0.3f, 0.35f));
        Material stripe = CreateMaterial("M_RunnerTest_Stripe", new Color(0.95f, 0.8f, 0.2f));
        Material[] memberMaterials = new Material[MemberColors.Length];
        for (int i = 0; i < MemberColors.Length; i++)
        {
            memberMaterials[i] = CreateMaterial("M_RunnerTest_Member" + (i + 1), MemberColors[i]);
        }

        GameObject panel = CreatePanelPrefab(ground, wall, stripe);
        GameObject player = CreatePlayerPrefab(memberMaterials[0]);
        CreateScene(panel, player, memberMaterials);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[RunnerTestCreator] 作成が終わりました。RunnerTest.unity を開いて再生してください。確認後、このファイルを含む Editor フォルダを削除してください。");
    }

    /// <summary>10m×幅4m×高3mの箱の廊下。原点は -X 端の床中央。カメラ側(-Z)の壁は置かない。</summary>
    static GameObject CreatePanelPrefab(Material ground, Material wall, Material stripe)
    {
        GameObject root = new GameObject("Panel_Test");

        CreateBox(root.transform, "Floor", new Vector3(5f, -0.1f, 0f), new Vector3(10f, 0.2f, 4f), ground, true);
        CreateBox(root.transform, "BackWall", new Vector3(5f, 1.5f, 2.1f), new Vector3(10f, 3f, 0.2f), wall, true);

        // 流れが見えるように、床に黄色の線を2mおきに引く
        for (int i = 0; i < 5; i++)
        {
            CreateBox(root.transform, "Stripe_" + i, new Vector3(1f + i * 2f, 0.01f, 0f), new Vector3(0.2f, 0.02f, 4f), stripe, false);
        }

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>カプセルの見た目と RunnerMember だけのプレイヤー。タグ・体力・当たり判定は付けない。</summary>
    static GameObject CreatePlayerPrefab(Material material)
    {
        GameObject root = new GameObject("RunnerPlayer");
        root.AddComponent<RunnerMember>();

        GameObject model = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        model.name = "Model";
        model.transform.SetParent(root.transform, false);
        model.transform.localPosition = new Vector3(0f, 1f, 0f);
        model.GetComponent<Renderer>().sharedMaterial = material;
        Object.DestroyImmediate(model.GetComponent<Collider>());

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PlayerPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    static void CreateScene(GameObject panel, GameObject player, Material[] memberMaterials)
    {
        EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // 列(プレイヤーはこの子に置く)
        GameObject trainObject = new GameObject("RunnerTrain");
        RunnerTrain train = trainObject.AddComponent<RunnerTrain>();
        SerializedObject trainSo = new SerializedObject(train);
        SerializedProperty members = trainSo.FindProperty("_members");
        members.arraySize = MemberCount;
        for (int i = 0; i < MemberCount; i++)
        {
            GameObject member = (GameObject)PrefabUtility.InstantiatePrefab(player);
            member.name = "Member_" + (i + 1);
            member.transform.SetParent(trainObject.transform, false);
            member.GetComponentInChildren<Renderer>().sharedMaterial = memberMaterials[i % memberMaterials.Length];
            members.GetArrayElementAtIndex(i).objectReferenceValue = member.GetComponent<RunnerMember>();
        }
        trainSo.ApplyModifiedPropertiesWithoutUndo();

        // ステージ(スタートのパネルの手前に余白を取る)
        GameObject stageObject = new GameObject("Stage");
        stageObject.transform.position = new Vector3(-LeadIn, 0f, 0f);
        StageGenerator stage = stageObject.AddComponent<StageGenerator>();
        SerializedObject stageSo = new SerializedObject(stage);
        stageSo.FindProperty("_train").objectReferenceValue = train;
        stageSo.FindProperty("_stageRoot").objectReferenceValue = stageObject.transform;
        SerializedProperty sequence = stageSo.FindProperty("_sequence");
        sequence.arraySize = PanelCount;
        for (int i = 0; i < PanelCount; i++)
        {
            sequence.GetArrayElementAtIndex(i).objectReferenceValue = panel;
        }
        stageSo.ApplyModifiedPropertiesWithoutUndo();

        // カメラ
        Camera main = Camera.main;
        if (main != null)
        {
            SideViewCamera sideView = main.gameObject.AddComponent<SideViewCamera>();
            SerializedObject cameraSo = new SerializedObject(sideView);
            cameraSo.FindProperty("_train").objectReferenceValue = train;
            cameraSo.ApplyModifiedPropertiesWithoutUndo();
        }
        else
        {
            Debug.LogWarning("[RunnerTestCreator] Main Camera が見つからないため、SideViewCamera は付けていません。");
        }

        // 確認用の操作
        GameObject driverObject = new GameObject("RunnerTestDriver");
        RunnerTestDriver driver = driverObject.AddComponent<RunnerTestDriver>();
        SerializedObject driverSo = new SerializedObject(driver);
        driverSo.FindProperty("_train").objectReferenceValue = train;
        driverSo.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);
    }

    static void CreateBox(Transform parent, string name, Vector3 position, Vector3 scale, Material material, bool hasCollider)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent, false);
        box.transform.localPosition = position;
        box.transform.localScale = scale;
        box.GetComponent<Renderer>().sharedMaterial = material;

        if (!hasCollider)
        {
            Object.DestroyImmediate(box.GetComponent<Collider>());
        }
    }

    static Material CreateMaterial(string name, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null || GraphicsSettings.currentRenderPipeline == null)
        {
            shader = Shader.Find("Standard");
        }

        Material material = new Material(shader) { color = color };
        AssetDatabase.CreateAsset(material, Folder + "/" + name + ".mat");
        return material;
    }

    static void EnsureFolder(string parent, string child)
    {
        if (!AssetDatabase.IsValidFolder(parent + "/" + child))
        {
            AssetDatabase.CreateFolder(parent, child);
        }
    }
}
