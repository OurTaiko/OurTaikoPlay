using System.Diagnostics;
using UnityEngine;

namespace OurTaiko
{
    // One time source for the application. UI keeps running while a SongClock is paused.
    // Frame values never change within a Unity frame; live time is only for audio scheduling
    // and elapsed-time measurements, never for judging individual input events.
    public static class GameTimeline
    {
        static long origin = Stopwatch.GetTimestamp();
        static int sampledFrame = -1;
        static double frameTime, inputFrameTime;

        public static double Realtime => (Stopwatch.GetTimestamp() - origin) / (double)Stopwatch.Frequency;
        // BASS has no scheduled start; AudioBus starts playback when this clock reaches the time.
        public static double AudioNow => Realtime;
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
        // Song progress in the playback clock's domain; the same value as FrameTime with BASS.
        public static double AudioFrameTime
        {
            get { UpdateFrame(); return frameTime; }
        }
        // The clock input is stamped with (the Input System's event times, InputPress.Time): Unity's
        // real time since startup. InputFrameTime is that clock at the moment FrameTime was taken, so a
        // press can be placed against the frames (PressTimeMap).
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

        // Samples this frame's time once; later calls in the same frame change nothing. GameLoop
        // calls it first thing every frame, before input is collected.
        public static void UpdateFrame()
        {
            if (sampledFrame == Time.frameCount) return;
            sampledFrame = Time.frameCount;
            frameTime = Realtime;
            inputFrameTime = InputNow;
        }
    }
}
