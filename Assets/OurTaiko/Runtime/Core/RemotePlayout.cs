using System;

namespace OurTaiko
{
    /// <summary>
    /// Plays the partner's drum (RemoteInputs) into their session in remote two-player play. The chart is
    /// drawn at this machine's time T; the partner's judgments run behind it, up to min(T − Delay, W), where
    /// W is how far their drum has arrived with nothing missing, and only forward. While W stands still so
    /// do they: a strike that has not arrived is not a miss. Each stretch takes its inputs first, in the order
    /// they were judged, then the windows, tails and branches that passed, as ReplayFeed's does, so however
    /// the inputs were cut into batches the play counts the same.
    ///
    /// Behind by a little (a late batch), the judgments run on at CatchUpRate until they are level, so what
    /// arrived together is not shown in one frame. Behind by more than Backlog, they are brought level at
    /// once with Silent set: the lane then only restores its state, without the strikes' effects.
    /// </summary>
    public sealed class RemotePlayout
    {
        /// <summary>Seconds of chart time.</summary>
        public const double Backlog = 0.25;
        public const double CatchUpRate = 2;
        /// <summary>The most inputs a frame of a silent catch-up judges.</summary>
        public const int InputsPerFrame = 256;

        readonly RemoteInputs inputs;
        /// <summary>How far behind the drawn chart the partner's strikes are shown, in seconds.</summary>
        public double Delay { get; private set; }
        bool fixedDelay;
        /// <summary>The chart time the partner has been judged up to (with their judge offset taken off).</summary>
        public double JudgedTo { get; private set; } = double.NegativeInfinity;
        /// <summary>Whether what is being judged is too old for its effects to be shown.</summary>
        public bool Silent { get; private set; }
        /// <summary>The partner's judgments wait for inputs that have not arrived.</summary>
        public bool IsStarved { get; private set; }
        double drawnTo = double.NegativeInfinity;
        int next;

        public RemotePlayout(RemoteInputs inputs, double delay)
        {
            this.inputs = inputs;
            Delay = Math.Max(0, delay);
        }

        /// <summary>
        /// The delay as it is known in a frame at `songTime`: it is measured during the lead-in, and what it is
        /// at song time 0 holds for the play. A longer one makes the judgments wait where they are.
        /// </summary>
        public void Follow(double delay, double songTime)
        {
            if (fixedDelay) return;
            Delay = Math.Max(0, delay);
            fixedDelay = songTime >= 0;
        }

        /// <summary>Whether everything up to a chart time has been judged, or all there will ever be.</summary>
        public bool HasReached(double time) => JudgedTo >= time || inputs.IsWhole && JudgedTo >= inputs.FinalMs / 1000;

        /// <summary>A frame that draws the chart at `drawn`.</summary>
        /// <param name="struck">Each strike (ka, right) before the session judges it.</param>
        /// <returns>Whether a silent catch-up judged anything: the lane shows where the play now stands.</returns>
        public bool Advance(double drawn, PlaySession session, Action<bool, bool> struck)
        {
            double step = double.IsInfinity(drawnTo) ? 0 : Math.Max(0, drawn - drawnTo);
            drawnTo = Math.Max(drawnTo, drawn);
            double complete = inputs.CompleteMs / 1000;
            IsStarved = drawn - Delay > complete;
            double target = Math.Min(drawn - Delay, complete);
            if (!(target > JudgedTo)) { Silent = false; return false; }
            // A catch-up that a frame's limit cut short goes on to the end.
            if (target - JudgedTo > Backlog) Silent = true;
            if (!Silent) { Judge(Math.Min(target, JudgedTo + step * CatchUpRate), session, struck, int.MaxValue); return false; }
            if (Judge(target, session, struck, InputsPerFrame)) Silent = false;
            return true;
        }

        /// <returns>False when the limit was reached before `to`.</returns>
        bool Judge(double to, PlaySession session, Action<bool, bool> struck, int limit)
        {
            for (; next < inputs.Inputs.Count && inputs.Inputs[next].Ms / 1000 <= to; next++)
            {
                if (limit-- == 0) return false;
                var (ms, type) = inputs.Inputs[next];
                double at = ms / 1000;
                bool ka = Online.PlayRecord.IsKa(type);
                // A resync of the sender's music can leave an earlier time after a later one.
                JudgedTo = Math.Max(JudgedTo, at);
                struck(ka, Online.PlayRecord.IsRight(type));
                session.Hit(ka, at);
            }
            JudgedTo = Math.Max(JudgedTo, to);
            session.Advance(to, false);
            return true;
        }
    }
}
