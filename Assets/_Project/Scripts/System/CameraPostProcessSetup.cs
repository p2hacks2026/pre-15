using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// メインカメラのポストプロセスと FXAA を起動時に有効にする（#215）。
/// シーンを編集せずに画面の質感をそろえるため、値は URP アセットの既定 Volume Profile から読み込まれる。
/// UI は Screen Space - Overlay なので影響を受けない。
/// </summary>
public static class CameraPostProcessSetup
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Initialize()
    {
        // ドメインリロードを無効にした Play でも二重登録しないよう、いったん外してから登録する。
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        ApplyToMainCamera();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => ApplyToMainCamera();

    private static void ApplyToMainCamera()
    {
        Camera camera = Camera.main;
        if (camera == null) return;

        UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
    }
}
