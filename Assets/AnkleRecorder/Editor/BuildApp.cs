using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
#if UNITY_IOS
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
#endif
namespace AnkleRecorder.Editor
{
    public static class BuildApp
    {
        [InitializeOnLoadMethod]
        static void EnsureScene() { EditorApplication.delayCall += () => { if (!File.Exists("Assets/AnkleRecorder/Scenes/Main.unity")) CreateScene(); }; }
        [MenuItem("Ankle Recorder/Create Main Scene")]
        public static void CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Directory.CreateDirectory("Assets/AnkleRecorder/Scenes");
            EditorSceneManager.SaveScene(scene, "Assets/AnkleRecorder/Scenes/Main.unity");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scene.path, true) };
            PlayerSettings.companyName = "Research"; PlayerSettings.productName = "Ankle Recorder";
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.iOS, "jp.research.anklerecorder");
            PlayerSettings.iOS.targetOSVersionString = "17.0";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
        }
        [MenuItem("Ankle Recorder/Export iOS")]
        public static void Export()
        {
            CreateScene();
            var result = BuildPipeline.BuildPlayer(EditorBuildSettings.scenes, "Builds/iOS", BuildTarget.iOS, BuildOptions.None);
            if (result.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) throw new System.Exception("iOS export failed");
        }
#if UNITY_IOS
        [PostProcessBuild(100)]
        public static void Configure(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;
            var plist = new PlistDocument(); string file = Path.Combine(path, "Info.plist"); plist.ReadFromFile(file);
            plist.root.SetString("NSBluetoothAlwaysUsageDescription", "左右の足首のmocopiに接続し、走行時のセンサーデータを記録します。");
            plist.root.SetBoolean("UIFileSharingEnabled", true); plist.root.SetBoolean("LSSupportsOpeningDocumentsInPlace", true);
            plist.WriteToFile(file);
            string pbx = PBXProject.GetPBXProjectPath(path); var project = new PBXProject(); project.ReadFromFile(pbx);
            project.AddFrameworkToProject(project.GetUnityFrameworkTargetGuid(), "CoreBluetooth.framework", false);
            project.WriteToFile(pbx);
        }
#endif
    }
}
