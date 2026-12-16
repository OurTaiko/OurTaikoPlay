using System;

namespace OurTaiko
{
    /// <summary>Thirty-frame cubic flight in lane-local design units, Y down.</summary>
    public static class NoteArcPath
    {
        /// <summary>NoteArc::update counts 16.67 ms frames; note_arc_duration.x = 30.</summary>
        public const double FrameSeconds = 0.01667;
        public const int DurationFrames = 30;
        public const double Duration = DurationFrames * FrameSeconds;

        public const double StartX = 618, StartY = 110;
        public const double EndX = 1834, EndY = -30, EndY2P = EndY + 324;

        public static double Progress(double elapsed) => Math.Max(0, Math.Min(1, elapsed / Duration));

        /// <summary>is_finished: the arc is erased on the update that reaches the badge, so it is never drawn there.</summary>
        public static bool IsFinished(double elapsed) => Progress(elapsed) >= 1;

        public static void Position(double progress, out double x, out double y) => Position(progress, 0, out x, out y);

        public static void Position(double progress, int seat, out double x, out double y)
            => Position(progress, 0, 0, seat, out x, out y);

        public static void Position(double progress, double startDx, double startDy, out double x, out double y)
            => Position(progress, startDx, startDy, 0, out x, out y);

        // Control handles are relative to the endpoints, so moving the judge also
        // moves the launch tangent while the landing stays fixed on the soul badge.
        public static void Position(double progress, double startDx, double startDy, int seat, out double x, out double y)
        {
            double t = Math.Clamp(progress, 0, 1), u = 1 - t;
            double a = 3 * u * u * t, b = 3 * u * t * t;
            bool lower = seat == 1;
            x = (u*u*u + a) * (StartX + startDx) + a * (lower ? 178.5 : 196.8)
                + (b + t*t*t) * EndX - b * (lower ? 314.9 : 300.4);
            y = (u*u*u + a) * (StartY + startDy) + a * (lower ? 486.4 : -474.8)
                + (b + t*t*t) * (lower ? EndY2P : EndY) + b * (lower ? 414.3 : -419.3);
        }
    }
}
