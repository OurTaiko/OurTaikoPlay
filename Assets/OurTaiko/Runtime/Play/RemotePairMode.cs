using OurTaiko.Remote;

namespace OurTaiko
{
    /// <summary>
    /// Remote two-player play, in Play.Double: this machine's player and a partner at theirs, on one song. 1P is
    /// above and 2P below on both machines (RemoteMatch.LocalSeat); the first lane is always the player's, wherever
    /// it is drawn (RemoteMode).
    ///
    /// The partner's lane scrolls with this machine's music, its notes fading out as they reach the judge circle,
    /// and their strikes are shown as they arrive, FeedbackDelay behind (RemotePlayout). Nothing of theirs is
    /// heard. The seats share nothing, as that would make one machine wait for the other: a kusudama is
    /// shown and popped as a balloon of each seat's own, and partner notes do not hold hands. The player's own play
    /// goes on alone when the partner is gone.
    /// </summary>
    public sealed class RemotePairMode : RemoteMode
    {
        /// <summary>
        /// The distance before the judge circle over which the partner's notes fade out, at 1920 x 1080: 90 to 95 of
        /// 1280 x 720 in the recording the look is taken from, at every scroll speed in it.
        /// </summary>
        public const double DefaultFade = 140;

        /// <summary>The partner's fade; a trial tries other lengths.</summary>
        public double Fade { get; set; } = DefaultFade;
        public PlayerLane Partner => scene.Lanes[1];
        public RemotePlayout Playout { get; private set; }

        internal RemotePairMode(PlayScene scene, SceneSwitcher switcher, RemoteMatch match) : base(scene, switcher, match) { }

        internal override bool JoinsSeats => false;

        internal override LaneViews Views(int seat, LaneViews own) => SeatOf(seat) == 0 ? scene.firstLane : scene.secondLane;

        internal override RemotePlayout RemoteOf(int seat)
            => seat == 1 ? Playout = new RemotePlayout(Link.Partner, Link.FeedbackDelay) : null;

        internal override void Attach()
        {
            base.Attach();
            Own.Place = Match.LocalSeat;
            Partner.Place = Partner.Side = Match.PartnerSeat;
            Partner.Account = -1;
            Partner.Look = Match.Seats[Match.PartnerSeat].Don;
#if UNITY_EDITOR || DEBUG
            (Link as RemoteTrialLink)?.Attach(scene, this);
#endif
            Partner.Muted = true;
            Partner.PartnerFade = Fade;
        }

        private protected override void Pin(NameplateView plate)
        {
            if (plate.seat == Match.LocalSeat) base.Pin(plate);
            else plate.Pin(Match.Seats[Match.PartnerSeat].Player ?? new PlayerInfo { name = L10n.Get("Play", "remote.partner") }, plate.seat);
        }

        internal override void Update()
        {
            if (Aborted || scene.Lanes.Count < 2 || Own.Session == null) return;
            Hud?.ShowConnection(Link.Line, Link.PartnerState);
            if (!IsWaiting && scene.Clock.Started) Playout.Follow(Link.FeedbackDelay, GameTimeline.AudioFrameTime - Link.SongZeroAt.Value);
            base.Update();
        }

        /// <summary>
        /// The partner's ending shows with the player's own once all they struck has been shown; the play does
        /// not wait for it.
        /// </summary>
        internal override bool PlaysEnding(PlayerLane lane)
            => lane == Own || Playout.HasReached(SongEnd.Of(Partner.Session.Chart) - SongEnd.LastNoteDelay + Partner.Session.BadWindowMs / 1000);

        /// <summary>What is left of the partner's strikes is shown under the ending, on the clock that runs on without the music.</summary>
        internal override void Ending(double time) => Partner.Advance(time);

        /// <summary>
        /// The player's own play goes to the result screen and to their account (SceneSwitcher.Lead); the
        /// partner's is never kept here. RemoteOutcome has both sides for the result.
        /// </summary>
        internal override bool ShowResult()
        {
            var outcome = new RemoteOutcome(Match, Own.Result, Own.Record, Partner.Session.Chart);
            foreach (string difference in outcome.Differences()) Log.Warn("Remote", "The partner's count differs from the one made here: " + difference);
            switcher.ShowResult(KeepsScore ? scene.Song : null, new SeatResult(Own.Result, Own.Record));
            switcher.RemoteOutcome = outcome;
            return true;
        }

#if UNITY_EDITOR || DEBUG
        /// <summary>A trial's play is not a score.</summary>
        bool KeepsScore => !(Link is RemoteTrialLink);
#else
        const bool KeepsScore = true;
#endif
    }
}
