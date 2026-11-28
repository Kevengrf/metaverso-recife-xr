using UnityEngine;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using System.IO;

namespace RecifeVR.Editor
{
    public static class RecifeVRBuildScript
    {
        [MenuItem("RecifeVR 1:1/Build APK para Meta Quest 3S")]
        public static void BuildAndroidAPK()
        {
            Debug.Log("[RecifeVR Build] Iniciando configuração e build do APK para Meta Quest 3S...");

            // 0. Garantir configuração OpenXR / Meta Quest ativa
            XRSetupHelper.ConfigureOpenXRForQuest();

            // 1. Configurar SDK, NDK e JDK apontando para os caminhos instalados no PlaybackEngines
            string editorApp = EditorApplication.applicationPath;
            string editorDir = Path.GetDirectoryName(Path.GetDirectoryName(editorApp));
            string androidPlayer = Path.Combine(editorDir, "PlaybackEngines", "AndroidPlayer");
            string sdkPath = Path.Combine(androidPlayer, "SDK");
            string ndkPath = Path.Combine(androidPlayer, "NDK");
            string jdkPath = Path.Combine(androidPlayer, "OpenJDK");

            if (Directory.Exists(sdkPath))
            {
                EditorPrefs.SetString("AndroidSdkRoot", sdkPath);
                Debug.Log($"[RecifeVR Build] AndroidSdkRoot definido para: {sdkPath}");
            }
            if (Directory.Exists(ndkPath))
            {
                EditorPrefs.SetString("AndroidNdkRootR27", ndkPath);
                EditorPrefs.SetString("AndroidNdkRoot", ndkPath);
                Debug.Log($"[RecifeVR Build] AndroidNdkRoot definido para: {ndkPath}");
            }
            if (Directory.Exists(jdkPath))
            {
                EditorPrefs.SetString("JdkPath", jdkPath);
                Debug.Log($"[RecifeVR Build] JdkPath definido para: {jdkPath}");
            }

            // 2. Configurações do Player Android
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.comunidadeiv.recifevr");
            PlayerSettings.productName = "Recife Marco Zero VR";
            PlayerSettings.companyName = "Comunidade IV";
            PlayerSettings.bundleVersion = "1.0.0";
            PlayerSettings.Android.bundleVersionCode = 1;

            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;

            PlayerSettings.colorSpace = ColorSpace.Linear;

            // 3. Local de saída do APK
            string buildFolder = Path.Combine(Directory.GetCurrentDirectory(), "Builds", "Android");
            Directory.CreateDirectory(buildFolder);
            string apkPath = Path.Combine(buildFolder, "RecifeMarcoZeroVR.apk");

            string[] scenes = new string[] { "Assets/Scenes/RecifeMarcoZeroVR.unity" };

            BuildPlayerOptions buildPlayerOptions = new BuildPlayerOptions();
            buildPlayerOptions.scenes = scenes;
            buildPlayerOptions.locationPathName = apkPath;
            buildPlayerOptions.target = BuildTarget.Android;
            buildPlayerOptions.targetGroup = BuildTargetGroup.Android;
            buildPlayerOptions.options = BuildOptions.None;

            Debug.Log($"[RecifeVR Build] Compilando APK em: {apkPath}...");
            BuildReport report = BuildPipeline.BuildPlayer(buildPlayerOptions);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[RecifeVR Build] SUCESSO! APK compilado com sucesso ({summary.totalSize / (1024 * 1024):F1} MB) em: {apkPath}");
            }
            else
            {
                Debug.LogError($"[RecifeVR Build] FALHA no build: {summary.result}. Total de erros: {summary.totalErrors}");
            }
        }

        [MenuItem("RecifeVR 1:1/Build Windows (.EXE) no Desktop")]
        public static void BuildWindowsEXE()
        {
            Debug.Log("[RecifeVR Build] Iniciando build Windows 64-bit (.EXE) para o Desktop...");

            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
            {
                Debug.LogError("[RecifeVR Build] Módulo Windows Build Support (Mono) não está instalado nesta versão do Unity.");
                return;
            }

            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.productName = "Recife Marco Zero VR";
            PlayerSettings.companyName = "Comunidade IV";
            PlayerSettings.bundleVersion = "1.0.0";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.resizableWindow = true;

            string desktop = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop);
            string outFolder = Path.Combine(desktop, "RecifeMarcoZeroVR_Windows");
            Directory.CreateDirectory(outFolder);
            string exePath = Path.Combine(outFolder, "RecifeMarcoZeroVR.exe");

            string[] scenes = new string[] { "Assets/Scenes/RecifeMarcoZeroVR.unity" };
            var opts = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = exePath,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(opts);
            BuildSummary summary = report.summary;
            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[RecifeVR Build] SUCESSO! Windows .EXE gerado ({summary.totalSize / (1024 * 1024):F1} MB) em: {exePath}");
            }
            else
            {
                Debug.LogError($"[RecifeVR Build] FALHA no build Windows .EXE: {summary.result}. Erros: {summary.totalErrors}");
            }
        }
    }
}
