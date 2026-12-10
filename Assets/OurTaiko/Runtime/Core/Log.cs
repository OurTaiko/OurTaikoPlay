using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>Ordered from the most to the least verbose: a minimum level keeps itself and those after it.</summary>
    public enum LogLevel { Debug, Info, Warning, Error, Off }

    /// <summary>
    /// The game's log. Each message has a level and a tag (the subsystem: "Audio", "Online"…);
    /// messages below MinimumLevel are dropped. The rest go to Unity's console (Debug and Info as
    /// Log, Warning, Error) as "[Tag] message", and, once LogFile has started, to a log file under
    /// GamePaths.Root/Logs with a timestamp, the level and the thread. Callable from any thread.
    /// </summary>
    public static class Log
    {
        // The Editor and development builds show Debug messages until the settings say otherwise.
        // Debug.isDebugBuild is true in both (it replaces the deprecated DEVELOPMENT_BUILD symbol) but
        // may only be read on the main thread, while Log's type may first be touched by any thread:
        // so a player reads it in ResetStatics, at startup on the main thread, not in a field
        // initializer. Until then, and always in the Editor, the build kind decides.
#if UNITY_EDITOR
        const LogLevel BuildDefault = LogLevel.Debug;
#else
        const LogLevel BuildDefault = LogLevel.Info;
#endif
        public static LogLevel DefaultLevel { get; private set; } = BuildDefault;
        static int minimum = (int)BuildDefault;
        public static LogLevel MinimumLevel
        {
            get => (LogLevel)Volatile.Read(ref minimum);
            set => Volatile.Write(ref minimum, (int)value);
        }

        public static bool Enabled(LogLevel level) => level < LogLevel.Off && level >= MinimumLevel;

        public static void Debug(string tag, string message, UnityEngine.Object context = null) => Write(LogLevel.Debug, tag, message, context);
        public static void Info(string tag, string message, UnityEngine.Object context = null) => Write(LogLevel.Info, tag, message, context);
        public static void Warn(string tag, string message, UnityEngine.Object context = null) => Write(LogLevel.Warning, tag, message, context);
        public static void Error(string tag, string message, UnityEngine.Object context = null) => Write(LogLevel.Error, tag, message, context);

        /// <summary>Error level; the console keeps Unity's clickable stack trace, the file gets ToString().</summary>
        public static void Exception(string tag, Exception error, UnityEngine.Object context = null)
        {
            if (error == null || !Enabled(LogLevel.Error)) return;
            LogFile.Write(LogLevel.Error, tag, error.ToString());
            Forward(() => UnityEngine.Debug.LogException(error, context));
        }

        public static void Write(LogLevel level, string tag, string message, UnityEngine.Object context = null)
        {
            if (!Enabled(level)) return;
            LogFile.Write(level, tag, message);
            string text = string.IsNullOrEmpty(tag) ? message : "[" + tag + "] " + message;
            Forward(() =>
            {
                switch (level)
                {
                    case LogLevel.Warning: UnityEngine.Debug.LogWarning(text, context); break;
                    case LogLevel.Error: UnityEngine.Debug.LogError(text, context); break;
                    default: UnityEngine.Debug.Log(text, context); break;
                }
            });
        }

        /// <summary>
        /// True while this thread is handing one of our messages to Unity's console.
        /// Unity's own messages (plugins, uncaught exceptions) reach the file through its callback;
        /// ours are already there, so the callback skips what this thread is forwarding.
        /// </summary>
        [ThreadStatic] static bool forwarding;
        internal static bool IsForwarding => forwarding;

        static void Forward(Action log)
        {
            forwarding = true;
            try { log(); }
            finally { forwarding = false; }
        }

        /// <summary>The level of that name, in any case; the fallback for anything else.</summary>
        public static LogLevel Parse(string name, LogLevel fallback)
            => Enum.TryParse(name, true, out LogLevel level) && Enum.IsDefined(typeof(LogLevel), level) ? level : fallback;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            DefaultLevel = UnityEngine.Debug.isDebugBuild ? LogLevel.Debug : LogLevel.Info;
            MinimumLevel = DefaultLevel;
        }
    }

    /// <summary>
    /// The session's log file: Logs/ourtaiko-&lt;start time>.log, written by a background thread so
    /// a slow disk never stalls a frame. The newest KeptFiles sessions are kept.
    /// </summary>
    public static class LogFile
    {
        public const string FolderName = "Logs";
        public const int KeptFiles = 10;

        static readonly object gate = new object();
        static BlockingCollection<string> queue;
        static Thread writer;

        public static string Path { get; private set; }
        public static bool IsRunning => queue != null;

        /// <summary>Starts before the first scene of a player or Play mode; EditMode tests have no file.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void StartForPlayer()
        {
            try { Start(System.IO.Path.Combine(GamePaths.Root, FolderName)); }
            catch (Exception error) { UnityEngine.Debug.LogWarning("[Log] No log file: " + error.Message); }
        }

        /// <summary>
        /// Opens this session's file in the folder, leaving room for it among the kept ones, and
        /// starts the writer thread and the capture of Unity's messages. Does nothing while a file
        /// is running.
        /// </summary>
        public static void Start(string folder)
        {
            lock (gate)
            {
                if (queue != null) return;
                Directory.CreateDirectory(folder);
                Prune(folder, KeptFiles - 1);
                Path = System.IO.Path.Combine(folder, "ourtaiko-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                var stream = new StreamWriter(new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                queue = new BlockingCollection<string>();
                var lines = queue;
                writer = new Thread(() => Drain(lines, stream)) { IsBackground = true, Name = "OurTaiko log" };
                writer.Start();
                Application.logMessageReceivedThreaded += FromUnity;
                Application.quitting += Stop;
            }
            Log.Info("Log", $"OurTaiko {GameVersion.Full} on {Application.platform} ({SystemInfo.operatingSystem}); level {Log.MinimumLevel}");
        }

        /// <summary>Closes the file: no more lines are taken, and the writer gets up to 2 s to finish.</summary>
        public static void Stop()
        {
            Thread finished;
            lock (gate)
            {
                if (queue == null) return;
                Application.logMessageReceivedThreaded -= FromUnity;
                Application.quitting -= Stop;
                queue.CompleteAdding();
                queue = null;
                finished = writer;
                writer = null;
            }
            finished?.Join(2000);
        }

        /// <summary>Queues one line for the file; dropped when no file is running.</summary>
        internal static void Write(LogLevel level, string tag, string message)
        {
            var lines = queue;
            if (lines == null) return;
            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {Name(level)} [{Thread.CurrentThread.ManagedThreadId}] {tag}: {message}";
            try { lines.Add(line); }
            catch (InvalidOperationException) { }  // Stopped meanwhile.
        }

        /// <summary>
        /// Unity's log callback: what did not come through Log goes to the file under the tag
        /// "Unity", an error with its stack trace.
        /// </summary>
        static void FromUnity(string message, string stackTrace, LogType type)
        {
            if (Log.IsForwarding) return;
            LogLevel level = type == LogType.Log ? LogLevel.Info : type == LogType.Warning ? LogLevel.Warning : LogLevel.Error;
            if (!Log.Enabled(level)) return;
            if (level == LogLevel.Error && !string.IsNullOrEmpty(stackTrace)) message += "\n" + stackTrace.TrimEnd();
            Write(level, "Unity", message);
        }

        static string Name(LogLevel level) => level switch
        {
            LogLevel.Debug => "DEBUG",
            LogLevel.Info => "INFO ",
            LogLevel.Warning => "WARN ",
            _ => "ERROR",
        };

        /// <summary>The writer thread: writes each queued line, flushing whenever the queue runs empty.</summary>
        static void Drain(BlockingCollection<string> lines, StreamWriter stream)
        {
            using (stream)
            {
                foreach (string line in lines.GetConsumingEnumerable())
                {
                    stream.WriteLine(line);
                    if (lines.Count == 0) stream.Flush();
                }
            }
        }

        /// <summary>Leaves the newest `keep` session files (names sort by start time).</summary>
        public static void Prune(string folder, int keep)
        {
            IEnumerable<string> old = Directory.GetFiles(folder, "ourtaiko-*.log").OrderByDescending(f => f, StringComparer.Ordinal).Skip(Math.Max(0, keep));
            foreach (string file in old)
            {
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
