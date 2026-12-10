using System;
using System.Threading;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Tells from the frames' beats when the main thread has stopped: the picture stands still (the
    /// music may go on: BASS plays from its own thread). A stopped main thread cannot say so itself,
    /// and when the player closes the game nothing has reached the log: this is what a report of
    /// "the game froze" needs. Pure, so a test can drive it; StallWatch runs it in a player.
    /// </summary>
    public sealed class StallDetector
    {
        /// <summary>No frame for this long is a stall; while it lasts it is reported again this often.</summary>
        public const double StallSeconds = 2, RepeatSeconds = 10;

        double beatAt, reportedAt = double.NaN;
        int frame;
        string scene = "", doing = "";
        bool any, paused;

        /// <summary>A frame began (main thread).</summary>
        /// <returns>What to log when frames come again after a reported stall, else null.</returns>
        public string Beat(double now, int frameNumber, string sceneName)
        {
            string message = !double.IsNaN(reportedAt)
                ? $"Frames again after {now - beatAt:F1} s without one (frame {frame}, {scene}, in: {doing})" : null;
            beatAt = now; frame = frameNumber; scene = sceneName ?? ""; reportedAt = double.NaN; any = true;
            return message;
        }

        /// <summary>What the main thread is about to do, for the report (main thread).</summary>
        public void Doing(string what) => doing = what ?? "";

        /// <summary>The system has paused the game (in the background, a system sheet over it): no frames are due.</summary>
        public void Paused(bool isPaused, double now)
        {
            paused = isPaused;
            if (!isPaused) { beatAt = now; reportedAt = double.NaN; }
        }

        /// <summary>
        /// Whether a stall is to be reported now, the first time or again. Asked from another thread a
        /// few times a second.
        /// </summary>
        /// <returns>What to log, or null.</returns>
        public string Check(double now)
        {
            if (!any || paused || now - beatAt < StallSeconds) return null;
            if (!double.IsNaN(reportedAt) && now - reportedAt < RepeatSeconds) return null;
            reportedAt = now;
            return $"No frame for {now - beatAt:F1} s: the main thread has stopped after frame {frame} ({scene}), in: {doing}";
        }
    }

    /// <summary>
    /// The detector in a player: beaten by GameLoop every frame, checked by a thread of its own that
    /// writes to the log file directly (Unity's console may be waiting on the stopped main thread).
    /// </summary>
    public static class StallWatch
    {
        public const string Tag = "Stall";
        static readonly StallDetector detector = new StallDetector();
        static readonly object gate = new object();
        static Thread watcher;

        /// <summary>A frame began in this scene; frames coming again after a reported stall are logged.</summary>
        public static void Beat(string sceneName)
        {
            string message;
            lock (gate) message = detector.Beat(GameTimeline.Realtime, Time.frameCount, sceneName);
            if (message != null) Log.Warn(Tag, message);
        }

        /// <summary>
        /// Notes what the main thread is about to do. A plain write, cheap enough for every frame: where
        /// a stall is reported to have happened.
        /// </summary>
        public static void Doing(string what) { lock (gate) detector.Doing(what); }

        public static void Paused(bool paused) { lock (gate) detector.Paused(paused, GameTimeline.Realtime); }

        /// <summary>
        /// Starts the watching thread, once. Players only: an Editor paused by its user, or at a
        /// breakpoint, is no stall.
        /// </summary>
        public static void Start()
        {
            if (Application.isEditor || watcher != null) return;
            watcher = new Thread(Watch) { IsBackground = true, Name = "OurTaiko stall watch" };
            watcher.Start();
        }

        static void Watch()
        {
            while (true)
            {
                Thread.Sleep(500);
                string message;
                lock (gate) message = detector.Check(GameTimeline.Realtime);
                if (message != null) LogFile.Write(LogLevel.Warning, Tag, message);
            }
        }
    }
}
