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

        /// <summary>What the partner's own count and the one made here differ in; empty when they agree or either is not there yet.</summary>
        public IReadOnlyList<string> Differences() => RemoteStats.Differences(Partner, Recounted);
    }
}
