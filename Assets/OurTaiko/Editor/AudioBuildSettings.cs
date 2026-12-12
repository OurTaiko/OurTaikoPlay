using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// What a player build needs of the native audio backend (BASS): the checks that fail a build
    /// which could not play, and the import settings of its plugins and of the game's clips.
    /// </summary>
    public sealed class AudioBuildSettings : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;
        public void OnPreprocessBuild(BuildReport report)
        {
            LinuxPlayerAudioOutput.Validate(report.summary.platform);
            if (report.summary.platform == BuildTarget.StandaloneWindows)
                throw new BuildFailedException("The supplied BASS Windows libraries are x64. Select Windows x86_64.");
            Configure();
        }

        /// <summary>
        /// Adds the scripting defines the target's player needs for BASS: __STATIC_LINKING__ on iOS,
        /// where ManagedBass's BassMix then calls the framework linked into the app ("__Internal").
        /// Every player build passes its options through here (PlayerBuilds.Build and the Build
        /// window's handler in PlayerBranding). The define is not a Player Settings symbol: those
        /// are the Editor's own as well while iOS is the active target, and the Editor, which loads
        /// libbassmix by name, then looked for the mixer's functions in its own process and every
        /// call threw EntryPointNotFoundException.
        /// </summary>
        public static void AddPlayerDefines(ref BuildPlayerOptions options)
        {
            if (options.target != BuildTarget.iOS) return;
            var defines = new System.Collections.Generic.List<string>(options.extraScriptingDefines ?? Array.Empty<string>());
            if (!defines.Contains("__STATIC_LINKING__")) defines.Add("__STATIC_LINKING__");
            options.extraScriptingDefines = defines.ToArray();
        }

        /// <summary>
        /// Enables each BASS plugin under Assets/Plugins/Un4seen.Bass only for the platform and CPU
        /// its folder names, and sets every AudioClip under Assets/OurTaiko to compressed in memory
        /// without preloading. Runs before every player build (OnPreprocessBuild).
        /// </summary>
        public static void Configure()
        {
            foreach (var path in AssetDatabase.GetAllAssetPaths())
            {
                if (!path.StartsWith("Assets/Plugins/Un4seen.Bass/", StringComparison.Ordinal)) continue;
                if (!(AssetImporter.GetAtPath(path) is PluginImporter plugin)) continue;
                // Nested files in xcframeworks are handled by the framework importer.
                if (path.Contains(".xcframework/")) continue;
                plugin.SetCompatibleWithAnyPlatform(false);
                plugin.SetCompatibleWithEditor(false);
                foreach (var target in new[] { BuildTarget.StandaloneOSX, BuildTarget.StandaloneLinux64,
                    BuildTarget.StandaloneWindows, BuildTarget.StandaloneWindows64, BuildTarget.Android, BuildTarget.iOS, BuildTarget.WebGL })
                    plugin.SetCompatibleWithPlatform(target, false);
                if (path.Contains("/macOS/"))
                {
                    plugin.SetCompatibleWithEditor(true); plugin.SetEditorData("OS", "OSX"); plugin.SetEditorData("CPU", "AnyCPU");
                    plugin.SetCompatibleWithPlatform(BuildTarget.StandaloneOSX, true);
                    plugin.SetPlatformData(BuildTarget.StandaloneOSX, "CPU", "AnyCPU");
                }
                else if (path.Contains("/Windows/"))
                {
                    plugin.SetCompatibleWithEditor(true); plugin.SetEditorData("OS", "Windows"); plugin.SetEditorData("CPU", "x86_64");
                    plugin.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, true);
                    plugin.SetPlatformData(BuildTarget.StandaloneWindows64, "CPU", "x86_64");
                }
                else if (path.Contains("/Linux/"))
                {
                    plugin.SetCompatibleWithEditor(true); plugin.SetEditorData("OS", "Linux"); plugin.SetEditorData("CPU", "x86_64");
                    plugin.SetCompatibleWithPlatform(BuildTarget.StandaloneLinux64, true);
                    plugin.SetPlatformData(BuildTarget.StandaloneLinux64, "CPU", "x86_64");
                }
                else if (path.Contains("/Android/"))
                {
                    plugin.SetCompatibleWithPlatform(BuildTarget.Android, true);
                    string arch = path.Contains("/arm64-v8a/") ? "ARM64" : path.Contains("/armeabi-v7a/") ? "ARMv7" : path.Contains("/x86_64/") ? "x86_64" : "x86";
                    plugin.SetPlatformData(BuildTarget.Android, "CPU", arch);
                }
                else if (path.EndsWith(".xcframework", StringComparison.Ordinal))
                {
                    plugin.SetCompatibleWithPlatform(BuildTarget.iOS, true);
                    plugin.SetPlatformData(BuildTarget.iOS, "AddToEmbeddedBinaries", "true");
                }
                plugin.SaveAndReimport();
            }
            // Native playback reads the original file. Unity clips remain unloaded metadata/reference keys.
            foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/OurTaiko" }))
            {
                var importer = AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid)) as AudioImporter;
                if (importer == null) continue;
                var settings = importer.defaultSampleSettings;
                if (settings.loadType == AudioClipLoadType.CompressedInMemory && !settings.preloadAudioData) continue;
                settings.loadType = AudioClipLoadType.CompressedInMemory;
                settings.preloadAudioData = false;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
            }
        }
#if UNITY_IOS
        /// <summary>
        /// Gives the exported Xcode project's targets the Frameworks run path and links libc++ into
        /// UnityFramework.
        /// </summary>
        [UnityEditor.Callbacks.PostProcessBuild(45)]
        static void ConfigureIos(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;
            var project = new UnityEditor.iOS.Xcode.PBXProject();
            string file = UnityEditor.iOS.Xcode.PBXProject.GetPBXProjectPath(path);
            project.ReadFromFile(file);
            foreach (string id in new[] { project.GetUnityMainTargetGuid(), project.GetUnityFrameworkTargetGuid() })
                project.AddBuildProperty(id, "LD_RUNPATH_SEARCH_PATHS", "@executable_path/Frameworks");
            // A .tbd is a system library, not a System/Library/Frameworks bundle.
            string cpp = project.AddFile("usr/lib/libc++.tbd", "Frameworks/libc++.tbd", UnityEditor.iOS.Xcode.PBXSourceTree.Sdk);
            project.AddFileToBuild(project.GetUnityFrameworkTargetGuid(), cpp);
            project.WriteToFile(file);
        }
#endif
    }
}
