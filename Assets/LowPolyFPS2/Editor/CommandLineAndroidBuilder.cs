using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

public static class CommandLineAndroidBuilder
{
    const string DefaultOutputPath = "Builds/YedaoWar-latest.apk";

    public static void Build()
    {
        string configuredOutput = Environment.GetEnvironmentVariable("YEDAOWAR_BUILD_OUTPUT");
        string outputPath = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredOutput)
            ? DefaultOutputPath
            : configuredOutput);

        string outputDirectory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDirectory))
            Directory.CreateDirectory(outputDirectory);

        string[] scenes = EditorBuildSettings.scenes
            .Where(scene => scene.enabled)
            .Select(scene => scene.path)
            .ToArray();

        if (scenes.Length == 0)
            throw new BuildFailedException("No enabled scenes are configured in Build Settings.");

        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = outputPath,
            target = BuildTarget.Android,
            options = BuildOptions.None
        });

        BuildSummary summary = report.summary;
        if (summary.result != BuildResult.Succeeded)
            throw new BuildFailedException(
                $"Android build failed: {summary.result}, errors={summary.totalErrors}, warnings={summary.totalWarnings}");

        UnityEngine.Debug.Log(
            $"YedaoWar Android build succeeded: {outputPath}, bytes={summary.totalSize}, warnings={summary.totalWarnings}");
    }
}
