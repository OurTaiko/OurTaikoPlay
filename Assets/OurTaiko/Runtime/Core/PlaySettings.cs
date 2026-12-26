using System;

namespace OurTaiko
{
    /// <summary>When the early/late offset shows during play. 不可 never shows one, pressed or missed.</summary>
    public enum TimingDisplay { GoodAndOk, Ok, Off }

    public static class TimingDisplays
    {
        public static readonly string[] Names = { "GOOD + OK", "OK", "Off" };
        /// <summary>Whether a pressed note of this judgment shows its offset under the setting.</summary>
        public static bool Shows(this TimingDisplay display, Judgment judgment) => display switch
        {
            TimingDisplay.GoodAndOk => judgment == Judgment.Good || judgment == Judgment.Ok,
            TimingDisplay.Ok => judgment == Judgment.Ok,
            _ => false,
        };
    }

    /// <summary>
    /// Where the touch drum sits. Centre is the original's half drum at the bottom centre; Sides puts a
    /// quarter drum in each bottom corner, under the thumbs of a wide phone held in both hands.
    /// </summary>
    public enum DrumPadLayout { Centre, Sides }

    /// <summary>settings.json's play section (GameSettings.play): what the play itself reads.</summary>
    [Serializable]
    public sealed class PlaySettings
    {
        // The touch drum in Play.Single: enabled and visible, or disabled and hidden. Only mobile
        // players show it by default; an explicit saved choice wins on every platform. The Editor
        // compiles with the active build target's defines, so it is excluded and always starts off.
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        public bool singlePlayerDrumPad = true;
#else
        public bool singlePlayerDrumPad = false;
#endif
        public DrumPadLayout drumPadLayout = DrumPadLayout.Centre;
        public DrumPadLayout DrumPadLayout => Enum.IsDefined(typeof(DrumPadLayout), drumPadLayout) ? drumPadLayout : DrumPadLayout.Centre;
        public const int DrumPadSizeDefault = 100, DrumPadSizeMin = 50, DrumPadSizeMax = 150, DrumPadSizeStep = 5;
        /// <summary>The touch drum's size in percent of the original's; it grows from the drum's centre.</summary>
        public int drumPadSizePercent = DrumPadSizeDefault;
        public int DrumPadSizePercent => Math.Max(DrumPadSizeMin, Math.Min(DrumPadSizeMax, drumPadSizePercent));
        /// <summary>Note offsets and misses when browsing a paused or finished practice attempt.</summary>
        public bool practiceTimingReview = true;
        /// <summary>Which pressed judgments show their early/late offset (ms) beside the lane while playing.</summary>
        public TimingDisplay timingDisplay = TimingDisplay.GoodAndOk;
        public TimingDisplay TimingDisplay => Enum.IsDefined(typeof(TimingDisplay), timingDisplay) ? timingDisplay : TimingDisplay.GoodAndOk;
        /// <summary>
        /// The 良/可/不可/連打 counts and 良率 panel beside the lane's Don while playing. Practice's own
        /// larger panel is not this one and always shows.
        /// </summary>
        public bool judgeCounter = true;
        public const int OffsetDefaultMs = 0, OffsetStepMs = 1;
        /// <summary>
        /// Offsets A (audio) and B (judge) in ms: A shifts the chart relative to music; B shifts judgment
        /// only. Positive means later.
        /// </summary>
        public int audioOffsetMs = OffsetDefaultMs;
        public int judgeOffsetMs = OffsetDefaultMs;
        /// <summary>
        /// Move each song's chart by how far it was measured to be from its audio, when that is sure: by
        /// its server for an online song (OnlineChart.MeasuredOffsetMs), while it loads for a local one
        /// (AutoOffset). Offset A applies on top.
        /// </summary>
        public bool autoOffset;
        public const int InputDelayDefaultMs = 0, InputDelayMaxMs = 100;
        /// <summary>How long a drum press waits before it is judged, heard and shown, like the arcade. 0 is off.</summary>
        public int inputDelayMs = InputDelayDefaultMs;
        /// <summary>
        /// Off: every course judges with its own standard windows. On: the 良/可/不可 half widths below
        /// apply to every course in every mode (practice too), and no score is saved or uploaded.
        /// </summary>
        public bool customJudgeWindow;
        public const int JudgeWindowMinMs = 1, JudgeWindowMaxMs = 300;
        /// <summary>The standard 鬼 windows (25.025, 75.075 and 108.44 ms), rounded.</summary>
        public static readonly int[] StandardJudgeMs = { 25, 75, 108 };
        public int judgeGoodMs = 25, judgeOkMs = 75, judgeBadMs = 108;
        public JudgeWindows? CustomJudgeWindows => customJudgeWindow ? JudgeWindows.FromMs(judgeGoodMs, judgeOkMs, judgeBadMs) : null;

        /// <summary>
        /// The 演奏オプション every song starts with on this device, for a guest and for an account
        /// that has not set its own (PlayerDefaults); the option panel changes them for one song.
        /// オート is not among them (PlayOptions.auto is never written).
        /// </summary>
        public PlayOptions defaultOptions = new PlayOptions();
        /// <summary>The defaults in use: missing or out-of-range values in settings.json put right.</summary>
        public PlayOptions DefaultOptions => (defaultOptions ?? new PlayOptions()).Normalized();

        /// <summary>A full copy: every field but the default options is a value.</summary>
        public PlaySettings Clone()
        {
            var copy = (PlaySettings)MemberwiseClone();
            copy.defaultOptions = DefaultOptions;
            return copy;
        }

        /// <summary>A custom window's half width in ms: 0 良, 1 可, 2 不可.</summary>
        public int JudgeMs(int window) => window == 0 ? judgeGoodMs : window == 1 ? judgeOkMs : judgeBadMs;
        /// <summary>
        /// Sets one (0 良, 1 可, 2 不可), kept in range. A new value moves its neighbours along so that
        /// 良 &lt;= 可 &lt;= 不可 holds.
        /// </summary>
        public void SetJudgeMs(int window, int ms)
        {
            ms = Math.Max(JudgeWindowMinMs, Math.Min(JudgeWindowMaxMs, ms));
            if (window == 0) { judgeGoodMs = ms; judgeOkMs = Math.Max(judgeOkMs, ms); judgeBadMs = Math.Max(judgeBadMs, judgeOkMs); }
            else if (window == 1) { judgeOkMs = ms; judgeGoodMs = Math.Min(judgeGoodMs, ms); judgeBadMs = Math.Max(judgeBadMs, ms); }
            else { judgeBadMs = ms; judgeOkMs = Math.Min(judgeOkMs, ms); judgeGoodMs = Math.Min(judgeGoodMs, judgeOkMs); }
        }
    }
}
