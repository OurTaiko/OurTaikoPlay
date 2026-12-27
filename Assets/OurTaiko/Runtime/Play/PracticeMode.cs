using System;
using System.Linq;

namespace OurTaiko
{
    /// <summary>
    /// 練習モード in Play.Practice (PlayScene.ChooseMode registers it when the scene has a PracticeView).
    /// The play opens paused on the pause drawer, whose setup rows are the practice menu: the measure,
    /// the speed and, for a chart with branches, the route (PauseMenuView.UsePractice); under its
    /// actions are the song options of the select screen (PauseMenuView.UseOptions), which remake the
    /// chart the paused lane previews. They are this practice's alone: nothing is saved, and the next
    /// play (the mode switch's too) has the player's own again. The drawer's
    /// first action, "Start Practice", stands where a normal play has Resume: it scrolls the lane back
    /// to a two-second lead-in and plays from there at the chosen speed. The paused lane can also be
    /// dragged, which puts the start anywhere in a measure. A pause or the song's end stops
    /// the attempt and reopens the drawer at that point or the first measure. Practice is
    /// single-player, and a replay is watched in it too (ReplayMode, which plays the record instead of
    /// the player).
    /// </summary>
    public class PracticeMode : PlayMode
    {
        private protected readonly PlayScene scene;
        public PracticeView View { get; }
        /// <summary>Created when the play begins (Begin); the menu's cursor, bar list and speed.</summary>
        public PracticeProgress Progress { get; private set; }
        /// <summary>Practice never evaluates branches: every branch takes the route chosen in the menu.</summary>
        public BranchRoute Branch { get; private set; } = BranchRoute.Normal;
        /// <summary>
        /// What practice add-ons follow, with AttemptCleared below. Stopped: the attempt was paused or
        /// played to the song's end, and carries what it played.
        /// </summary>
        public event Action<PlaySession> AttemptStopped;
        /// <summary>Cleared: it was thrown away (practice starts again, or the menu's restart).</summary>
        public event Action AttemptCleared;

        /// <summary>
        /// The furthest any attempt has played since practice began or the pause menu's restart, as a
        /// fraction of the song (YataiDON's max_progress).
        /// </summary>
        double furthest;
        /// <summary>The lane is scrolling back to the preparation lead-in; playback starts when it arrives.</summary>
        bool rewinding;
        /// <summary>
        /// Where a normal play left off (PlayScene.SwitchMode), in visual chart time; the first pause
        /// snaps to it once.
        /// </summary>
        double? entryPosition;

        /// <summary>
        /// What the menu showed when a row began to be adjusted, the song options and the chart they
        /// made included; giving the change up puts it back.
        /// </summary>
        (double target, int speed, BranchRoute branch, PlayOptions options, TaikoChart chart) kept;
        /// <summary>What the menu last wrote, so a paused frame writes its texts only when they change.</summary>
        (int measure, int count, int speed, BranchRoute branch, int options) written = (-1, -1, -1, BranchRoute.Normal, -1);

        /// <summary>The song options the drawer offers, in its order (演奏スキップ is not practice's).</summary>
        public static readonly OptionRow[] OptionRows = { OptionRow.Auto, OptionRow.Speed, OptionRow.Display, OptionRow.Inverse, OptionRow.Random, OptionRow.Neiro };
        /// <summary>The song options as the select screen steps them; null where the drawer has none (a replay).</summary>
        OptionMenu options;
        /// <summary>Counts option changes, so the menu rewrites their values.</summary>
        int optionChanges;

        /// <summary>Whether the menu has the song options: a replay is played with its record's.</summary>
        private protected virtual bool ChoosesOptions => true;
        /// <summary>Whether the menu has the route row: a chart with branches.</summary>
        private protected virtual bool ChoosesRoute => scene.Session.Chart.Branches.Count > 0;
        /// <summary>
        /// The offsets in chart seconds at the chosen speed (the two below likewise). The clock runs at it whenever it plays, so
        /// these agree with chart time; a seek to a new speed must use them, not the clock's old rate.
        /// </summary>
        double AudioOffset => scene.ConfiguredAudioOffset * Progress.Speed;
        private protected double VisualOffset => scene.ConfiguredVisualOffset * Progress.Speed;
        double JudgeOffset => scene.ConfiguredJudgeOffset * Progress.Speed;

        /// <summary>Before the lanes are made: the route and position a normal play passed into this practice.</summary>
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

