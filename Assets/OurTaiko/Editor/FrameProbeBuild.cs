using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// The Player that measures a play's frame times (Tests/Player/ClearFrameTimeProbe): normal
    /// builds never define OURTAIKO_FRAME_PROBE.
    /// </summary>
    public static class FrameProbeBuild
    {
        /// <summary>
        /// Builds a development Player of the active target, with OURTAIKO_FRAME_PROBE defined, to
        /// the path given by -customBuildPath. Started with -frameProbe &lt;config.json&gt; it runs the
        /// probe; without it, it is the game. The preloaded assets are put back either way.
        /// </summary>
        public static void Build()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-customBuildPath");
            if (index < 0 || index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
                throw new ArgumentException("-customBuildPath is required: the probe's Player is kept apart from the game's builds");
            var target = EditorUserBuildSettings.activeBuildTarget;
            PlayerBuilds.ConfigurePlatforms();
            var preloaded = PlayerSettings.GetPreloadedAssets();
            try
            {
                var player = new BuildPlayerOptions
                {
                    scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                    target = target, locationPathName = args[index + 1],
                    options = BuildOptions.Development | BuildOptions.CompressWithLz4HC,
                    extraScriptingDefines = new[] { "OURTAIKO_FRAME_PROBE" }
                };
                AudioBuildSettings.AddPlayerDefines(ref player);
                var report = BuildPipeline.BuildPlayer(player);
                if (report.summary.result != BuildResult.Succeeded) throw new Exception("The frame probe build failed: " + report.summary.result);
                Debug.Log("FRAME PROBE BUILD: " + args[index + 1]);
            }
            finally
            {
                PlayerSettings.SetPreloadedAssets(preloaded);
                AudioAssetBuild.Cleanup();
                AssetDatabase.SaveAssets();
            }
        }
    }
}
