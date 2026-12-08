using OurTaiko.Offset;

namespace OurTaiko
{
    // Settings play.autoOffset: how far a chart's OFFSET is from its own audio, measured by OTOffset
    // from the decoded track's onsets (NativeAudioSample.Onsets) and the notes of every course of
    // the song. Only a High result moves the chart (SongDefinition.measuredOffsetMs); a Medium or
    // Unreliable one is only logged, as is a chart that cannot be read.
    public static class AutoOffset
    {
        // null when there is nothing to measure (no onsets: the decode was not asked for them, or
        // the track is too short). Throws as the TJA parser does on a chart it cannot read.
        public static OffsetResult Measure(OnsetEnvelope onsets, string chartText)
            => onsets == null || string.IsNullOrEmpty(chartText) ? null : OffsetAnalyzer.Measure(onsets, TjaNoteTimes.OfSong(chartText));

        // The milliseconds a result moves the chart by, later positive, as Offset A does.
        public static float Correction(OffsetResult result)
            => result != null && result.Confidence == OffsetConfidence.High ? (float)result.DeltaMs : 0;
    }
}