        /// <summary>The route practice forces on every branch.</summary>
        internal override BranchRoute? ForcedBranch => Branch;
        /// <summary>The side's own options as they stand, on a copy: what the drawer changes never reaches them.</summary>
        internal override PlayOptions Options(int seat, int side)
        {
            var copy = base.Options(seat, side).Copy();
            copy.auto = scene.AutoPlay;
            return copy;
        }
        /// <summary>
        /// A chart missing #E/#M only plays on a fixed route, so practice does not offer normal play for
        /// it (PlaySession would refuse).
        /// </summary>
        internal override bool OffersModeSwitch => scene.Session.Chart.Branches.All(b => b.HasAllRoutes);
        /// <summary>Restarting is the pause menu's, and starts the attempt over.</summary>
        internal override bool RestartKey => false;
        /// <summary>
        /// A paused practice previews its routes; while it plays (or rewinds) it hides what the
        /// attempt skipped, and browsing measures keeps past notes.
        /// </summary>
        internal override (bool preview, bool hideSkipped) Notes(bool paused) => (paused, !paused || rewinding);

        /// <summary>The add-ons. Each one is registered here and nowhere else.</summary>
        internal override void Attach()
        {
            // The last attempt's offsets and misses over the paused lane. オート only strikes the drum:
            // its attempts are reviewed, and its strikes timed, like the player's.
            var review = new PracticeTimingReview(() => PlayerDefaults.PracticeTimingReviewOf(scene.Lane1.Account));
            scene.Lane1.AddOverlay(review);
            scene.Lane1.ShowsAutoTiming = true;
            AttemptStopped += attempt => review.Attempt = attempt;
            AttemptCleared += () => review.Attempt = null;
            // The bottom-left judgement panel shows what the lane's own counter shows.
            if (View.judgments != null)
                scene.Lane1.HudUpdated += () =>
                {
                    var (good, ok, bad, rolls) = scene.Lane1.ShownCounts;
                    View.judgments.Show(good, ok, bad, rolls);
                };
        }

        /// <summary>Practice opens paused, with the drawer's setup rows wired to it.</summary>
        internal override bool Begin()
        {
            Progress = new PracticeProgress();
            var menu = scene.pauseMenu;
            menu.UsePractice(ChoosesRoute, MoveMeasure, StepSpeed, StepBranch);
            menu.UseLaneDrag(DragLane, DropLane);
            // OptionMenu sends a 音色 the library lacks to 無音, so a scene without one offers none.
            if (ChoosesOptions && scene.hitSounds != null)
            {
                options = new OptionMenu(scene.Lane1.Options, scene.hitSounds.Count);
                menu.UseOptions(OptionRows, StepOption);
            }
            menu.AdjustBegan += () => kept = (Progress.Target, Progress.SpeedTenths, Branch, scene.Lane1.Options.Copy(), scene.Session.Chart);
            menu.AdjustCancelled += PutBack;
            Pause(true);
            return true;
        }

        /// <summary>
        /// Draws the band under the lane: the speed, the measure the cursor is on (paused) or playing, and the
        /// progress bar: where the cursor or the play is in the song, and the furthest played.
        /// </summary>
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

        /// <summary>The paused lane follows the menu's cursor; the menu takes the frame's input itself.</summary>
        internal override bool UpdatePaused()
        {
            if (rewinding) { UpdateRewind(); return true; }
            ShowPause();
            return false;
        }

        /// <summary>
        /// Playing, the pause key stops the attempt on the menu. On the menu it is the scene's to
        /// handle like any pause: it gives up a change being made, or chooses Start Practice.
        /// </summary>
        internal override bool TogglePause()
        {
            if (!scene.IsPaused) { AttemptStopped?.Invoke(scene.Session); Pause(false); return true; }
            return rewinding;
        }

        /// <summary>
        /// The menu's first action, where a normal play resumes: the drawer slides away and the next
        /// attempt starts from the chosen measure, on the chosen route and at the chosen speed.
        /// </summary>
        internal override bool Resume()
        {
            if (CanAdjust) scene.CloseMenuThen(() => { scene.RestorePads(); BeginAttempt(); }, PauseMenuView.OpenDuration);
            return true;
        }

        /// <summary>
        /// The menu's restart throws the attempt away at once, and returns to the first measure with
        /// the menu still open. A chart that failed to load leaves as any play does.
        /// </summary>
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

        /// <summary>Back leaves only from the menu, never while an attempt plays or the lane scrolls back.</summary>
        internal override bool Back() => !scene.PauseMenuOpen && !scene.IsFinished;

        /// <summary>Practice loops back to the first measure; the attempt it just completed stopped there.</summary>
        internal override bool Finish()
        {
            AttemptStopped?.Invoke(scene.Session);
            Pause(true);
            return true;
        }

