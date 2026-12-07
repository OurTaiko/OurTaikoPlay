using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;

namespace OurTaiko
{
    // What the system recorded of the game stopping or crashing, kept beside the log files. On iOS
    // MetricKit hands the application a diagnostic with the main thread's call stack after a hang
    // or a crash (Plugins/iOS/OurTaikoDiagnostics.mm writes each as Logs/metrickit-*.json); other
    // platforms have nothing of the kind here. The newest KeptFiles are kept, as the logs are.
    public static class SystemDiagnostics
    {
        public const string Pattern = "metrickit-*.json";
        public const int KeptFiles = 10;

        // After the log file has started (BeforeSceneLoad), so the line below is in it.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartForPlayer()
        {
            if (!LogFile.IsRunning) return;
            string folder = Path.GetDirectoryName(LogFile.Path);
            try
            {
                int kept = Prune(folder, KeptFiles);
                if (kept > 0) Log.Info("Log", $"{kept} system diagnostic file(s) in {LogFile.FolderName} ({Pattern}): a stop or a crash the system recorded");
#if UNITY_IOS && !UNITY_EDITOR
                OurTaikoDiagnostics_Start(folder);
#endif
            }
            catch (Exception error) { Log.Warn("Log", "No system diagnostics: " + error.Message); }
        }

        // Leaves the newest `keep` files (names sort by time); returns how many are left.
        public static int Prune(string folder, int keep)
        {
            var files = Directory.GetFiles(folder, Pattern).OrderByDescending(f => f, StringComparer.Ordinal).ToArray();
            foreach (string file in files.Skip(Math.Max(0, keep)))
            {
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return Math.Min(files.Length, Math.Max(0, keep));
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void OurTaikoDiagnostics_Start(string folder);
#endif
    }
}
