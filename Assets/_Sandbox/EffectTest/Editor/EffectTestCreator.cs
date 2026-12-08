using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// #59 確認用のシーン・プレハブ・アニメを一括作成するエディタ拡張。
/// 作成後に Unity 上でこのファイルを含む Editor フォルダを削除し、PR には含めない。
/// </summary>
public static class EffectTestCreator
{
    const string Folder = "Assets/_Sandbox/EffectTest";
    const string ScenePath = Folder + "/EffectTest.unity";
    const string MaterialPath = Folder + "/M_EffectTest_Particle.mat";
    const string ClipPath = Folder + "/EffectTest_Pulse.anim";
    const string ControllerPath = Folder + "/EffectTest.controller";
    const string SparkPath = Folder + "/Effect_Spark.prefab";
    const string PulsePath = Folder + "/Effect_Pulse.prefab";

    [MenuItem("Tools/Create Effect Test")]
    static void CreateAll()
    {
        // 既にどれかがあれば上書きせず中止する
        string[] targets = { ScenePath, MaterialPath, ClipPath, ControllerPath, SparkPath, PulsePath };
        foreach (string path in targets)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                Debug.LogWarning($"[EffectTestCreator] 既にあるため中止しました: {path}");
                return;
            }
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.Log("[EffectTestCreator] キャンセルしました。");
            return;
        }

        Material material = CreateParticleMaterial();
        AnimatorController controller = CreateController();
        GameObject spark = CreateSparkPrefab(material);
        GameObject pulse = CreatePulsePrefab(controller);
        CreateScene(spark, pulse, controller);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[EffectTestCreator] 作成が終わりました。EffectTest.unity を開いて再生し、キー1〜4を押してください。");
    }

    static Material CreateParticleMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
        {
            shader = Shader.Find("Sprites/Default");
        }
        Material material = new Material(shader);
        material.color = new Color(1f, 0.8f, 0.2f);
        AssetDatabase.CreateAsset(material, MaterialPath);
        return material;
    }

    /// <summary>トリガー「Play」で拡大縮小する仮のアニメ。</summary>
    static AnimatorController CreateController()
    {
        AnimationClip clip = new AnimationClip { name = "EffectTest_Pulse" };
        AnimationCurve curve = new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(0.3f, 1.8f), new Keyframe(0.6f, 1f));
        clip.SetCurve("", typeof(Transform), "localScale.x", curve);
        clip.SetCurve("", typeof(Transform), "localScale.y", curve);
        clip.SetCurve("", typeof(Transform), "localScale.z", curve);
        AssetDatabase.CreateAsset(clip, ClipPath);

        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        controller.AddParameter("Play", AnimatorControllerParameterType.Trigger);
        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        AnimatorState idle = machine.AddState("Idle");
        AnimatorState pulse = machine.AddState("Pulse");
        pulse.motion = clip;
        machine.defaultState = idle;

        AnimatorStateTransition toPulse = idle.AddTransition(pulse);
        toPulse.hasExitTime = false;
        toPulse.duration = 0f;
        toPulse.AddCondition(AnimatorConditionMode.If, 0f, "Play");

        AnimatorStateTransition back = pulse.AddTransition(idle);
        back.hasExitTime = true;
        back.exitTime = 1f;
        back.duration = 0f;
        return controller;
    }

    /// <summary>パーティクルだけの演出（終了を待って消える）。</summary>
    static GameObject CreateSparkPrefab(Material material)
    {
        GameObject root = new GameObject("Effect_Spark");
        ParticleSystem particles = root.AddComponent<ParticleSystem>();
        var main = particles.main;
        main.duration = 1f;
        main.loop = false;
        main.startLifetime = 0.8f;
        main.startSpeed = 3f;
        main.startSize = 0.2f;
        var emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 30) });
        var shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.1f;
        root.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;

        root.AddComponent<EffectLifetime>();
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, SparkPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>Animator付きの演出（生成時にトリガーを引き、時間で消える）。</summary>
    static GameObject CreatePulsePrefab(AnimatorController controller)
    {
        GameObject root = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        root.name = "Effect_Pulse";
        Object.DestroyImmediate(root.GetComponent<Collider>());
        root.transform.localScale = Vector3.one * 0.5f;
        root.AddComponent<Animator>().runtimeAnimatorController = controller;

        EffectLifetime lifetime = root.AddComponent<EffectLifetime>();
        SerializedObject serialized = new SerializedObject(lifetime);
        serialized.FindProperty("_lifetime").floatValue = 1f;
        serialized.FindProperty("_startTrigger").stringValue = "Play";
        serialized.ApplyModifiedPropertiesWithoutUndo();

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PulsePath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    static void CreateScene(GameObject spark, GameObject pulse, AnimatorController controller)
    {
        EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        Camera camera = Camera.main;
        if (camera != null)
        {
            camera.transform.SetPositionAndRotation(new Vector3(0f, 2f, -9f), Quaternion.identity);
        }

        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Ground";
        ground.transform.localScale = new Vector3(2f, 1f, 2f);

        GameObject follow = GameObject.CreatePrimitive(PrimitiveType.Cube);
        follow.name = "FollowTarget";
        follow.transform.position = new Vector3(0f, 0.5f, 2f);

        GameObject existing = GameObject.CreatePrimitive(PrimitiveType.Cube);
        existing.name = "ExistingAnimatorObject";
        existing.transform.position = new Vector3(0f, 0.5f, -2f);
        Animator existingAnimator = existing.AddComponent<Animator>();
        existingAnimator.runtimeAnimatorController = controller;

        GameObject runnerObject = new GameObject("EffectTestRunner");
        EffectTestRunner runner = runnerObject.AddComponent<EffectTestRunner>();
        SerializedObject serialized = new SerializedObject(runner);
        serialized.FindProperty("_particlePrefab").objectReferenceValue = spark;
        serialized.FindProperty("_animatedPrefab").objectReferenceValue = pulse;
        serialized.FindProperty("_followTarget").objectReferenceValue = follow.transform;
        serialized.FindProperty("_existingAnimator").objectReferenceValue = existingAnimator;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), ScenePath);
    }
}
