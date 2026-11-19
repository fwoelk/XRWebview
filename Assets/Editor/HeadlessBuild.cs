using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

/// <summary>
/// Batch-mode development build for the Quest:
/// <c>Unity -batchmode -nographics -buildTarget Android -projectPath "$PWD" -executeMethod HeadlessBuild.Android -output Builds/xrwebview.apk</c>.
/// </summary>
public static class HeadlessBuild
{
    public static void Android()
    {
        var output = ArgAfter("-output") ?? "Builds/xrwebview.apk";
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            locationPathName = output,
            target = BuildTarget.Android,
            options = BuildOptions.Development,
        });
        EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }

    static string ArgAfter(string name)
    {
        var args = System.Environment.GetCommandLineArgs();
        var i = System.Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
