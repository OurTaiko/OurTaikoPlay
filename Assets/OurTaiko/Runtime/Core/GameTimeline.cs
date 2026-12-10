using System.Diagnostics;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// One time source for the application. UI keeps running while a SongClock is paused.
    /// Frame values never change within a Unity frame; live time is only for audio scheduling
    /// and elapsed-time measurements, never for judging individual input events.
    /// </summary>
    public static class GameTimeline
    {
        static long origin = Stopwatch.GetTimestamp();
        static int sampledFrame = -1;
        static double frameTime, inputFrameTime;

        /// <summary>Live time: seconds on the Stopwatch since the game (or the play session in the Editor) started.</summary>
        public static double Realtime => (Stopwatch.GetTimestamp() - origin) / (double)Stopwatch.Frequency;
        /// <summary>BASS has no scheduled start; AudioBus starts playback when this clock reaches the time.</summary>
        public static double AudioNow => Realtime;
        /// <summary>Realtime as sampled once for this frame (UpdateFrame); outside play mode, Unity's real time.</summary>
        public static double FrameTime
        {
            get
            {
                // Editor previews must not create the runtime audio engine.
                if (!Application.isPlaying) return Time.realtimeSinceStartupAsDouble;
                UpdateFrame();
                return frameTime;
            }
        }
        /// <summary>Song progress in the playback clock's domain; the same value as FrameTime with BASS.</summary>
        public static double AudioFrameTime
        {
            get { UpdateFrame(); return frameTime; }
        }
        /// <summary>
        /// The clock input is stamped with (the Input System's event times, InputPress.Time): Unity's
        /// real time since startup. InputFrameTime is that clock at the moment FrameTime was taken, so a
        /// press can be placed against the frames (PressTimeMap).
        /// </summary>
        public static double InputNow => Time.realtimeSinceStartupAsDouble;
        public static double InputFrameTime
        {
            get { UpdateFrame(); return inputFrameTime; }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            origin = Stopwatch.GetTimestamp();
            sampledFrame = -1;
            frameTime = inputFrameTime = 0;
        }

        /// <summary>
        /// Samples this frame's time once; later calls in the same frame change nothing. GameLoop
        /// calls it first thing every frame, before input is collected.
        /// </summary>
        public static void UpdateFrame()
        {
            if (sampledFrame == Time.frameCount) return;
            sampledFrame = Time.frameCount;
            frameTime = Realtime;
            inputFrameTime = InputNow;
        }
    }
}
