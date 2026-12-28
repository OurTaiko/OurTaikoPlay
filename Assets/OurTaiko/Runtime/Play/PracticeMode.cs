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
    /// the attempt and reopens the drawer at that point or the first measure.
    /// With a range chosen (Ranges: a preset section or the player's own measures) every attempt is one
    /// pass of it, from its start to its end wherever the lane was browsed to, and Retry (the restart
    /// key, the touch button) starts it over. With auto repeat on a finished pass begins the next, until
    /// the player pauses it, puts the sticks down (PracticeRest) or, while オート strikes, strikes the drum
    /// themselves. Practice is
    /// single-player, and a replay is watched in it too (ReplayMode, which plays the record instead of
    /// the player).
    /// </summary>
    public class PracticeMode : PlayMode
    {
        private protected readonly PlayScene scene;
        public PracticeView View { get; }
        /// <summary>Created when the play begins (Begin); the menu's cursor, bar list and speed.</summary>
        public PracticeProgress Progress { get; private set; }
        /// <summary>What attempts cover. The cursor only looks: neither browsing the lane nor a stop changes the range.</summary>
        public PracticeRanges Ranges { get; } = new PracticeRanges();
        /// <summary>The passes of the range finished as the practice stands now; ClearPasses says what starts them over.</summary>
        public PracticePasses Passes { get; private set; } = new PracticePasses();
        readonly PracticeRest rest = new PracticeRest();
        bool HasRange => Ranges.Selected.HasValue;
        /// <summary>Practice never evaluates branches: every branch takes the route chosen in the menu.</summary>
        public BranchRoute Branch { get; private set; } = BranchRoute.Normal;
        /// <summary>
        /// What practice add-ons follow, with AttemptCleared below. Stopped: the attempt was paused or
        /// played to its end (the song's, the range's), and carries what it played.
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
        /// <summary>The drawer is sliding away before an attempt, and whether the focus was lost meanwhile: it comes back instead.</summary>
        bool closing, lostFocus;
        /// <summary>What PracticeRest is told of: the chart time and the 不可 of the last played frame.</summary>
        double playedTo;
        int playedBad;
        /// <summary>The attempt that was stopped last, until it is cleared: what the review shows (ShowReview).</summary>
        PlaySession stopped;
        PracticeTimingReview review;
        bool retryShown;
        /// <summary>
        /// Where a normal play left off (PlayScene.SwitchMode), in visual chart time; the first pause
        /// snaps to it once.
        /// </summary>
        double? entryPosition;

        /// <summary>
        /// What the menu showed when a row began to be adjusted, the song options, the chart they
        /// made, the range and its passes included; giving the change up puts it back.
        /// </summary>
        (double target, int speed, BranchRoute branch, PlayOptions options, TaikoChart chart, PracticeRanges ranges, PracticePasses passes) kept;
        /// <summary>What the menu last wrote, so a paused frame writes its texts only when they change.</summary>
        (int measure, int count, int speed, BranchRoute branch, int options, int range) written = (-1, -1, -1, BranchRoute.Normal, -1, -1);

        /// <summary>The song options the drawer offers, in its order (演奏スキップ is not practice's).</summary>
        public static readonly OptionRow[] OptionRows = { OptionRow.Auto, OptionRow.Speed, OptionRow.Display, OptionRow.Inverse, OptionRow.Random, OptionRow.Neiro };
        /// <summary>The song options as the select screen steps them; null where the drawer has none (a replay).</summary>
        OptionMenu options;
        /// <summary>Counts option changes, so the menu rewrites their values; the other counts the range's.</summary>
        int optionChanges, rangeChanges;

        /// <summary>Whether the menu has the song options: a replay is played with its record's.</summary>
        private protected virtual bool ChoosesOptions => true;
        /// <summary>Whether a part of the song can be chosen to practise (Ranges).</summary>
        private protected virtual bool ChoosesRange => true;
        /// <summary>Whether the menu has the route row: a chart with branches.</summary>
        private protected virtual bool ChoosesRoute => scene.Session.Chart.Branches.Count > 0;
        /// <summary>
        /// The offsets in chart seconds at the chosen speed (the two below likewise). The clock runs at it whenever it plays, so
        /// these agree with chart time; a seek to a new speed must use them, not the clock's old rate.
        /// </summary>
        double AudioOffset => scene.ConfiguredAudioOffset * Progress.Speed;
        private protected double VisualOffset => scene.ConfiguredVisualOffset * Progress.Speed;
        double JudgeOffset => scene.ConfiguredJudgeOffset * Progress.Speed;
        /// <summary>Where the song clock stands, in the cursor's visual chart time.</summary>
        double PlayedPosition => scene.SongTime - AudioOffset - VisualOffset;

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
        /// <summary>
        /// The key is Retry, for a range. Restarting is the pause menu's, another action: it forgets the
        /// passes and stays on the menu.
        /// </summary>
        internal override bool RestartKey => HasRange;
        internal override bool RestartByKey() { Retry(); return true; }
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
            review = new PracticeTimingReview(() => PlayerDefaults.PracticeTimingReviewOf(scene.Lane1.Account));
            scene.Lane1.AddOverlay(review);
            scene.Lane1.ShowsAutoTiming = true;
            AttemptStopped += attempt => { stopped = attempt; ShowReview(); };
            AttemptCleared += () => stopped = review.Attempt = null;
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
            if (ChoosesRange)
            {
                menu.UsePracticeRange(StepScope, StepSection, StepFirst, StepLast, _ => ToggleRepeats());
                View.UseRetry(Retry);
            }
            menu.UseLaneDrag(DragLane, DropLane);
            // OptionMenu sends a 音色 the library lacks to 無音, so a scene without one offers none.
            if (ChoosesOptions && scene.hitSounds != null)
            {
                options = new OptionMenu(scene.Lane1.Options, scene.hitSounds.Count);
                menu.UseOptions(OptionRows, StepOption);
            }
            menu.AdjustBegan += () => kept = (Progress.Target, Progress.SpeedTenths, Branch, scene.Lane1.Options.Copy(), scene.Session.Chart,
                Ranges.Copy(), Passes.Copy());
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
            double position = paused ? Progress.Position : PlayedPosition;
            int measure = paused ? Progress.Measure : Progress.MeasureOf(position);
            View.ShowStrip(Progress.SpeedTenths, measure, Progress.Count);
            double now = Progress.Fraction(position, scene.Session.Chart.Duration);
            if (!paused) furthest = Math.Max(furthest, now);
            View.ShowProgress(now, furthest);
            bool retry = HasRange && (!scene.IsPaused || rewinding);
            if (retry != retryShown) View.ShowRetry(retryShown = retry);
        }

        /// <summary>
        /// A played frame of a range: whether the player has stopped it, then whether the pass is over. It
        /// ends a judge window after the range does, so that its last note can still be hit late, or at
        /// the song's end if that comes first; the music fades out meanwhile. Empty measures that begin
        /// after the song's end are played to their own.
        /// </summary>
        internal override void Played(double time)
        {
            if (!(Ranges.Selected is PracticeRange range)) return;
            if (StoppedByPlayer(time, range))
            {
                StopAttempt();
                scene.pauseMenu.WaitForDrum();
                return;
            }
            double wait = scene.Session.BadWindowMs / 1000 + Math.Max(0, JudgeOffset);
            double end = range.End + wait, songEnd = scene.SongEndNow();
            if (songEnd > range.Start) end = Math.Min(end, songEnd);
            if (time >= end) EndAttempt();
            else if (time > end - wait) scene.music.SetAudioFade(SongEnd.Fade(time - (end - wait), wait));
        }

        /// <summary>
        /// Whether the player's drum says to stop: put down while the range repeats (PracticeRest), or
        /// struck while オート plays. A strike in the lead-in is only a player getting ready.
        /// </summary>
        bool StoppedByPlayer(double time, PracticeRange range)
        {
            double seconds = Math.Max(0, time - Math.Max(playedTo, range.Start)) / Progress.Speed;
            int missed = scene.Session.Bad - playedBad;
            playedTo = time; playedBad = scene.Session.Bad;
            if (scene.AutoPlay) return DrumStruck && time >= range.Start;
            if (DrumStruck) { rest.Strike(); return false; }
            return Ranges.Repeats && rest.Play(seconds, missed);
        }

        /// <summary>The player struck the drum in this frame, on the keys or the touch drum, whether or not オート has the lane.</summary>
        bool DrumStruck => scene.Lane1.Input.PressesThisFrame.Count > 0;

        /// <summary>The paused lane follows the menu's cursor; the menu takes the frame's input itself.</summary>
        internal override bool UpdatePaused()
        {
            if (rewinding) { UpdateRewind(); return true; }
            ShowPause();
            return false;
        }

        /// <summary>
        /// Playing, the pause key stops the attempt on the menu; a range's stops while the lane scrolls
        /// back too. On the menu it is the scene's to
        /// handle like any pause: it gives up a change being made, or chooses Start Practice.
        /// </summary>
        internal override bool TogglePause()
        {
            if (scene.IsPaused && !rewinding) return false;
            if (!rewinding || HasRange) StopAttempt();
            return true;
        }

        /// <summary>
        /// Stops the attempt on the menu, where it stands. One that was still scrolling back stands
        /// nowhere yet: the menu opens on the range's start.
        /// </summary>
        void StopAttempt()
        {
            AttemptStopped?.Invoke(scene.Session);
            Pause(rewinding);
        }

        /// <summary>
        /// A range must not begin to play to nobody: it stops while the lane scrolls back, and the drawer
        /// sliding away comes back. Playing, it pauses as any play does.
        /// </summary>
        internal override bool LostFocus()
        {
            if (!HasRange) return false;
            if (closing) lostFocus = true;
            else if (rewinding) StopAttempt();
            else return false;
            return true;
        }

        /// <summary>
        /// The menu's first action, where a normal play resumes: the drawer slides away and the next
        /// attempt starts from the chosen measure (or the range's start), on the chosen route and at the
        /// chosen speed.
        /// </summary>
        internal override bool Resume()
        {
            if (!CanAdjust) return true;
            closing = true; lostFocus = false;
            scene.CloseMenuThen(() =>
            {
                closing = false;
                if (lostFocus) { scene.OpenPauseMenu(); return; }
                scene.RestorePads();
                rest.Reset();
                BeginAttempt(Progress.Position);
            }, PauseMenuView.OpenDuration);
            return true;
        }

        /// <summary>
        /// The restart key and the touch button: the range starts over from its start. On the menu that is
        /// its first action; a lane already scrolling back goes there anyway. Nothing in Free.
        /// </summary>
        public void Retry()
        {
            if (!HasRange || scene.InputBlocked) return;
            if (scene.PauseMenuOpen) { if (CanAdjust) scene.pauseMenu.resume.onClick.Invoke(); return; }
            if (scene.IsPaused) return;
            double from = PlayedPosition;
            scene.HaltPlayback();
            rest.Reset();
            BeginAttempt(from);
        }

        /// <summary>
        /// The menu's restart throws the attempt away at once, and the passes with it, and returns to the
        /// first measure (or the range's) with the menu still open. A chart that failed to load leaves as
        /// any play does.
        /// </summary>
        internal override bool Restart()
        {
            if (scene.IsFinished) return false;
            if (!CanAdjust) return true;
            AttemptCleared?.Invoke();
            furthest = 0;
            ClearPasses();
            ResetAttempt(Progress.Target);
            Pause(true);
            return true;
        }

        /// <summary>Back leaves only from the menu, never while an attempt plays or the lane scrolls back.</summary>
        internal override bool Back() => !scene.PauseMenuOpen && !scene.IsFinished;

        /// <summary>
        /// The song's end: practice loops back to the first measure; the attempt it just completed stopped
        /// there. A range ends in Played, which has seen to the song's end already.
        /// </summary>
        internal override bool Finish()
        {
            if (!HasRange) EndAttempt();
            return true;
        }

        /// <summary>
        /// The attempt played to its end: a pass of the range is counted, and a repeating one begins again
        /// at once. Otherwise the menu opens at the start. A pass nobody struck in is not counted and does
        /// not repeat.
        /// </summary>
        void EndAttempt()
        {
            var attempt = scene.Session;
            bool resting = HasRange && Ranges.Repeats && !scene.AutoPlay && rest.EndPass();
            if (HasRange && !resting) { Passes.Complete(attempt); ShowPasses(); }
            AttemptStopped?.Invoke(attempt);
            if (!HasRange || !Ranges.Repeats || resting)
            {
                Pause(true, HasRange);
                if (HasRange) scene.pauseMenu.WaitForDrum();
                return;
            }
            double from = PlayedPosition;
            scene.HaltSong();
            BeginAttempt(from);
        }

        /// <summary>The practice changed what a pass is (its range, speed, route, chart or who strikes): the finished ones no longer compare.</summary>
        void ClearPasses()
        {
            Passes.Clear();
            ShowPasses();
            ShowReview();
        }

        /// <summary>The review over the paused lane: the attempt that was stopped, or the last finished pass while that one has nothing judged.</summary>
        void ShowReview() => review.Attempt = HasRange && !HasJudged(stopped) ? Passes.Last : stopped;
        static bool HasJudged(PlaySession attempt) => attempt != null
            && attempt.Good + attempt.Ok + attempt.Bad + attempt.AdLibGood + attempt.AdLibOk > 0;

        void ShowPasses()
        {
            var last = Passes.Last;
            View.ShowPasses(HasRange, Passes.Completed, last != null ? (last.Good, last.Ok, last.Bad) : null);
        }

        /// <summary>The range on the drawer's rows and the progress bar, with its passes.</summary>
        void ShowRange()
        {
            rangeChanges++;
            double end = scene.Session.Chart.Duration;
            (double, double) Part(PracticeRange range) => (Progress.Fraction(range.Start, end), Progress.Fraction(range.End, end));
            var selected = Ranges.Selected;
            View.ShowRange(Ranges.Scope == PracticeScope.Preset ? Ranges.Sections.Select(Part).ToArray() : Array.Empty<(double, double)>(),
                selected.HasValue ? Part(selected.Value) : null);
            scene.pauseMenu.ShowPracticeRange(new PracticeRangeRows
            {
                Scope = Ranges.Scope, Repeats = Ranges.Repeats,
                Section = Ranges.Section + 1, Sections = Ranges.Sections.Count,
                First = (selected?.First ?? 0) + 1, Last = (selected?.Last ?? 0) + 1,
            });
            ShowPasses();
        }

        /// <summary>The notes the paused lane shows on the route; an Ad-Lib is hidden until it is hit.</summary>
        System.Collections.Generic.IEnumerable<ChartNote> PreviewNotes =>
            scene.Session.Chart.Notes.Where(note => !note.IsAdLib && scene.Lane1.Shown.IsPracticePreviewActive(note));

        /// <summary>The route's measures for the menu and the range, and its GOGO starts on the progress bar.</summary>
        void RefreshBars()
        {
            var chart = scene.Session.Chart;
            Progress.SetBars(chart.Bars.Where(scene.Lane1.Shown.IsPracticePreviewActive).Select(bar => bar.Time));
            if (ChoosesRange)
            {
                Ranges.SetChart(Progress.Bars, PreviewNotes.Select(note => (note.Time, note.IsLong ? note.EndTime : note.Time)), chart.Duration);
                ShowRange();
            }
            View.ShowGogos(chart.Gogos.Where(g => g.On && (g.BranchId < 0 || g.Route == Branch))
                .Select(g => Progress.Fraction(g.Time, chart.Duration)));
        }

        /// <summary>Stops playback and opens the menu over a preview of the lane at the cursor.</summary>
        /// <param name="first">
        /// The cursor goes to the start (TakeStart) instead of staying where the play stopped.
        /// </param>
        /// <param name="ringOut">The drum struck last is heard to its end: a range may end right after its last note.</param>
        void Pause(bool first, bool ringOut = false)
        {
            if (Progress == null) return;
            if (ringOut) scene.HaltSong(); else scene.HaltPlayback();
            scene.music.SetAudioFade(1);
            rewinding = false;
            RefreshBars();
            // The cursor is visual chart time, so a bar aligns exactly even with configured offsets.
            double position = first ? TakeStart() : PlayedPosition;
            Progress.PauseAt(position, GameTimeline.FrameTime);
            scene.Clock.Seek(position + AudioOffset + VisualOffset, Progress.Speed);
            scene.Lane1.StopAttempt();
            Preview(position);
            // Already open after the menu's own restart: it goes back to where it opens.
            if (scene.PauseMenuOpen) { scene.HoldPauseInput(); scene.pauseMenu.FocusFirst(); }
            else scene.OpenPauseMenu();
            ShowPause();
        }

        /// <summary>Where practice starts: the handed-over measure once, otherwise the range's start or the first bar.</summary>
        double TakeStart()
        {
            double position = entryPosition.HasValue ? Progress.SnapToMeasure(entryPosition.Value) : Ranges.Selected?.Start ?? Progress.First;
            entryPosition = null;
            return position;
        }

        /// <summary>
        /// The session the lane plays (or previews) from here: the attempt at the chosen speed and route.
        /// Which notes it has is the chart's alone: no offset moves one across its start or its `end`
        /// (null: the preview, and an attempt that plays on to the song's end).
        /// </summary>
        private protected virtual PlaySession SessionAt(double position, double? end) =>
            PlaySession.PracticeAt(scene.Session.Chart, position, scene.Session, Branch, Progress.Speed,
                judgeOffset: scene.ConfiguredJudgeOffset, end: end);
        /// <summary>
        /// The paused lane browses on a session of its own: the stopped attempt stays the lane's
        /// Session, and on the HUD, until the next one replaces it.
        /// </summary>
        void Preview(double position)
        {
            scene.Lane1.Preview = SessionAt(position, null);
            scene.Lane1.ResetBranchLane(position + VisualOffset);
        }
        /// <summary>A fresh attempt from here becomes the scene's session, and the lane starts over.</summary>
        void ResetAttempt(double position, double? end = null)
        {
            scene.Session = SessionAt(position, end);
            scene.Lane1.ResetBranchLane(position + VisualOffset);
            scene.Lane1.ResetAttempt();
        }

        /// <summary>Draws the paused lane and stage at the cursor, and writes the menu's texts when they changed.</summary>
        void ShowPause()
        {
            Progress.Update(GameTimeline.FrameTime);
            scene.RenderNotes(Progress.Position);
            scene.SampleStage(Progress.Position);
            var now = (Progress.Measure, Progress.Count, Progress.SpeedTenths, Branch, optionChanges, rangeChanges);
            if (now == written) return;
            written = now;
            string speed = Progress.Speed.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "×";
            scene.pauseMenu.ShowPractice((Progress.Measure + 1) + " / " + Progress.Count, speed, (int)Branch,
                Ranges.Selected is PracticeRange range ? L10n.Format("Play", "practice.again.detail", TextOf(range), speed)
                    : L10n.Format("Play", "practice.start.detail", Progress.Measure + 1, speed));
            if (options != null)
                foreach (var row in OptionRows) scene.pauseMenu.ShowOption(row, OptionPanel.ValueText(options, row, scene.hitSounds));
        }

        static string TextOf(PracticeRange range) => range.First == range.Last ? L10n.Format("Play", "practice.range.one", range.First + 1)
            : L10n.Format("Play", "practice.range", range.First + 1, range.Last + 1);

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
            Progress.Settle(PreviewNotes.Select(note => note.Time), SettleDistance / scene.Lane1.ScrollSpeed(Progress.Target, true), GameTimeline.FrameTime);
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
        public void StepSpeed(int direction) => Change(() =>
        {
            int before = Progress.SpeedTenths;
            Progress.ChangeSpeed(Math.Sign(direction));
            if (Progress.SpeedTenths != before) ClearPasses();
        });
        /// <summary>The route row's taps may skip one: Normal to Master.</summary>
        public void StepBranch(int direction) => Change(() => ChangeBranch(direction));

        /// <summary>
        /// The range's rows, one step at a time. The scope leaves the lane where it is; a section and
        /// either end of the player's own range bring it to what they moved.
        /// </summary>
        public void StepScope(int direction) => ChangeRange(() => Ranges.StepScope(Math.Sign(direction), Progress.Target), null);
        public void StepSection(int direction) => ChangeRange(() => Ranges.StepSection(Math.Sign(direction)), range => range.Start);
        public void StepFirst(int direction) => ChangeRange(() => Ranges.StepFirst(Math.Sign(direction)), range => range.Start);
        public void StepLast(int direction) => ChangeRange(() => Ranges.StepLast(Math.Sign(direction)), range => Progress.Bars[range.Last]);
        public void ToggleRepeats() => ChangeRange(Ranges.ToggleRepeats, null);

        void ChangeRange(Func<bool> step, Func<PracticeRange, double> shows) => Change(() =>
        {
            var before = Ranges.Selected;
            if (!step()) return;
            ShowRange();
            if (!Nullable.Equals(Ranges.Selected, before)) ClearPasses();
            if (shows == null || !(Ranges.Selected is PracticeRange range)) return;
            Progress.ScrollTo(shows(range), GameTimeline.FrameTime);
            Browse();
        });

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
            if (row == OptionRow.Auto) { scene.SetAutoPlay(options.Options.auto); ClearPasses(); }
            else if (row == OptionRow.Neiro) scene.UseHitSounds();
            else UseChart(scene.RemakeChart(row == OptionRow.Random));
        });

        /// <summary>
        /// The lane plays a remade chart from here: the stopped attempt goes (its review and the passes
        /// with it), and the preview shows the new notes at the same position.
        /// </summary>
        void UseChart(TaikoChart chart)
        {
            AttemptCleared?.Invoke();
            ClearPasses();
            scene.UseChart(chart);
            Preview(Progress.Target);
            RefreshBars();
            Progress.PauseAt(Progress.Target, GameTimeline.FrameTime);
            scene.Clock.Seek(Progress.Target + AudioOffset + VisualOffset, Progress.Speed);
        }

        void Change(Action change)
        {
            if (!CanAdjust) return;
            var before = (Progress.Target, Progress.SpeedTenths, Branch, optionChanges, rangeChanges);
            change();
            if ((Progress.Target, Progress.SpeedTenths, Branch, optionChanges, rangeChanges) != before) scene.pauseMenu.PlayMove();
            ShowPause();
        }

        /// <summary>A change given up: the measure, speed, route and range the row had when it began, and the passes finished on them.</summary>
        void PutBack()
        {
            if (Progress == null || !scene.IsPaused || rewinding) return;
            Progress.ChangeSpeed(kept.speed - Progress.SpeedTenths);
            Branch = kept.branch;
            if (options != null) PutOptionsBack();
            Preview(kept.target);
            RefreshBars();
            if (ChoosesRange)
            {
                Ranges.Restore(kept.ranges);
                Passes = kept.passes;
                ShowRange();
                ShowReview();
            }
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

        /// <summary>Makes the next attempt, of the range or from the cursor, and starts the lane scrolling back to its lead-in.</summary>
        /// <param name="lane">Where the lane stands: a range's attempt scrolls back from there, wherever the range starts.</param>
        void BeginAttempt(double lane)
        {
            AttemptCleared?.Invoke();
            scene.music.SetAudioFade(1);
            var range = Ranges.Selected;
            if (range.HasValue)
            {
                Progress.AimAt(range.Value.Start, lane, GameTimeline.FrameTime);
                // The movie and the lyrics follow the clock: they are there by the time the lane is.
                scene.Clock.Seek(Progress.PlaybackStart(AudioOffset, VisualOffset, JudgeOffset), Progress.Speed);
            }
            ResetAttempt(Progress.Target, range?.End);
            rest.BeginPass();
            playedTo = double.NegativeInfinity; playedBad = 0;
            rewinding = true;
            // Playback renders chart time - VisualOffset, so the scroll ends on the first played frame.
            Progress.Rewind(Progress.PlaybackStart(AudioOffset, VisualOffset, JudgeOffset) - AudioOffset - VisualOffset,
                GameTimeline.FrameTime);
        }

        /// <summary>Draws the scroll back; when it arrives, playback starts at the chosen speed.</summary>
        void UpdateRewind()
        {
            if (DrumStruck) rest.Strike();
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
            ClearPasses();
            Preview(Progress.Target);
            RefreshBars();
            Progress.PauseAt(Progress.Target, GameTimeline.FrameTime);
        }
    }
}
