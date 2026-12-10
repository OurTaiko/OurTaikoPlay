using System;

namespace OurTaiko
{
    /// <summary>
    /// Where the chart was when a drum press happened. A frame learns of the presses since the frame
    /// before; judged at the frame's chart time, every one of them reads late by up to a frame, the
    /// same press differently from note to note. A play notes each frame's chart time with the time
    /// of the frame on the clock the presses are stamped with (GameTimeline.InputFrameTime), and a
    /// press is put on the line through the last two frames (after MajdataPlay's MusicTimeMap).
    /// A press from before the frame before counts as at that frame, one from after this frame's
    /// time was taken as at this frame; a frame that does not follow the last one (a pause, a seek,
    /// a stall of half a second) has no line, and its presses are at the frame's time as before.
    /// </summary>
    public struct PressTimeMap
    {
        /// <summary>The longest step of chart time, and the chart seconds per real second, a line is drawn through.</summary>
        const double MaxStep = 0.5, MinRate = 0.1, MaxRate = 4;

        double previousReal, previousChart, real, chart;
        int frame;
        bool any, line;

        /// <summary>This frame: `chartTime` at `inputTime`. Once a frame, after the song clock.</summary>
        public void Frame(double inputTime, double chartTime, int frameNumber)
        {
            // Asked again in the same frame (a mode ticks the song too): the frame's time is the latest.
            if (any && frameNumber == frame) { real = inputTime; chart = chartTime; return; }
            double step = chartTime - chart, elapsed = inputTime - real;
            line = any && frameNumber == frame + 1 && elapsed > 0 && step > 0 && step <= MaxStep
                && step / elapsed >= MinRate && step / elapsed <= MaxRate;
            previousReal = real; previousChart = chart;
            real = inputTime; chart = chartTime; frame = frameNumber;
            any = true;
        }

        /// <summary>The chart time at `inputTime`, for a press this frame learned of.</summary>
        public double At(double inputTime)
        {
            if (!line) return chart;
            double at = Math.Max(previousReal, Math.Min(real, inputTime));
            return previousChart + (chart - previousChart) * (at - previousReal) / (real - previousReal);
        }
    }
}
