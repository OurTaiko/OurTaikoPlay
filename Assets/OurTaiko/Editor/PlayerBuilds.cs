using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Builds the players: the OurTaiko/Build menus queue their targets, and the Build* methods
    /// build the active target in batch mode.
    /// Menus survive platform/domain reloads; batch builds select -buildTarget before executeMethod.
    /// </summary>
    [InitializeOnLoad]
    public static class PlayerBuilds
    {
        public const string MobileIdentifier = "org.ourtaiko.play";
        const string PendingKey = "OurTaiko.PlayerBuilds.Pending";
        static bool building;
        static readonly double loadedAt;

        /// <summary>The queued targets and which is next, kept in SessionState (PendingKey) across domain reloads.</summary>
        [Serializable]
        sealed class QueueState { public BuildTarget[] targets; public int next; }

        /// <summary>What Builds/build-status.json and Builds/Reports/&lt;target>.json hold.</summary>
        [Serializable]
        sealed class Result
        {
            public string platform, status, output, timestamp, message;
            public int errors, warnings;
            public long bytes;
            public double seconds;
        }

        static PlayerBuilds()
        {
            loadedAt = EditorApplication.timeSinceStartup;
            EditorApplication.update += ResumeQueue;
        }

/// <summary>
/// The player settings every build is made with: name and icons, the mobile identifier,
/// Mono on desktop and IL2CPP with low stripping on phones, Android ARM64, landscape only.
/// </summary>
        [MenuItem("OurTaiko/Build/Configure Platforms")]
        public static void ConfigurePlatforms()
        {
            PlayerBranding.Configure();
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, MobileIdentifier);
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, MobileIdentifier);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, ManagedStrippingLevel.Low);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.iOS, ManagedStrippingLevel.Low);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
            AssetDatabase.SaveAssets();
        }

        [MenuItem("OurTaiko/Build/All Platforms")]
        public static void QueueAll() => Enqueue(BuildTarget.StandaloneOSX, BuildTarget.StandaloneWindows64, BuildTarget.Android, BuildTarget.iOS);
        [MenuItem("OurTaiko/Build/macOS Universal")]
        public static void QueueMacOS() => Enqueue(BuildTarget.StandaloneOSX);
        [MenuItem("OurTaiko/Build/Windows x64")]
        public static void QueueWindows() => Enqueue(BuildTarget.StandaloneWindows64);
        [MenuItem("OurTaiko/Build/Android ARM64 APK")]
        public static void QueueAndroid() => Enqueue(BuildTarget.Android);
        [MenuItem("OurTaiko/Build/iOS Xcode Project")]
        public static void QueueIOS() => Enqueue(BuildTarget.iOS);

        public static void BuildMacOS() => Build(BuildTarget.StandaloneOSX);
        public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64);
        public static void BuildLinux() => Build(BuildTarget.StandaloneLinux64);
        public static void BuildAndroid() => Build(BuildTarget.Android);
        public static void BuildIOS() => Build(BuildTarget.iOS);

/// <summary>
/// Queues the targets for ResumeQueue. Refuses while another queue is pending, during a play,
/// or without a target's build module; does nothing when the user keeps unsaved scenes open.
/// </summary>
        static void Enqueue(params BuildTarget[] targets)
        {
            if (building || SessionState.GetString(PendingKey, "") != "")
                throw new InvalidOperationException("An OurTaiko build is already queued.");
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play mode before building.");
            // Do not silently discard or save authored scene edits when switching platforms.
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            foreach (var target in targets) CheckModule(target);
            ConfigurePlatforms();
            SessionState.SetString(PendingKey, JsonUtility.ToJson(new QueueState { targets = targets }));
            WriteStatus(new Result { status = "Queued", platform = targets[0].ToString() });
        }

