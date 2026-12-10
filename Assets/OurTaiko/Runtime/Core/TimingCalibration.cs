using System;

namespace OurTaiko
{
    /// <summary>
    /// The offset correction a finished play suggests, from its mean hit timing.
    /// Each control applies half the measured bias, at most once per offset for this run.
    /// </summary>
    public sealed class TimingCalibration
    {
        public int AudioOffsetMs { get; }
        public int JudgeOffsetMs { get; }
        public int? CorrectionMs { get; }
        public int? RecommendedAudioMs => Target(AudioOffsetMs);
        public int? RecommendedJudgeMs => Target(JudgeOffsetMs);
        public bool AudioApplied { get; private set; }
        public bool JudgeApplied { get; private set; }

        public TimingCalibration(TimingStatistics timing, int audioOffsetMs, int judgeOffsetMs)
        {
            AudioOffsetMs = audioOffsetMs; JudgeOffsetMs = judgeOffsetMs;
            if (timing?.MeanMs is double mean)
                CorrectionMs = (int)Math.Round(mean / 2, MidpointRounding.AwayFromZero);
        }
        int? Target(int original)
        {
            if (!CorrectionMs.HasValue) return null;
            long value = (long)original + CorrectionMs.Value;
            return value >= int.MinValue && value <= int.MaxValue ? (int)value : (int?)null;
        }
        /// <summary>Whether the settings' offsets are still this run's: as played, or as applied from here since.</summary>
        public bool Matches(PlaySettings current) => current.audioOffsetMs == (AudioApplied ? RecommendedAudioMs : AudioOffsetMs)
            && current.judgeOffsetMs == (JudgeApplied ? RecommendedJudgeMs : JudgeOffsetMs);
        /// <summary>
        /// Whether the audio offset (else the judge offset) can take the correction: there is one, it is
        /// not applied yet and the settings have not changed since.
        /// </summary>
        public bool CanApply(PlaySettings current, bool audio) => !(audio ? AudioApplied : JudgeApplied)
            && CorrectionMs.HasValue && CorrectionMs.Value != 0 && Matches(current)
            && (audio ? RecommendedAudioMs : RecommendedJudgeMs).HasValue;

        /// <summary>
        /// Applies the correction to the audio offset (else the judge offset); false when CanApply is.
        /// The whole settings file's overload is GameSettingsCalibration.TryApply.
        /// </summary>
        /// <param name="save">
        /// Gets a changed copy of current (the live settings are not touched) and keeps it.
        /// </param>
        public bool TryApply(PlaySettings current, bool audio, Action<PlaySettings> save)
        {
            if (!CanApply(current, audio)) return false;
            var updated = current.Clone();
            if (audio) updated.audioOffsetMs = RecommendedAudioMs.Value;
            else updated.judgeOffsetMs = RecommendedJudgeMs.Value;
            save(updated);
            // Only consume this run's recommendation after the settings have been saved.
            if (audio) AudioApplied = true; else JudgeApplied = true;
            return true;
        }
    }
}
