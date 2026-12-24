using System.Collections.Generic;

namespace OurTaiko.Remote
{
    /// <summary>
    /// How a remote two-player song ended on this machine, for the result screen (SceneSwitcher.RemoteOutcome).
    /// The own result is final. The partner's comes when it comes: ask while the result is shown, and until
    /// Partner is there, say it is awaited (or that they left, PartnerState), never a count of zero.
    /// </summary>
    public sealed class RemoteOutcome
    {
        public RemoteMatch Match { get; }
        /// <summary>The own play, final, and the record saved and uploaded with it.</summary>
        public PlayResult Own { get; }
        public Online.PlayRecord OwnRecord { get; }
        public string MatchId => Match.Link.MatchId;
        public RemotePartnerState PartnerState => Match.Link.PartnerState;
        /// <summary>The partner's play as their own game counted it: what is shown; null while it is not known.</summary>
        public RemoteStats Partner => Match.Link.PartnerStats;
        /// <summary>
        /// The partner's play counted here from every input of theirs, only to compare with Partner; null until
        /// all of them have arrived.
        /// </summary>
        public RemoteStats Recounted => recounted ??= Recount();
        RemoteStats recounted;
        readonly TaikoChart partnerChart;

        public RemoteOutcome(RemoteMatch match, PlayResult own, Online.PlayRecord ownRecord, TaikoChart partnerChart)
        {
            Match = match; Own = own; OwnRecord = ownRecord; this.partnerChart = partnerChart;
        }

        RemoteStats Recount()
        {
            var inputs = Match.Link.Partner;
            if (!inputs.IsWhole) return null;
            var session = new PlaySession(partnerChart);
            foreach (var (ms, type) in inputs.Inputs) session.Hit(Online.PlayRecord.IsKa(type), ms / 1000);
            session.Advance(inputs.FinalMs / 1000, false);
            return StatsOf(PlayResult.From(session, "", false));
        }

        public static RemoteStats StatsOf(PlayResult result) => new RemoteStats
        {
            Score = result.Score, Good = result.Good, Ok = result.Ok, Bad = result.Bad, MaxCombo = result.MaxCombo, Rolls = result.Rolls,
            AdLibGood = result.AdLibGood, AdLibOk = result.AdLibOk, Mines = result.Mines,
            GaugePoints = result.GaugePoints, IsClear = result.IsClear, Crown = result.StoredCrown,
        };

        /// <summary>
        /// What the partner's own count and the one made here differ in ("Score 1000/990", theirs first);
        /// empty when they agree or either is not there yet.
        /// </summary>
        public IReadOnlyList<string> Differences()
        {
            var found = new List<string>();
            var (theirs, ours) = (Partner, Recounted);
            if (theirs == null || ours == null) return found;
            void Compare(string name, object a, object b) { if (!a.Equals(b)) found.Add(name + " " + a + "/" + b); }
            Compare("Score", theirs.Score, ours.Score);
            Compare("Good", theirs.Good, ours.Good);
            Compare("Ok", theirs.Ok, ours.Ok);
            Compare("Bad", theirs.Bad, ours.Bad);
            Compare("MaxCombo", theirs.MaxCombo, ours.MaxCombo);
            Compare("Rolls", theirs.Rolls, ours.Rolls);
            Compare("AdLibGood", theirs.AdLibGood, ours.AdLibGood);
            Compare("AdLibOk", theirs.AdLibOk, ours.AdLibOk);
            Compare("Mines", theirs.Mines, ours.Mines);
            Compare("GaugePoints", theirs.GaugePoints, ours.GaugePoints);
            Compare("IsClear", theirs.IsClear, ours.IsClear);
            Compare("Crown", theirs.Crown, ours.Crown);
            return found;
        }
    }
}
