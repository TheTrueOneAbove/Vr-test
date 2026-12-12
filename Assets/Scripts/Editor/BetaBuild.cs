using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRHorror.EditorTools
{
    /// <summary>Menu "Beta": one-click Quest settings + APK build. BuildQuestCI is what GitHub Actions calls.</summary>
    public static class BetaBuild
    {
        const string ScenePath = "Assets/Scenes/Beta.unity";

        [MenuItem("Beta/1. Configure project for Quest")]
        public static void Configure()
        {
            PlayerSettings.productName = "VR Horror Beta";
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.vrhorror.beta");
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.colorSpace = ColorSpace.Gamma;                 // cheapest on Quest with the Mobile shaders we use
            PlayerSettings.gpuSkinning = true;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.Android, ManagedStrippingLevel.Low); // we use reflection in BetaBootstrap
            if (int.TryParse(System.Environment.GetEnvironmentVariable("GITHUB_RUN_NUMBER"), out int run)) PlayerSettings.Android.bundleVersionCode = run;

            int cur = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.antiAliasing = 4;
                QualitySettings.shadows = ShadowQuality.Disable;
                QualitySettings.skinWeights = SkinWeights.TwoBones;
                QualitySettings.vSyncCount = 0;
                QualitySettings.pixelLightCount = 1;
                QualitySettings.realtimeReflectionProbes = false;
                QualitySettings.softParticles = false;
            }
            QualitySettings.SetQualityLevel(cur, false);

            // shaders that are only reached through Shader.Find must be forced into the build
            var gs = new SerializedObject(AssetDatabase.LoadAssetAtPath<Object>("ProjectSettings/GraphicsSettings.asset"));
            var list = gs.FindProperty("m_AlwaysIncludedShaders");
            foreach (string n in new[] { "Mobile/Diffuse", "Unlit/Color", "Sprites/Default", "Standard" })
            {
                Shader sh = Shader.Find(n);
                if (sh == null) continue;
                bool have = false;
                for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == sh) have = true;
                if (have) continue;
                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = sh;
            }
            gs.ApplyModifiedProperties();

            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory("Assets/Scenes");
                EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single), ScenePath); // BetaBootstrap fills it at runtime
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("[Beta] Quest settings applied. Make sure XR Plug-in Management > Android > OpenXR (+ Meta Quest Support) is ticked once.");
        }

        [MenuItem("Beta/2. Build Quest APK")]
        public static void BuildQuest() => Build("Builds/VRHorrorBeta.apk");

        public static void BuildQuestCI() => Build("build/Android/VRHorrorBeta.apk");

        static void Build(string path)
        {
            Configure();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath }, locationPathName = path, target = BuildTarget.Android, options = BuildOptions.None,
            });
            Debug.Log("[Beta] Build " + report.summary.result + " -> " + path);
            if (report.summary.result != BuildResult.Succeeded && Application.isBatchMode) EditorApplication.Exit(1);
        }
    }
}
