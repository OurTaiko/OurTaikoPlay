using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OurTaiko.Remote
{
    /// <summary>
    /// How far behind the own play the partner's drum arrives, and the constant delay their strikes are
    /// shown with in one play (IRemoteLink.FeedbackDelay).
    /// <para>
    /// What is measured is how far the own play had got when a batch came in, less how far the partner's had
    /// (InputBatch.progress_ms): their frame, their line to the server, the relay, the own line and how far
    /// apart the two plays began, all in one. The batches of the lead-in, before song time 0, give it for
    /// this play, and an earlier song of the same room for the ones after it. No earlier measurement exists:
    /// the protocol has no message one player answers the other with, and the server does not say what a
    /// player's line to it is. The start's agreement gives a bound on it (SetStartTrip).
    /// </para>
    /// </summary>
    public sealed class RemoteDelay
    {
        /// <summary>
        /// 250 ms, as long as the partner's feedback takes in the recording the look is taken from, however good the
        /// line is; longer only where the line needs it.
        /// </summary>
        public const double DefaultMs = 250, LeastMs = DefaultMs, MostMs = 400;
        /// <summary>Over the 95th percentile: a frame until the arrival is seen and one until it is drawn, at 60 Hz.</summary>
        const double MarginMs = 34;
        const int Enough = 5, Carried = 200;

        readonly List<double> batches = new List<double>(), inputs = new List<double>();
        readonly double[] earlier;
        double leastMs = DefaultMs, chosenMs = DefaultMs;

        /// <param name="earlier">Measurements of the room's last play (Measured); null for its first.</param>
        public RemoteDelay(double[] earlier = null) { this.earlier = earlier ?? Array.Empty<double>(); Choose(); }

        /// <summary>The delay in ms; it follows the measurements until Fix.</summary>
        public double Ms => chosenMs;
        /// <summary>The play begins: the delay stays as it is.</summary>
        public bool IsFixed { get; private set; }
        public void Fix() => IsFixed = true;

        /// <summary>
        /// The time from the start's message to the word that both had agreed, both as this machine got them.
        /// It holds the partner's whole round trip and the time their game took to answer, so half of it and
        /// half of the own trip bound what a batch takes. It only ever makes the default longer: how much of
        /// it was the line is not known.
        /// </summary>
        public void SetStartTrip(double startTripMs, double ownRoundTripMs)
        {
            leastMs = Math.Max(DefaultMs, (startTripMs + ownRoundTripMs) / 2 + MarginMs);
            Choose();
        }

        /// <summary>A batch came in, over a line that was there when it was made, when the own play was this far past its progress.</summary>
        public void BatchArrived(double behindMs)
        {
            batches.Add(behindMs);
            Choose();
        }

        /// <summary>A strike of the partner's came in when the own play was this far past it.</summary>
        public void InputArrived(double behindMs) => inputs.Add(behindMs);

        void Choose()
        {
            if (IsFixed) return;
            // This play's own once there are enough of them; the last play's fill in until then.
            var used = batches.Count >= Enough ? batches : batches.Concat(earlier).ToList();
            chosenMs = Math.Max(LeastMs, Math.Min(MostMs, used.Count >= Enough ? Percentile(used, 0.95) + MarginMs : leastMs));
        }

        /// <summary>For the room's next play.</summary>
        public double[] Measured => batches.Count > 0 ? batches.Skip(batches.Count - Carried).ToArray() : earlier;

        /// <summary>The partner's strikes that have come in, and the share of them later than the delay allows for.</summary>
        public int Inputs => inputs.Count;
        public double LateRate => inputs.Count == 0 ? 0 : inputs.Count(ms => ms > chosenMs) / (double)inputs.Count;
        /// <summary>From a strike to when it can be shown: the delay, or its arrival where that was later.</summary>
        public double FeedbackMs(double share) => inputs.Count == 0 ? 0 : Math.Max(chosenMs, Percentile(inputs, share));

        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "delay {0:0} ms, {1} strikes, {2:0.0}% late, strike to feedback median {3:0} ms, p95 {4:0} ms, batches behind median {5:0} ms, p95 {6:0} ms",
            chosenMs, Inputs, LateRate * 100, FeedbackMs(0.5), FeedbackMs(0.95), Percentile(batches, 0.5), Percentile(batches, 0.95));

        /// <summary>The smallest value that at least `share` of them do not exceed; 0 of none.</summary>
        static double Percentile(List<double> values, double share)
        {
            if (values.Count == 0) return 0;
            var sorted = values.OrderBy(value => value).ToList();
            return sorted[Math.Max(0, (int)Math.Ceiling(sorted.Count * share) - 1)];
        }
    }
}