/// <summary>
/// Editor update: once the Editor is idle, switches to the next queued target (the reload
/// that follows comes back here) or builds it. A failure drops the rest of the queue.
/// </summary>
        static void ResumeQueue()
        {
            if (building || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.timeSinceStartup - loadedAt < 2) return;
            string pending = SessionState.GetString(PendingKey, "");
            if (pending == "") return;
            var queue = JsonUtility.FromJson<QueueState>(pending);
            try
            {
                if (EditorUtility.scriptCompilationFailed) throw new BuildFailedException("Platform scripts failed to compile.");
                var target = queue.targets[queue.next];
                if (EditorUserBuildSettings.activeBuildTarget != target)
                {
                    WriteStatus(new Result { status = "Switching", platform = target.ToString() });
                    if (!EditorUserBuildSettings.SwitchActiveBuildTargetAsync(BuildPipeline.GetBuildTargetGroup(target), target))
                        throw new BuildFailedException("Could not switch to " + target);
                    return;
                }
                building = true;
                Build(target);
                queue.next++;
                SessionState.SetString(PendingKey, queue.next == queue.targets.Length ? "" : JsonUtility.ToJson(queue));
            }
            catch (Exception error)
            {
                SessionState.EraseString(PendingKey);
                WriteStatus(new Result { status = "Failed", platform = queue.targets[queue.next].ToString(), message = error.ToString() });
                Debug.LogException(error);
            }
            finally { building = false; }
        }

        public static string OutputPath(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.StandaloneOSX: return "Builds/macOS/OurTaikoPlay.app";
                case BuildTarget.StandaloneWindows64: return "Builds/Windows/OurTaikoPlay.exe";
                case BuildTarget.StandaloneLinux64: return "Builds/Linux/OurTaikoPlay.x86_64";
                case BuildTarget.Android: return "Builds/Android/OurTaikoPlay.apk";
                case BuildTarget.iOS: return "Builds/iOS";
                default: throw new ArgumentOutOfRangeException(nameof(target));
            }
        }

        static void CheckModule(BuildTarget target)
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildPipeline.GetBuildTargetGroup(target), target))
                throw new BuildFailedException("Install the Unity " + Application.unityVersion + " build module for " + target + ".");
        }

