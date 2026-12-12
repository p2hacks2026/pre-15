using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ShaderTest
{
    /// <summary>
    /// Play中のGameビューを解像度そのままでPNG保存する一時ツール（#215）。保存先はGit管理外のRecordings/。
    /// </summary>
    internal static class GameViewCaptureMenu
    {
        private const string MenuPath = "Tools/ShaderTest/Gameビューを撮影 _F9";
        private const string CaptureFolder = "Recordings/Issue215";

        [MenuItem(MenuPath)]
        private static void CaptureGameView()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Gameビューの撮影はPlay中に行ってください。");
                return;
            }

            string path = BuildCapturePath();
            // 書き出しはフレーム末に行われるため、ここでは保存予定のパスだけを記録する。
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log($"[#215 撮影] {path}");
        }

        // プロジェクト直下のRecordings/Issue215/に、日時をファイル名にした保存先を作る。
        private static string BuildCapturePath()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string folder = Path.Combine(projectRoot, CaptureFolder);
            Directory.CreateDirectory(folder);
            string fileName = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
            return Path.Combine(folder, fileName);
        }
    }
}