        /// <summary>The route's measures for the menu, and its GOGO starts on the progress bar.</summary>
        void RefreshBars()
        {
            var chart = scene.Session.Chart;
            Progress.SetBars(chart.Bars.Where(scene.Lane1.Shown.IsPracticePreviewActive).Select(bar => bar.Time));
            View.ShowGogos(chart.Gogos.Where(g => g.On && (g.BranchId < 0 || g.Route == Branch))
                .Select(g => Progress.Fraction(g.Time, chart.Duration)));
        }

        /// <summary>Stops playback and opens the menu over a preview of the lane at the cursor.</summary>
        /// <param name="first">
        /// The cursor goes to the start (TakeStart) instead of staying where the play stopped.
        /// </param>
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

        /// <summary>The first pause's cursor: the handed-over measure once, otherwise the first bar.</summary>
        double TakeStart()
        {
            double position = entryPosition.HasValue ? Progress.SnapToMeasure(entryPosition.Value) : Progress.First;
            entryPosition = null;
            return position;
        }

        /// <summary>The session the lane plays (or previews) from here: the attempt at the chosen speed and route.</summary>
        private protected virtual PlaySession SessionAt(double position) =>
            PlaySession.PracticeAt(scene.Session.Chart, position + VisualOffset, scene.Session, Branch, Progress.Speed,
                judgeOffset: scene.ConfiguredJudgeOffset);
        /// <summary>
        /// The paused lane browses on a session of its own: the stopped attempt stays the lane's
        /// Session, and on the HUD, until the next one replaces it.
        /// </summary>
        void Preview(double position)
        {
            scene.Lane1.Preview = SessionAt(position);
            scene.Lane1.ResetBranchLane(position + VisualOffset);
        }
        /// <summary>A fresh attempt from here becomes the scene's session, and the lane starts over.</summary>
        void ResetAttempt(double position)
        {
            scene.Session = SessionAt(position);
            scene.Lane1.ResetBranchLane(position + VisualOffset);
            scene.Lane1.ResetAttempt();
        }

        /// <summary>Draws the paused lane and stage at the cursor, and writes the menu's texts when they changed.</summary>
        void ShowPause()
        {
            Progress.Update(GameTimeline.FrameTime);
            scene.RenderNotes(Progress.Position);
            scene.SampleStage(Progress.Position);
            var now = (Progress.Measure, Progress.Count, Progress.SpeedTenths, Branch, optionChanges);
            if (now == written) return;
            written = now;
            string speed = Progress.Speed.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "×";
            scene.pauseMenu.ShowPractice((Progress.Measure + 1) + " / " + Progress.Count, speed, (int)Branch,
                L10n.Format("Play", "practice.start.detail", Progress.Measure + 1, speed));
            if (options != null)
                foreach (var row in OptionRows) scene.pauseMenu.ShowOption(row, OptionPanel.ValueText(options, row, scene.hitSounds));
        }

        /// <summary>Paused on the menu, which has settled: its rows may change the practice, and it may start or restart.</summary>
        bool CanAdjust => Progress != null && scene.IsPaused && !rewinding
            && !scene.ClosingPauseMenu && !scene.InputBlocked && !scene.PauseInputHeld;

        /// <summary>The setup rows, one step at a time (the measure here, the speed and the route below): ka whenever a value moves, nothing at either end of its range.</summary>
        public void MoveMeasure(int direction) => Change(() =>
        {
            Progress.Move(Math.Sign(direction), GameTimeline.FrameTime);
            Browse();
        });

        /// <summary>
        /// How near the judge circle, in lane units, a note or bar line dragged there is taken to be on it:
        /// a quarter of a note's face.
        /// </summary>
        const double SettleDistance = 24;

        /// <summary>
        /// The paused lane was dragged by `distance` lane units (to the left goes on in the song): it
        /// follows the finger, and the cursor may stand anywhere in a measure.
        /// </summary>
        public void DragLane(float distance)
        {
            if (!CanAdjust || distance == 0) return;
            Progress.Drag(-distance / scene.Lane1.ScrollSpeed(Progress.Position, true), scene.Session.Chart.Duration, GameTimeline.FrameTime);
            Browse();
            ShowPause();
        }

        /// <summary>The finger left the lane: a note or bar line left almost on the judge circle goes onto it.</summary>
        public void DropLane()
        {
            if (!CanAdjust) return;
            var notes = scene.Session.Chart.Notes.Where(note => !note.IsAdLib && scene.Lane1.Shown.IsPracticePreviewActive(note));
            Progress.Settle(notes.Select(note => note.Time), SettleDistance / scene.Lane1.ScrollSpeed(Progress.Target, true), GameTimeline.FrameTime);
            Browse();
            ShowPause();
        }

