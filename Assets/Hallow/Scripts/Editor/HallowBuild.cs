using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Hallow.EditorTools
{
    /// <summary>Windows build. Menu: Hallow > Build Windows.
    /// Batch: -executeMethod Hallow.EditorTools.HallowBuild.BuildWindows</summary>
    public static class HallowBuild
    {
        public const string Output = "Builds/Windows/Hallow.exe";

        [MenuItem("Hallow/Build Windows")]
        public static void BuildWindows()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Output)!);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { HallowSetup.MenuScenePath, HallowSetup.CampusScenePath },
                locationPathName = Output,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            var s = report.summary;
            Debug.Log($"[HallowBuild] {s.result} size={s.totalSize / (1024 * 1024)} MB time={s.totalTime} errors={s.totalErrors} -> {Output}");
            if (Application.isBatchMode && s.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }
    }
}
