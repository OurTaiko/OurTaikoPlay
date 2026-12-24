using System;
using System.Collections;
using System.Linq;
using OurTaiko.Remote;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OurTaiko
{
    /// <summary>
    /// Remote two-player play (PlayRequest.Remote) in Play.Double (PlayScene.ChooseMode registers it): this
    /// machine's player and a partner at theirs, on one song. 1P is above and 2P below on both machines
    /// (RemoteMatch.LocalSeat); the first lane is always the player's, wherever it is drawn, with the drum,
    /// account, settings and offsets of the side they sit on here (SceneSwitcher.Lead).
    ///
    /// The partner's lane scrolls with this machine's music, its notes fading out as they reach the judge circle,
    /// and their strikes are shown as they arrive, FeedbackDelay behind (RemotePlayout). Nothing of theirs is
    /// heard. The seats share nothing, as that would make one machine wait for the other: a kusudama is
    /// shown and popped as a balloon of each seat's own, and partner notes do not hold hands. The player's own play never waits for the network: it starts at the time
    /// both agreed, cannot be paused or restarted, and goes on alone when the partner is gone.
    /// </summary>
    public sealed class RemoteMode : PlayMode
    {
        /// <summary>
        /// The distance before the judge circle over which the partner's notes fade out, at 1920 x 1080: 90 to 95 of
        /// 1280 x 720 in the recording the look is taken from, at every scroll speed in it.
        /// </summary>
        public const double DefaultFade = 140;
        const double LeaveConfirmSeconds = 3;
        /// <summary>How much of the lead-in may be lost to a late start signal: the lane is then a second late, never the notes.</summary>
        const double LeadSlack = 1;

        readonly PlayScene scene;
        readonly SceneSwitcher switcher;
        public RemoteMatch Match { get; }
        IRemoteLink Link => Match.Link;
        public RemoteHudView Hud { get; private set; }
        /// <summary>The partner's fade; a trial tries other lengths.</summary>
        public double Fade { get; set; } = DefaultFade;
        public PlayerLane Own => scene.Lanes[0];
        public PlayerLane Partner => scene.Lanes[1];
        public RemotePlayout Playout { get; private set; }
        /// <summary>The play left before its end or never started.</summary>
        public bool Aborted { get; private set; }
        public bool IsWaiting { get; private set; }

        double progress = double.NegativeInfinity, leaveAskedAt = double.NegativeInfinity;
        bool leavePressed, suspended;

        internal RemoteMode(PlayScene scene, SceneSwitcher switcher, RemoteMatch match)
        {
            this.scene = scene;
            this.switcher = switcher;
            Match = match;
        }

        internal override bool StandardRules => true;
        internal override bool OffersModeSwitch => false;
        internal override bool Pauses => false;
        internal override bool RestartKey => false;
        internal override bool Restart() => true;
        internal override bool JoinsSeats => false;
        internal override bool Abandoned => Aborted;

        int SeatOf(int lane) => lane == 0 ? Match.LocalSeat : Match.PartnerSeat;

        internal override LaneViews Views(int seat, LaneViews own) => SeatOf(seat) == 0 ? scene.firstLane : scene.secondLane;

        /// <summary>Each lane shows what its seat agreed to play with; the player keeps their own drum sound.</summary>
        internal override PlayOptions Options(int seat, int side)
        {
            var options = OptionsOf(Match.Seats[SeatOf(seat)]);
            options.neiro = seat == 0 ? PlayOptions.ForSeat(side).neiro : PlayOptions.Mute;
            return options;
        }

        public static PlayOptions OptionsOf(RemoteSeat seat) => new PlayOptions
        {
            speed = seat.Options.Speed, inverse = seat.Options.Inverse, display = seat.Options.Display, random = (RandomMode)seat.Options.Random,
        };

        /// <summary>The song loading scene prepares both charts.</summary>
        internal override TaikoChart Chart(SongDefinition song, string course, string side, TaikoChart prepared)
            => prepared ?? throw new InvalidOperationException("A remote play's charts are prepared while it loads.");

        internal override RemotePlayout RemoteOf(int seat)
            => seat == 1 ? Playout = new RemotePlayout(Link.Partner, Link.FeedbackDelay) : null;

        /// <summary>Tells the lanes whose they are, before they are prepared; the plates and the HUD.</summary>
        internal override void Attach()
        {
            for (int i = 0; i < 2; i++)
            {
                scene.Lanes[i].Place = scene.Lanes[i].Side = SeatOf(i);
                scene.Lanes[i].Account = i == 0 ? switcher.Lead.Index() : -1;
            }
            Partner.Look = Match.Seats[Match.PartnerSeat].Don;
#if UNITY_EDITOR || DEBUG
            (Link as RemoteTrialLink)?.Attach(scene, this);
#endif
            Partner.Muted = true;
            Partner.PartnerFade = Fade;

            var controller = PlayerInfoController.EnsureInstance();
            var own = switcher.Lead == Side.P1 ? controller.Info : controller.SecondInfo;
            var partner = Match.Seats[Match.PartnerSeat].Player ?? new PlayerInfo { name = L10n.Get("Play", "remote.partner") };
            foreach (var plate in Object.FindObjectsByType<NameplateView>(FindObjectsInactive.Include))
                if (plate.gameObject.scene == scene.gameObject.scene) plate.Pin(plate.seat == Match.LocalSeat ? own : partner, plate.seat);

            if (scene.pauseButton != null) scene.pauseButton.gameObject.SetActive(false);
            var viewport = PlayfieldMask.FindViewport(scene.gameObject.scene);
            if (viewport == null) return;
            Hud = new RemoteHudView(viewport, Match.LocalSeat);
            Hud.Leave.onClick.AddListener(() => leavePressed = true);
        }

        /// <summary>The chart could not be put on the lanes: the round is given up.</summary>
        internal override void LoadFailed()
        {
            scene.resultPanel.SetActive(false);
            Link.LoadFailed("CHART_LOAD_FAILED");
            Abort(leave: false);
        }

        /// <summary>
        /// The play is loaded and its cover open, so all that is left before song time 0 is the lead-in: says
        /// so, waits for the agreed start, and answers whether it can still be met.
        /// </summary>
        internal override IEnumerator Ready()
        {
            IsWaiting = true;
            Hud?.ShowWaiting(true);
            var chart = new[] { Own.Session.Chart, Partner.Session.Chart };
            var seats = new[] { ChartDigest.Of(chart[Match.LocalSeat]), ChartDigest.Of(chart[Match.PartnerSeat]) };
            Link.Loaded(seats[0], seats[1], scene.LeadIn);
            while (!Link.Abandoned && !Link.SongZeroAt.HasValue)
            {
                if (suspended || LeaveAsked()) { Abort(leave: true); yield break; }
                yield return null;
            }
            if (Link.Abandoned) { Abort(leave: false); yield break; }
            bool inTime = Link.SongZeroAt.Value - GameTimeline.AudioNow >= scene.LeadIn - LeadSlack;
            Link.AnswerStart(inTime);
            if (!inTime) { Abort(leave: false); yield break; }
            IsWaiting = false;
            Hud?.ShowWaiting(false);
        }

        internal override double Countdown(double needed) => Link.SongZeroAt.Value - GameTimeline.AudioNow;

        void Abort(bool leave)
        {
            if (Aborted) return;
            Aborted = true;
            IsWaiting = false;
            if (leave) Link.Leave();
            scene.StartCoroutine(Return());
        }

        IEnumerator Return()
        {
            while (switcher.IsSwitching) yield return null;
            switcher.SwitchScene(switcher.ReturnScene);
        }

        /// <summary>Back, or the leave plate, twice within a few seconds; the first press says so.</summary>
        bool LeaveAsked()
        {
            bool pressed = leavePressed || InputManager.GetKeyDown(InputKey.Back);
            leavePressed = false;
            double now = GameTimeline.FrameTime;
            Hud?.ShowLeaveAsked(now - leaveAskedAt <= LeaveConfirmSeconds);
            if (!pressed) return false;
            if (now - leaveAskedAt <= LeaveConfirmSeconds) return true;
            leaveAskedAt = now;
            Hud?.ShowLeaveAsked(true);
            return false;
        }

        internal override void Suspended() => suspended = true;

        internal override void Update()
        {
            if (Aborted || scene.Lanes.Count < 2 || Own.Session == null) return;
            Hud?.ShowConnection(Link.Line, Link.PartnerState);
            if (IsWaiting || !scene.Clock.Started) return;
            Playout.Follow(Link.FeedbackDelay, GameTimeline.AudioFrameTime - Link.SongZeroAt.Value);
            // Agreed, but the other side could not start (or the room is gone) before the music began; or the server
            // says so later, to a player who was cut off meanwhile.
            if (Link.Abandoned && (scene.SongTime < 0 || Link.Voided && !scene.IsFinished)) { Abort(leave: false); return; }
            if (scene.IsFinished || switcher.IsInputBlocked) { leavePressed = false; return; }
            // The time the app was away has no presses in it, and nobody can say what they would have been.
            if (suspended || LeaveAsked()) Abort(leave: true);
        }

        /// <summary>
        /// The own drum as of this frame. A press the next frames learn of is placed no earlier than this
        /// frame's chart time (PressTimeMap, a press waiting out the input delay too), so the record is
        /// complete up to here, the judge offset taken off as from the presses. Where the music's clock
        /// jumps back the progress stays: such presses follow in their order.
        /// </summary>
        internal override void Played(double time)
        {
            if (Aborted) return;
            progress = Math.Max(progress, (time - scene.JudgeOffset) * 1000);
            Link.Report(Own.Record.Inputs, progress);
        }

        internal override void Finished() => Link.Finish(Own.Result, progress);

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

        internal override bool Back()
        {
            scene.LeavePlay(() => switcher.SwitchScene(switcher.ReturnScene));
            return true;
        }
    }
}
