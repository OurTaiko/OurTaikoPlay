using System;
using System.Collections;
using OurTaiko.Remote;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OurTaiko
{
    /// <summary>
    /// A remote room's song (PlayRequest.Remote) as this machine's player plays it (PlayScene.ChooseMode registers
    /// it): on the first lane, with the drum, account, settings and offsets of the side they sit on here
    /// (SceneSwitcher.Lead), as the seat the room gave them (RemoteMatch.LocalSeat). The play never waits for the
    /// network: it starts at the time agreed with the server, tells it of every strike, cannot be paused or
    /// restarted, and goes on when the connection is gone.
    ///
    /// By itself it is the play of a player alone at a cabinet, in Play.Single, whose result is as any single
    /// play's. RemotePairMode adds the partner.
    /// </summary>
    public class RemoteMode : PlayMode
    {
        const double LeaveConfirmSeconds = 3;
        /// <summary>How much of the lead-in may be lost to a late start signal: the lane is then a second late, never the notes.</summary>
        const double LeadSlack = 1;

        private protected readonly PlayScene scene;
        private protected readonly SceneSwitcher switcher;
        public RemoteMatch Match { get; }
        private protected IRemoteLink Link => Match.Link;
        public RemoteHudView Hud { get; private set; }
        public PlayerLane Own => scene.Lanes[0];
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
        internal override bool Abandoned => Aborted;

        /// <summary>The room's seat a lane belongs to.</summary>
        private protected int SeatOf(int lane) => lane == 0 ? Match.LocalSeat : Match.PartnerSeat;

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

        /// <summary>The song loading scene prepares the charts.</summary>
        internal override TaikoChart Chart(SongDefinition song, string course, string side, TaikoChart prepared)
            => prepared ?? throw new InvalidOperationException("A remote play's charts are prepared while it loads.");

        /// <summary>Tells the own lane whose it is, before it is prepared; the plate and the HUD.</summary>
        internal override void Attach()
        {
            Own.Side = Match.LocalSeat;
            foreach (var plate in Object.FindObjectsByType<NameplateView>(FindObjectsInactive.Include))
                if (plate.gameObject.scene == scene.gameObject.scene) Pin(plate);

            if (scene.pauseButton != null) scene.pauseButton.gameObject.SetActive(false);
            var viewport = PlayfieldMask.FindViewport(scene.gameObject.scene);
            if (viewport == null) return;
            Hud = new RemoteHudView(viewport, Match);
            Hud.Leave.onClick.AddListener(() => leavePressed = true);
        }

        /// <summary>Whose a nameplate of the scene is.</summary>
        private protected virtual void Pin(NameplateView plate) => plate.Pin(RemoteDirector.OwnPlayer(), Match.LocalSeat);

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
            var digests = new string[2];
            for (int lane = 0; lane < scene.Lanes.Count; lane++) digests[SeatOf(lane)] = ChartDigest.Of(scene.Lanes[lane].Session.Chart);
            Link.Loaded(digests[0], digests[1], scene.LeadIn);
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
            switcher.ReturnToMenu();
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
            if (Aborted || IsWaiting || !scene.Clock.Started) return;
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

        internal override bool Back()
        {
            scene.LeavePlay(switcher.ReturnToMenu);
            return true;
        }
    }
}
