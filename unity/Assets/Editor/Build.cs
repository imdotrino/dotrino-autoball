using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Autoball.Client
{
    // Build por línea de comandos:
    //   Unity -batchmode -quit -projectPath unity -executeMethod Autoball.Client.Build.Linux
    public static class Build
    {
        const string ScenePath = "Assets/Scenes/Main.unity";

        public static void Linux() => Player(BuildTarget.StandaloneLinux64, "../build/linux/autoball.x86_64");
        public static void Windows() => Player(BuildTarget.StandaloneWindows64, "../build/windows/autoball.exe");

        static void Player(BuildTarget target, string output)
        {
            EnsureScene();
            PlayerSettings.companyName = "Dotrino";
            PlayerSettings.productName = "Autoball";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;   // dos ventanas en la misma máquina
            var shaders = new[] { Shader.Find("Autoball/VoxelLit") };
            if (shaders[0] == null) throw new Exception("shader Autoball/VoxelLit not found");

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = output,
                target = target,
                options = BuildOptions.None,
            });
            Debug.Log($"build {target}: {report.summary.result}, {report.summary.totalErrors} errors, {report.summary.totalSize} bytes");
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                EditorApplication.Exit(1);
        }

        static void EnsureScene()
        {
            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }
}
