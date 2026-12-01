using System;
using System.Linq;

namespace OurTaiko
{
    // 練習モード in Play.Practice (PlayScene.ChooseMode registers it when the scene has a PracticeView).
    // The play opens paused on the pause drawer, whose setup rows are the practice menu: the measure,
    // the speed and, for a chart with branches, the route (PauseMenuView.UsePractice). The drawer's
    // first action, "Start Practice", stands where a normal play has Resume: it scrolls the lane back
    // to a two-second lead-in and plays from there at the chosen speed; a pause or the song's end stops
    // the attempt and reopens the drawer at that point or the first measure. Practice is
    // single-player, and a replay is watched in it too (ReplayMode, which plays the record instead of
    // the player).
    public class PracticeMode : PlayMode
    {
        private protected readonly PlayScene scene;
        public PracticeView View { get; }
        // Created when the countdown starts; the menu's cursor, bar list and speed.
        public PracticeProgress Progress { get; private set; }
        // Practice never evaluates branches: every branch takes the route chosen in the menu.
        public BranchRoute Branch { get; private set; } = BranchRoute.Normal;
        // What practice add-ons follow. Stopped: the attempt was paused or played to the song's end, and
        // carries what it played. Cleared: it was thrown away (practice starts again, or the menu's restart).
        public event Action<PlaySession> AttemptStopped;
        public event Action AttemptCleared;

        // The furthest any attempt has played since practice began or the pause menu's restart, as a
        // fraction of the song (YataiDON's max_progress).
        double furthest;
        // The lane is scrolling back to the preparation lead-in; playback starts when it arrives.
        bool rewinding;
        // Where a normal play left off (PlayScene.SwitchMode), in visual chart time; the first pause
        // snaps to it once.
        double? entryPosition;

        // What the menu showed when a row began to be adjusted; giving the change up puts it back.
        (double target, int speed, BranchRoute branch) kept;
        // What the menu last wrote, so a paused frame writes its texts only when they change.
        (int measure, int count, int speed, BranchRoute branch) written = (-1, -1, -1, BranchRoute.Normal);

        // Whether the menu has the route row: a chart with branches.
        private protected virtual bool ChoosesRoute => scene.Session.Chart.Branches.Count > 0;
        // The offsets in chart seconds at the chosen speed. The clock runs at it whenever it plays, so
        // these agree with chart time; a seek to a new speed must use them, not the clock's old rate.
        double AudioOffset => scene.ConfiguredAudioOffset * Progress.Speed;
        private protected double VisualOffset => scene.ConfiguredVisualOffset * Progress.Speed;
        double JudgeOffset => scene.ConfiguredJudgeOffset * Progress.Speed;

        // Before the lanes are made: the route and position a normal play passed into this practice.
        internal PracticeMode(PlayScene scene, PracticeView view, SceneSwitcher switcher)
        {
            this.scene = scene;
            View = view;
            if (switcher.TakePracticeEntry(out double position, out BranchRoute branch))
            {
                entryPosition = position;
                Branch = branch;
            }
        }

        // The route practice forces on every branch.
        internal override BranchRoute? ForcedBranch => Branch;
        // A chart missing #E/#M only plays on a fixed route, so practice does not offer normal play for
        // it (PlaySession would refuse).
        internal override bool OffersModeSwitch => scene.Session.Chart.Branches.All(b => b.HasAllRoutes);
        // Restarting is the pause menu's, and starts the attempt over.
        internal override bool RestartKey => false;
        // A paused practice previews its routes; while it plays (or rewinds) it hides what the
        // attempt skipped, and browsing measures keeps past notes.
        internal override (bool preview, bool hideSkipped) Notes(bool paused) => (paused, !paused || rewinding);

        // The add-ons. Each one is registered here and nowhere else.
        internal override void Attach()
        {
            // The last attempt's offsets and misses over the paused lane (auto play has nothing to review).
            var review = new PracticeTimingReview(() => SettingManager.EnsureInstance().Settings.play.practiceTimingReview);
            scene.Lane1.AddOverlay(review);
            AttemptStopped += attempt => review.Attempt = scene.Lane1.AutoPlay ? null : attempt;
            AttemptCleared += () => review.Attempt = null;
            // The bottom-left judgement panel shows what the lane's own counter shows.
            if (View.judgments != null)
                scene.Lane1.HudUpdated += () =>
                {
                    var (good, ok, bad, rolls) = scene.Lane1.ShownCounts;
                    View.judgments.Show(good, ok, bad, rolls);
                };
        }

