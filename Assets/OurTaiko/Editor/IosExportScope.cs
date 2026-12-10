using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Keeps an existing Xcode export under Unity's project name for the length of one build.
    /// Unity only appends to an export under its own project name, so a branded
    /// OurTaikoPlay.xcodeproj goes back to Unity-iPhone.xcodeproj for the build.
    /// IosProjectBranding's post-process brands it again after a successful build;
    /// disposing this scope does so when the build failed before reaching it.
    /// The Xcode-specific rename and Unity's append check are passed in, so this
    /// also compiles and is tested without the iOS build module.
    /// </summary>
    public sealed class IosExportScope : IDisposable
    {
        public const string UnityName = "Unity-iPhone";
        const string AppName = PlayerBranding.ProductName;

        readonly string root;
        readonly Action<string, string> rename;

        /// <summary>True when an existing export is appended (BuildOptions.AcceptExternalModificationsToPlayer).</summary>
        public bool Appending { get; }

        public IosExportScope(string root, Action<string, string> rename, Func<CanAppendBuild> canAppend)
        {
            this.root = root;
            this.rename = rename;
            Appending = Prepare(root, rename, canAppend);
        }

        /// <summary>
        /// Puts a branded export in root back under Unity's name so the build can append to it.
        /// Fails the build, with the export branded again, when both projects exist or Unity cannot
        /// append to it.
        /// </summary>
        /// <param name="root">The export folder.</param>
        /// <param name="rename">rename(from, to) renames the export's project.</param>
        /// <param name="canAppend">Asks Unity about the unbranded export.</param>
        /// <returns>True when a branded export was renamed and is appended; false when there is none.</returns>
        public static bool Prepare(string root, Action<string, string> rename, Func<CanAppendBuild> canAppend)
        {
            if (!Directory.Exists(Project(root, AppName))) return false;
            if (Directory.Exists(Project(root, UnityName)))
                throw new BuildFailedException("Both " + AppName + ".xcodeproj and " + UnityName + ".xcodeproj exist in " + root
                    + ". Export to a new folder to avoid overwriting project edits.");
            rename(AppName, UnityName);
            CanAppendBuild result;
            try { result = canAppend(); }
            catch { rename(UnityName, AppName); throw; }
            if (result == CanAppendBuild.Yes) return true;
            rename(UnityName, AppName);
            throw new BuildFailedException("The Xcode export in " + root + " cannot be appended (" + result
                + "); it was probably made by another Unity version. Export to a new folder, or move the old export to Builds/Backups.");
        }

        public void Dispose()
        {
            // A successful build was already branded by the post-process.
            if (!Appending || !Directory.Exists(Project(root, UnityName)) || Directory.Exists(Project(root, AppName))) return;
            try { rename(UnityName, AppName); }
            catch (Exception error)
            {
                // Dispose runs while the build's own exception propagates; report this one without replacing it.
                Debug.LogError("Could not rename " + UnityName + ".xcodeproj in " + root + " back to " + AppName
                    + ".xcodeproj after the failed build; the next export will fail until it is renamed.");
                Debug.LogException(error);
            }
        }

        static string Project(string root, string name) => Path.Combine(root, name + ".xcodeproj");
    }
}