/// <summary>
/// Builds the active target to -customBuildPath, else OutputPath, from the enabled scenes.
/// Its progress goes to Builds/build-status.json and its result to
/// Builds/Reports/&lt;target>.json; a build that did not succeed throws. The preloaded assets and
/// the iOS build number are put back either way.
/// </summary>
        static void Build(BuildTarget target)
        {
            CheckModule(target);
            if (EditorUserBuildSettings.activeBuildTarget != target)
                throw new BuildFailedException("Select " + target + " first. In batch mode pass -buildTarget; in the Editor use OurTaiko/Build.");
            ConfigurePlatforms();
            ApplyCommandLine(target);
#if UNITY_STANDALONE_OSX
            // This API lives in the macOS module; other Editor hosts need not install it.
            if (target == BuildTarget.StandaloneOSX)
                UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.x64ARM64;
#endif
            if (target == BuildTarget.Android)
            {
                EditorUserBuildSettings.buildAppBundle = false;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            }
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            // The player starts on the Presented card, which leads to Entry.
            if (scenes.Length < 2 || scenes[0] != "Assets/Scenes/Presented.unity" || scenes[1] != "Assets/Scenes/Entry.unity")
                throw new BuildFailedException("Enabled scenes must start with Presented, then Entry.");
            string customPath = Argument("-customBuildPath");
            string output = Path.GetFullPath(customPath ?? OutputPath(target));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            WriteStatus(new Result { status = "Building", platform = target.ToString(), output = output });
            var preloaded = PlayerSettings.GetPreloadedAssets();
            string savedBuildNumber = PlayerSettings.iOS.buildNumber;
            using var unityAudio = new LinuxPlayerAudioOutput(target);
            try
            {
                // The iOS build number is the commit count; it applies to this export only.
                string buildNumber = target == BuildTarget.iOS ? CommitCount() : null;
                if (buildNumber != null) PlayerSettings.iOS.buildNumber = buildNumber;
                var options = BuildOptions.CompressWithLz4HC;
#if UNITY_IOS
                using var export = target == BuildTarget.iOS ? IosProjectBranding.Export(output) : null;
                if (export?.Appending == true) options |= BuildOptions.AcceptExternalModificationsToPlayer;
#endif
                var player = new BuildPlayerOptions
                {
                    scenes = scenes, target = target, locationPathName = output,
                    options = options
                };
                AudioBuildSettings.AddPlayerDefines(ref player);
                var report = BuildPipeline.BuildPlayer(player);
                var summary = report.summary;
                var result = new Result
                {
                    platform = target.ToString(), status = summary.result.ToString(), output = output,
                    errors = (int)summary.totalErrors, warnings = (int)summary.totalWarnings,
                    bytes = (long)summary.totalSize, seconds = summary.totalTime.TotalSeconds,
                    message = string.Join("\n", report.steps.SelectMany(s => s.messages)
                        .Where(m => m.type == LogType.Error || m.type == LogType.Exception).Select(m => m.content))
                };
                WriteStatus(result);
                Directory.CreateDirectory("Builds/Reports");
                File.WriteAllText("Builds/Reports/" + target + ".json", JsonUtility.ToJson(result, true));
                if (summary.result != BuildResult.Succeeded) throw new BuildFailedException(result.message);
#if UNITY_IOS
                // An appended Xcode project keeps its Info.plist, so write the number there as well.
                if (buildNumber != null) SetPlistBuildNumber(Path.Combine(output, "Info.plist"), buildNumber);
#endif
                Debug.Log("OurTaiko " + target + " build: " + output);
            }
            finally
            {
                // Input System's build hook temporarily adds its settings to this project list.
                PlayerSettings.SetPreloadedAssets(preloaded);
                PlayerSettings.iOS.buildNumber = savedBuildNumber;
                // A failed build never reaches AudioAssetBuild's postprocess; remove its generated resources.
                AudioAssetBuild.Cleanup();
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>
        /// Takes -buildVersion, -androidVersionCode and the -androidKeystore* / -androidKeyalias* arguments into the Player Settings.
        /// CI (game-ci unity-builder) passes version and signing values; local menu builds keep Player Settings.
        /// </summary>
        static void ApplyCommandLine(BuildTarget target)
        {
            string version = Argument("-buildVersion");
            if (version != null && version != "none") PlayerSettings.bundleVersion = version;
            if (target == BuildTarget.Android)
            {
                if (int.TryParse(Argument("-androidVersionCode"), out int code) && code > 0)
                    PlayerSettings.Android.bundleVersionCode = code;
                string keystore = Argument("-androidKeystoreName");
                if (keystore != null && File.Exists(keystore))
                {
                    PlayerSettings.Android.useCustomKeystore = true;
                    PlayerSettings.Android.keystoreName = Path.GetFullPath(keystore);
                    PlayerSettings.Android.keystorePass = Argument("-androidKeystorePass") ?? "";
                    PlayerSettings.Android.keyaliasName = Argument("-androidKeyaliasName") ?? "";
                    PlayerSettings.Android.keyaliasPass = Argument("-androidKeyaliasPass") ?? "";
                }
            }
        }

        /// <summary>Number of commits reachable from HEAD, as CI uses for the Android version code.</summary>
        static string CommitCount()
        {
            var info = new System.Diagnostics.ProcessStartInfo("git", "rev-list HEAD --count")
            {
                WorkingDirectory = Path.GetFullPath("."), UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            };
            // Editors launched from the Dock do not inherit the shell PATH.
            info.EnvironmentVariables["PATH"] = "/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:" + Environment.GetEnvironmentVariable("PATH");
            try
            {
                using (var git = System.Diagnostics.Process.Start(info))
                {
                    string output = git.StandardOutput.ReadToEnd().Trim();
                    string error = git.StandardError.ReadToEnd().Trim();
                    git.WaitForExit();
                    if (git.ExitCode == 0 && int.TryParse(output, out int count) && count > 0) return count.ToString();
                    throw new BuildFailedException("git rev-list HEAD --count failed: " + (error != "" ? error : output));
                }
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                throw new BuildFailedException("git is required for the iOS build number: " + error.Message);
            }
        }

#if UNITY_IOS
        static void SetPlistBuildNumber(string path, string buildNumber)
        {
            var plist = new UnityEditor.iOS.Xcode.PlistDocument();
            plist.ReadFromFile(path);
            plist.root.SetString("CFBundleVersion", buildNumber);
            plist.WriteToFile(path);
        }
#endif

/// <summary>The value after `name` on the command line; null without one or when it is empty.</summary>
        static string Argument(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length && args[i + 1] != "" ? args[i + 1] : null;
        }

        static void WriteStatus(Result result)
        {
            Directory.CreateDirectory("Builds");
            result.timestamp = DateTime.UtcNow.ToString("O");
            File.WriteAllText("Builds/build-status.json", JsonUtility.ToJson(result, true));
        }
    }
}