        internal override bool Begin()
        {
            Progress = new PracticeProgress();
            var menu = scene.pauseMenu;
            menu.UsePractice(ChoosesRoute, MoveMeasure, StepSpeed, StepBranch);
            menu.AdjustBegan += () => kept = (Progress.Target, Progress.SpeedTenths, Branch);
            menu.AdjustCancelled += PutBack;
            Pause(true);
            return true;
        }

        // The band under the lane: the speed, the measure the cursor is on (paused) or playing, and the
        // progress bar: where the cursor or the play is in the song, and the furthest played.
        internal override void Update()
        {
            if (Progress == null) return;
            bool paused = scene.IsPaused;
            double position = paused ? Progress.Position : scene.SongTime - AudioOffset - VisualOffset;
            int measure = paused ? Progress.Measure : Progress.MeasureOf(position);
            View.ShowStrip(Progress.SpeedTenths, measure, Progress.Count);
            double now = Progress.Fraction(position, scene.Session.Chart.Duration);
            if (!paused) furthest = Math.Max(furthest, now);
            View.ShowProgress(now, furthest);
        }

        // The paused lane follows the menu's cursor; the menu takes the frame's input itself.
        internal override bool UpdatePaused()
        {
            if (rewinding) { UpdateRewind(); return true; }
            ShowPause();
            return false;
        }

        // Playing, the pause key stops the attempt on the menu. On the menu it is the scene's to
        // handle like any pause: it gives up a change being made, or chooses Start Practice.
        internal override bool TogglePause()
        {
            if (!scene.IsPaused) { AttemptStopped?.Invoke(scene.Session); Pause(false); return true; }
            return rewinding;
        }

        // The menu's first action, where a normal play resumes: the drawer slides away and the next
        // attempt starts from the chosen measure, on the chosen route and at the chosen speed.
        internal override bool Resume()
        {
            if (CanAdjust) scene.CloseMenuThen(() => { scene.RestorePads(); BeginAttempt(); }, PauseMenuView.OpenDuration);
            return true;
        }

        // The menu's restart throws the attempt away at once, and returns to the first measure with
        // the menu still open. A chart that failed to load leaves as any play does.
        internal override bool Restart()
        {
            if (scene.IsFinished) return false;
            if (!CanAdjust) return true;
            AttemptCleared?.Invoke();
            furthest = 0;
            ResetAttempt(Progress.Target);
            Pause(true);
            return true;
        }

        // Back leaves only from the menu, never while an attempt plays or the lane scrolls back.
        internal override bool Back() => !scene.PauseMenuOpen && !scene.IsFinished;

        // Practice loops back to the first measure; the attempt it just completed stopped there.
        internal override bool Finish()
        {
            AttemptStopped?.Invoke(scene.Session);
            Pause(true);
            return true;
        }

        // The route's measures for the menu, and its GOGO starts on the progress bar.
        void RefreshBars()
        {
            var chart = scene.Session.Chart;
            Progress.SetBars(chart.Bars.Where(scene.Lane1.Shown.IsPracticePreviewActive).Select(bar => bar.Time));
            View.ShowGogos(chart.Gogos.Where(g => g.On && (g.BranchId < 0 || g.Route == Branch))
                .Select(g => Progress.Fraction(g.Time, chart.Duration)));
        }

        void Pause(bool first)
        {
            if (Progress == null) return;
            scene.HaltPlayback(); rewinding = false;
            RefreshBars();
            // The cursor is visual chart time, so a bar aligns exactly even with configured offsets.
            double position = first ? TakeStart() : scene.SongTime - AudioOffset - VisualOffset;
            Progress.PauseAt(position, GameTimeline.FrameTime);
            scene.Clock.Seek(position + AudioOffset + VisualOffset, Progress.Speed);
            scene.Lane1.StopAttempt();
            Preview(position);
            // Already open after the menu's own restart: it goes back to where it opens.
            if (scene.PauseMenuOpen) { scene.HoldPauseInput(); scene.pauseMenu.FocusFirst(); }
            else scene.OpenPauseMenu();
            ShowPause();
        }

        // The first pause's cursor: the handed-over measure once, otherwise the first bar.
        double TakeStart()
        {
            double position = entryPosition.HasValue ? Progress.SnapToMeasure(entryPosition.Value) : Progress.First;
            entryPosition = null;
            return position;
        }

        // The session the lane plays (or previews) from here: the attempt at the chosen speed and route.
        private protected virtual PlaySession SessionAt(double position) =>
            PlaySession.PracticeAt(scene.Session.Chart, position + VisualOffset, scene.Session, Branch, Progress.Speed);
        // The paused lane browses on a session of its own: the stopped attempt stays the lane's
        // Session, and on the HUD, until the next one replaces it.
        void Preview(double position)
        {
            scene.Lane1.Preview = SessionAt(position);
            scene.Lane1.ResetBranchLane(position + VisualOffset);
        }
        void ResetAttempt(double position)
        {
            scene.Session = SessionAt(position);
            scene.Lane1.ResetBranchLane(position + VisualOffset);
            scene.Lane1.ResetAttempt();
        }

