using System.Collections.Generic;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Remote
{
    /// <summary>Where the partner stands in the play.</summary>
    public enum RemotePartnerState { Playing, Reconnecting, Finished, Left }

    /// <summary>This machine's own connection to the room: being made again, or gone for good without the partner having left.</summary>
    public enum RemoteLine { Up, Reconnecting, Lost }

    /// <summary>What a seat plays: its block and the options it is prepared with, as both machines agreed.</summary>
    public sealed class RemoteSeat
    {
        public string Course = "Oni", Side = "single";
        /// <summary>
        /// Only the options are used (Speed, Inverse, Display, Random, Flipped): ChartModifiers.Apply(chart, Options).
        /// Flipped is filled once the seat's player has prepared their chart.
        /// </summary>
        public Online.PlayRecord Options = new Online.PlayRecord();
        public PlayerInfo Player;
        /// <summary>The Don of a player who is not at this machine (RemotePartner); null: the seat's plain one.</summary>
        public Chara.DonLook? Don;

        /// <summary>What a member of a room set, and the notes ランダム flipped as far as they are known.</summary>
        public static RemoteSeat Of(Member member)
        {
            var setup = member.Setup ?? new Setup();
            var seat = new RemoteSeat
            {
                Course = setup.Course, Side = setup.Side, Player = new PlayerInfo { name = member.Nickname },
                Options = new Online.PlayRecord { Speed = setup.Speed, Inverse = setup.Inverse, Display = setup.Display, Random = setup.Random },
            };
            seat.Options.Flipped.AddRange(member.Flipped);
            return seat;
        }
    }

    /// <summary>
    /// One song of remote two-player play, as PlayRequest.Remote carries it. The seats are the server's: 0 is 1P,
    /// drawn above on both machines, 1 is 2P, drawn below. At a cabinet of the hall one may play alone, at either seat.
    /// </summary>
    public sealed class RemoteMatch
    {
        /// <summary>By seat; null for one at which nobody plays.</summary>
        public RemoteSeat[] Seats = { new RemoteSeat(), new RemoteSeat() };
        /// <summary>The seat of this machine's player; the other is the partner's.</summary>
        public int LocalSeat;
        public int PartnerSeat => 1 - LocalSeat;
        /// <summary>There is no partner: the link never says anything of one.</summary>
        public bool IsAlone => Seats[PartnerSeat] == null;
        /// <summary>What everybody who shows this round draws its stage with (Room.stage_seed); 0 from a server that sends none.</summary>
        public uint StageSeed;
        public IRemoteLink Link;
    }

    /// <summary>
    /// The play's side of the connection. Everything is called and answered on the main thread, and nothing
    /// waits: the play never depends on the network for its own drum.
    /// </summary>
    public interface IRemoteLink
    {
        /// <summary>The id both scores carry (ScoreMatch.Id); null until this player has agreed to the start, and again when the start is taken back.</summary>
        string MatchId { get; }

        /// <summary>The song is here and the own seat's chart is made: the audio's hash and the notes ランダム flipped.</summary>
        void Prepared(string audioHash, IReadOnlyList<int> flipped);
        /// <summary>The notes flipped in the partner's chart; null until they are known.</summary>
        IReadOnlyList<int> PartnerFlipped { get; }
        /// <summary>The charts are made and the audio is ready (ChartDigest of 1P's and 2P's, null for a seat at which nobody plays); leadSeconds is what the start needs.</summary>
        void Loaded(string digest1P, string digest2P, double leadSeconds);
        /// <summary>The song could not be loaded.</summary>
        void LoadFailed(string error);
        /// <summary>GameTimeline.AudioNow at which song time 0 falls; null until agreed.</summary>
        double? SongZeroAt { get; }
        /// <summary>Whether the play can still be in time for SongZeroAt; asked for once it is known.</summary>
        void AnswerStart(bool ok);
        /// <summary>The round was given up before the play began (a load failed, the start was voided, the partner left).</summary>
        bool Abandoned { get; }
        /// <summary>
        /// The server said itself that the match will not be: there is nothing to go on playing, even where the
        /// music has begun. An abandoned round that is not voided lost the connection without a word on it.
        /// </summary>
        bool Voided { get; }

        /// <summary>
        /// The own drum so far: the whole of PlayRecord.Inputs (only what is new is sent) and the chart time in ms,
        /// judge offset taken off, up to which it is complete. Every played frame.
        /// </summary>
        void Report(List<(double Ms, int Type)> inputs, double progressMs);
        /// <summary>The own play reached its end.</summary>
        void Finish(PlayResult result, double finalMs);
        /// <summary>The player left the play before its end.</summary>
        void Leave();

        /// <summary>The partner's drum as it has arrived.</summary>
        RemoteInputs Partner { get; }
        /// <summary>As last heard: what the partner does while the own connection is lost is not known (Line).</summary>
        RemotePartnerState PartnerState { get; }
        RemoteLine Line { get; }
        /// <summary>What the partner's own game counted; null until it said so.</summary>
        RemoteStats PartnerStats { get; }
        /// <summary>
        /// How far behind the drawn chart the partner's strikes are shown, in seconds. It may change until song
        /// time 0, as the lead-in's arrivals are measured; from then on it is constant.
        /// </summary>
        double FeedbackDelay { get; }
    }

    /// <summary>A finished play's counts as its own machine reported them.</summary>
    public sealed class RemoteStats
    {
        public int Score, Good, Ok, Bad, MaxCombo, Rolls, AdLibGood, AdLibOk, Mines;
        public double GaugePoints;
        public bool IsClear;
        public Crown Crown;

        /// <summary>As the protocol carries them.</summary>
        public static RemoteStats Of(PlayStats stats) => new RemoteStats
        {
            Score = stats.Score, Good = stats.Good, Ok = stats.Ok, Bad = stats.Bad, MaxCombo = stats.MaxCombo, Rolls = stats.Rolls,
            AdLibGood = stats.AdLibGood, AdLibOk = stats.AdLibOk, Mines = stats.Mines,
            GaugePoints = stats.Gauge, IsClear = stats.Cleared, Crown = (Crown)stats.Crown,
        };

        /// <summary>
        /// What a player's own count and one made here differ in ("Score 1000/990", theirs first); empty when they
        /// agree or either is not there yet.
        /// </summary>
        public static IReadOnlyList<string> Differences(RemoteStats theirs, RemoteStats ours)
        {
            var found = new List<string>();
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