        /// <summary>
        /// The cursor moved over the paused lane. Browsing only changes the preview: the new judgment
        /// session is built once on start, instead of allocating chart-sized state and resetting every
        /// effect on each step.
        /// </summary>
        void Browse()
        {
            scene.Lane1.ResetBranchLane(Progress.Target + VisualOffset);
            scene.Clock.Seek(Progress.Target + AudioOffset + VisualOffset, Progress.Speed);
        }
        public void StepSpeed(int direction) => Change(() => Progress.ChangeSpeed(Math.Sign(direction)));
        /// <summary>The route row's taps may skip one: Normal to Master.</summary>
        public void StepBranch(int direction) => Change(() => ChangeBranch(direction));

        /// <summary>
        /// A song option's row: the select screen's step (the speed and ランダム go round). The 音色
        /// only changes the drum sounds and オート only who strikes the next attempt; the others make the
        /// chart again, which the paused lane previews.
        /// </summary>
        public void StepOption(OptionRow row, int direction) => Change(() =>
        {
            if (options == null || direction == 0) return;
            options.Select(Array.IndexOf(OptionMenu.Rows, row));
            if (!(direction < 0 ? options.Left() : options.Right())) return;
            optionChanges++;
            if (row == OptionRow.Auto) scene.SetAutoPlay(options.Options.auto);
            else if (row == OptionRow.Neiro) scene.UseHitSounds();
            else UseChart(scene.RemakeChart(row == OptionRow.Random));
        });

        /// <summary>
        /// The lane plays a remade chart from here: the stopped attempt goes (its review with it), and
        /// the preview shows the new notes at the same position.
        /// </summary>
        void UseChart(TaikoChart chart)
        {
            AttemptCleared?.Invoke();
            scene.UseChart(chart);
            Preview(Progress.Target);
            RefreshBars();
            Progress.PauseAt(Progress.Target, GameTimeline.FrameTime);
            scene.Clock.Seek(Progress.Target + AudioOffset + VisualOffset, Progress.Speed);
        }

        void Change(Action change)
        {
            if (!CanAdjust) return;
            var before = (Progress.Target, Progress.SpeedTenths, Branch, optionChanges);
            change();
            if ((Progress.Target, Progress.SpeedTenths, Branch, optionChanges) != before) scene.pauseMenu.PlayMove();
            ShowPause();
        }

        /// <summary>A change given up: the measure, speed and route the row had when it began.</summary>
        void PutBack()
        {
            if (Progress == null || !scene.IsPaused || rewinding) return;
            Progress.ChangeSpeed(kept.speed - Progress.SpeedTenths);
            Branch = kept.branch;
            if (options != null) PutOptionsBack();
            Preview(kept.target);
            RefreshBars();
            Progress.PauseAt(kept.target, GameTimeline.FrameTime);
            scene.Clock.Seek(kept.target + AudioOffset + VisualOffset, Progress.Speed);
            ShowPause();
        }

        /// <summary>The song options the row had, and the chart they made (ランダム's flips as they fell).</summary>
        void PutOptionsBack()
        {
            var lane = scene.Lane1.Options;
            bool chartChanged = lane.speed != kept.options.speed || lane.display != kept.options.display
                || lane.inverse != kept.options.inverse || lane.random != kept.options.random;
            bool soundChanged = lane.neiro != kept.options.neiro;
            bool autoChanged = lane.auto != kept.options.auto;
            if (!chartChanged && !soundChanged && !autoChanged) return;
            lane.CopyFrom(kept.options);
            optionChanges++;
            if (autoChanged) scene.SetAutoPlay(lane.auto);
            if (chartChanged) { AttemptCleared?.Invoke(); scene.UseChart(kept.chart); }
            if (soundChanged) scene.UseHitSounds();
        }

        /// <summary>Starts the next attempt as the menu's Start Practice does.</summary>
        public void StartAttempt() => scene.Resume();

        /// <summary>Makes the next attempt and starts the lane scrolling back to its lead-in.</summary>
        void BeginAttempt()
        {
            AttemptCleared?.Invoke();
            ResetAttempt(Progress.Target);
            rewinding = true;
            // Playback renders chart time - VisualOffset, so the scroll ends on the first played frame.
            Progress.Rewind(Progress.PlaybackStart(AudioOffset, VisualOffset, JudgeOffset) - AudioOffset - VisualOffset,
                GameTimeline.FrameTime);
        }

        /// <summary>Draws the scroll back; when it arrives, playback starts at the chosen speed.</summary>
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

        /// <summary>The clock stands where playback starts, before it runs.</summary>
        private protected virtual void PlaybackStarting() { }

        /// <summary>
        /// Steps the route, between Normal and Master. A new route changes the notes and bar lines ahead, so the preview and the bar list are rebuilt
        /// at the same position.
        /// </summary>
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