        void ShowPause()
        {
            Progress.Update(GameTimeline.FrameTime);
            scene.RenderNotes(Progress.Position);
            scene.SampleStage(Progress.Position);
            var now = (Progress.Measure, Progress.Count, Progress.SpeedTenths, Branch);
            if (now == written) return;
            written = now;
            string speed = Progress.Speed.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "×";
            scene.pauseMenu.ShowPractice((Progress.Measure + 1) + " / " + Progress.Count, speed, (int)Branch,
                L10n.Format("Play", "practice.start.detail", Progress.Measure + 1, speed));
        }

        // Paused on the menu, which has settled: its rows may change the practice, and it may start or restart.
        bool CanAdjust => Progress != null && scene.IsPaused && !rewinding
            && !scene.ClosingPauseMenu && !scene.InputBlocked && !scene.PauseInputHeld;

        // The setup rows, one step at a time: ka whenever a value moves, nothing at either end of its range.
        public void MoveMeasure(int direction) => Change(() =>
        {
            Progress.Move(Math.Sign(direction), GameTimeline.FrameTime);
            // Browsing only changes the preview. Build the new judgment session once on start,
            // instead of allocating chart-sized state and resetting every effect on each step.
            scene.Lane1.ResetBranchLane(Progress.Target + VisualOffset);
            scene.Clock.Seek(Progress.Target + AudioOffset + VisualOffset, Progress.Speed);
        });
        public void StepSpeed(int direction) => Change(() => Progress.ChangeSpeed(Math.Sign(direction)));
        // The route row's taps may skip one: Normal to Master.
        public void StepBranch(int direction) => Change(() => ChangeBranch(direction));

        void Change(Action change)
        {
            if (!CanAdjust) return;
            var before = (Progress.Target, Progress.SpeedTenths, Branch);
            change();
            if ((Progress.Target, Progress.SpeedTenths, Branch) != before) scene.pauseMenu.PlayMove();
            ShowPause();
        }

        // A change given up: the measure, speed and route the row had when it began.
        void PutBack()
        {
            if (Progress == null || !scene.IsPaused || rewinding) return;
            Progress.ChangeSpeed(kept.speed - Progress.SpeedTenths);
            Branch = kept.branch;
            Preview(kept.target);
            RefreshBars();
            Progress.PauseAt(kept.target, GameTimeline.FrameTime);
            scene.Clock.Seek(kept.target + AudioOffset + VisualOffset, Progress.Speed);
            ShowPause();
        }

        // Starts the next attempt as the menu's Start Practice does.
        public void StartAttempt() => scene.Resume();

        void BeginAttempt()
        {
            AttemptCleared?.Invoke();
            ResetAttempt(Progress.Target);
            rewinding = true;
            // Playback renders chart time - VisualOffset, so the scroll ends on the first played frame.
            Progress.Rewind(Progress.PlaybackStart(AudioOffset, VisualOffset, JudgeOffset) - AudioOffset - VisualOffset,
                GameTimeline.FrameTime);
        }

        void UpdateRewind()
        {
            Progress.Update(GameTimeline.FrameTime);
            scene.RenderNotes(Progress.Position);
            scene.SampleStage(Progress.Position);
            if (Progress.Scrolling) return;
            rewinding = false;
            scene.music.pitch = (float)Progress.Speed;
            scene.Clock.Seek(Progress.PlaybackStart(AudioOffset, VisualOffset, JudgeOffset), Progress.Speed);
            PlaybackStarting();
            // The preparation lead-in may start in a different section than the practice target.
            scene.Lane1.ResetBranchLane(scene.ChartTimeNow);
            scene.ResumePlayback();
        }

        // The clock stands where playback starts, before it runs.
        private protected virtual void PlaybackStarting() { }

        // A new route changes the notes and bar lines ahead, so the preview and the bar list are rebuilt
        // at the same position.
        void ChangeBranch(int direction)
        {
            var route = (BranchRoute)Math.Max((int)BranchRoute.Normal, Math.Min((int)BranchRoute.Master, (int)Branch + direction));
            if (route == Branch) return;
            Branch = route;
            Preview(Progress.Target);
            RefreshBars();
            Progress.PauseAt(Progress.Target, GameTimeline.FrameTime);
        }
    }
}
