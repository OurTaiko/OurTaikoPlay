using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// 段位道場's play scene (YataiDON DanGameScreen): one lane plays the course's songs in turn.
    /// Each song gets a new PlaySession, so its branches and their counters start over at 普通譜面
    /// (OpenTaiko resets them at every #NEXTSONG too), while the course's soul gauge, score,
    /// judgments and the running combo carry on (PlayerLane.SharedGauge / Carry). The exams are
    /// judged by DanProgress: a less exam fails the moment its allowance is used up, a more exam
    /// when its song (or the course) ends. Every song plays out, music and all, even after an exam
    /// has failed; once its music has finished the course goes on to the next song. When the course
    /// is over (the last song, or an exam failed) it ends as a normal play does (SongEnd): 合格 /
    /// 不合格 starts two seconds after the last note while the music fades out under it, and the
    /// result follows once that ending has played.
    /// Before each song the doors close over the lane with its title (DanBetween), and the song
    /// begins once they have parted and its title has gone from the lane. Pause offers resume,
    /// restart (the whole course) and back (the course select); the doors, the music's tail and the
    /// delays to the result wait while it is paused.
    /// </summary>
    public sealed class DanPlayScene : PlaySceneBase
    {
        public DanPlayView view;
        [Tooltip("The touch drum; Settings > Play > Enable Drumpad for Single Player Mode turns it on or off.")]
        public DrumPad drumPad;
        public TMP_Text title, subtitle, resultText;
        public GameObject pausePanel, resultPanel;
        public PauseMenuView pauseMenu;
        public Button pauseButton, resultRestart, resultBack;
        public AudioClip danFailed, fusumaClose, fusumaOpen;
        [Tooltip("anim/dani_between (Nijiiro): the doors' and the title's clip.")]
        public TextAsset betweenTimeline;

        /// <summary>Between songs the music waits at most 20 s past the last note (a long silent tail).</summary>
        const double MaxTail = 20;

        public PlayerLane Lane { get; private set; }
        public PlaySession Session => Lane?.Session;
        public DanRun Run { get; private set; }
        public DanProgress Progress { get; private set; }
        public SoulGauge Gauge { get; private set; }
        public int SongIndex { get; private set; }
        public bool IsPaused { get; private set; }
        public bool IsFinished { get; private set; }
        public bool SongEnded { get; private set; }
        public double SongTime => songClock.Time;
        public double BetweenStartedAt { get; private set; } = double.NaN;
        /// <summary>Milliseconds since the doors started, on the pause-aware clock.</summary>
        public double BetweenElapsedMs => PlayNow * 1000 - BetweenStartedAt;
        /// <summary>A failed exam ended the course with this song: it plays out, then 不合格 and the result.</summary>
        public bool FailedOut { get; private set; }

        readonly SongClock songClock = new SongClock();
        [Tooltip("Each song's background movie behind the lane.")]
        public BackgroundMovieView movie;
        [Tooltip("The backdrop: the stage catalog's DAN set, the same for every song of a course.")]
        public StageView stage;
        double movieOffset;
        readonly List<PlayResult> songResults = new List<PlayResult>();
        readonly List<Online.PlayRecord> songRecords = new List<Online.PlayRecord>();
        SceneSwitcher switcher;
        SongDefinition song;
        SongInfo displayInfo;
        double audioOffset, visualOffset, judgeOffset;
        JudgeWindows? judgeWindows;
        int playedAudioOffsetMs, songMaxCombo;
        bool autoPlay, closingPauseMenu, betweenOpened;
        double songEndedAt, lastNoteEnd, musicEndedAt = double.NaN;
        /// <summary>The course's result, set at its end. This and the fields below are for after the course's end: its ending, under which the music fades out.</summary>
        DanPlayResult courseResult;
        double endingDuration, endingStartedAt, endedAt;
        bool resultShown;
        /// <summary>The time spent paused, and when the current pause began (NaN while not paused), for PlayNow: real time less the time spent paused, in seconds.</summary>
        double pausedTotal, pausedAt = double.NaN;
        double PlayNow => (double.IsNaN(pausedAt) ? GameTimeline.FrameTime : pausedAt) - pausedTotal;
        LumenClip betweenClip;
        int resumeFrame = -1, pauseOpenedFrame = -1;
        readonly List<DrumPad> pausedPads = new List<DrumPad>();

        public double ChartTime => TjaTime.Truncate(SongTime - audioOffset);
        internal override double ChartTimeNow => ChartTime;
        /// <summary>The music's position as it is heard (PlayScene.HeardTime): what the movie and the lyrics are shown by.</summary>
        internal double HeardTime => SongTime - AudioEngine.EnsureInstance().Timing.HeardLag;
        PressTimeMap pressTimes;
        internal override double ChartTimeAt(double inputTime) => TjaTime.Truncate(pressTimes.At(inputTime));
        internal override double JudgeOffset => judgeOffset;
        internal override bool AcceptsHits => songClock.Started && !switcher.IsInputBlocked && !IsPaused && !IsFinished && !SongEnded;
        internal override float MovieLaneAlpha => movie != null ? movie.LaneAlpha : 1;

        IEnumerator Start()
        {
            switcher = SceneSwitcher.EnsureInstance();
            PlayfieldMask.Cover(this);
            switcher.PracticeMode = false; switcher.SeatLeadAlone();
            switcher.SceneChanging += PrepareToLeave;
            if (stage != null) stage.Setup(System.Array.Empty<string>());
            Run = switcher.CurrentDan;
            if (Run == null && switcher.SelectedDan != null && switcher.SelectedDan.IsPlayable) Run = new DanRun(switcher.SelectedDan);
            if (Run == null)
            {
                Log.Warn("Play", "No 段位 course is selected; returning to the course select.", this);
                switcher.SwitchScene(SceneSwitcher.DanSelectScene);
                yield break;
            }
            var options = PlayOptions.ForSeat(switcher.Lead.Index());
            autoPlay = options.auto;
            var playSettings = SettingManager.EnsureInstance().Settings.play;
            playedAudioOffsetMs = playSettings.audioOffsetMs;
            judgeOffset = autoPlay ? 0 : playSettings.judgeOffsetMs / 1000.0;
            judgeWindows = playSettings.CustomJudgeWindows;
            InputManager.DrumDelay = Math.Min(Math.Max(0, playSettings.inputDelayMs), PlaySettings.InputDelayMaxMs) / 1000.0;
            RoundButton.Over(pauseButton).DrawPause();
            pauseButton.onClick.AddListener(TogglePause);
            pauseMenu.resume.onClick.AddListener(Resume);
            pauseMenu.restart.onClick.AddListener(Restart);
            pauseMenu.back.onClick.AddListener(Back);
            // Back leaves for the course select, not the song select.
            pauseMenu.LabelBack("Common", "back");
            resultRestart.onClick.AddListener(Restart);
            resultBack.onClick.AddListener(Back);
            pausePanel.SetActive(false); resultPanel.SetActive(false);
            if (drumPad != null)
            {
                drumPad.Use(playSettings.DrumPadLayout, playSettings.DrumPadSizePercent);
                drumPad.gameObject.SetActive(playSettings.singlePlayerDrumPad);
            }
            hitAudio.PrepareAudioEffects(balloonPop, kusudamaPop, adLibHit, mineHit, danFailed, fusumaClose, fusumaOpen);
            betweenClip = betweenTimeline != null ? LumenClip.Parse(betweenTimeline.text) : LumenClip.Empty;
            try
            {
                for (int i = 0; i < Run.Count; i++) Run.Charts[i] ??= PlayScene.PrepareChart(Run.Resolved(i));
                var statistics = Run.Charts.Select(ShinuchiScoring.Of).ToList();
                Progress = new DanProgress(Run.Entry.Course, statistics.Select(s => s.JudgeableNotes).ToList());
                var routeNotes = Enumerable.Range(0, 3).Select(r => statistics.Sum(s => s.RouteNotes[r])).ToList();
                Gauge = SoulGauge.Dan(Run.Entry.Songs.Select(s => (s.GaugeCourse, s.Level)).ToList(), routeNotes);
                Lane = new PlayerLane(this, 0, firstLane, options, autoPlay, new Online.PlayRecord()) { SharedGauge = Gauge, DrumSeat = switcher.Lead.Index() };
                ShowCourse();
                BeginSong(0);
            }
            catch (Exception error)
            {
                Log.Exception("Play", error);
                IsFinished = true; resultPanel.SetActive(true);
                resultText.text = L10n.Format("Dan", "play.loadFailed", error.Message);
            }
            if (IsFinished) yield break;
            // The first song's doors and clock start once the curtain has opened, as PlayScene's.
            while (switcher.IsInputBlocked) yield return null;
            StartSong();
        }

        /// <summary>
        /// The next song on the same lane: a new session (so branches start over), the effects timed
        /// on the old chart cleared, and the course's counts carried into the lane's HUD.
        /// </summary>
        void BeginSong(int index)
        {
            SongIndex = index;
            song = Run.Song(index);
            var playSettings = SettingManager.EnsureInstance().Settings.play;
            audioOffset = (song.audioOffsetMs + song.measuredOffsetMs + (double)playSettings.audioOffsetMs) / 1000.0;
            visualOffset = song.visualOffsetMs / 1000.0;
            var session = new PlaySession(Run.Charts[index], judgeOffset, null, 1, judgeWindows);
            foreach (string warning in session.Chart.Warnings) Log.Warn("Play", "Ignored TJA command: " + warning);
            Lane.Record.AudioOffsetMs = (int)Math.Round((audioOffset + judgeOffset) * 1000);
            Lane.Record.VisualOffsetMs = (int)Math.Round((visualOffset - judgeOffset) * 1000);
            Lane.Record.Inputs.Clear();
            Lane.Record.SetOptions(Lane.Options, session.Chart);
            Lane.Prepare(session);
            Lane.ResetEffects();
            Lane.ResetBranchLane(0);
            // YataiDON's end_time: the last note (or roll end) to be judged.
            lastNoteEnd = session.Chart.Notes.Count > 0 ? session.Chart.Notes.Max(n => n.IsLong ? n.EndTime : n.Time) : session.Chart.Duration;
            don = Lane.Don; ka = Lane.Ka;
            displayInfo = song.ReadDisplayInfo();
            title.text = displayInfo.Title;
            pauseMenu.ShowSong(displayInfo.Title);
            subtitle.text = displayInfo.Subtitle;
            music.StopAudio();
            var audio = Run.TakeAudio(index);
            if (audio != null) song.SetPreparedAudio(audio);
            music.SetAudioSong(song);
            if (movie != null) { movieOffset = song.MovieOffset(); movie.Load(song.moviePath); }
            LoadLyrics(song, firstLane.transform);
            SongEnded = false; songMaxCombo = 0; musicEndedAt = double.NaN;
            Progress.Update(default, Gauge.Percent);
            ShowExams();
        }

        /// <summary>
        /// Starts the song's doors and its clock.
        /// The doors close and part again over the song's title (hidden songs keep it back), which
        /// stays on the lane until their animation ends (frame 366); only then does the song begin,
        /// with the same lead as a normal play (2 s, or more when its OFFSET asks for it), so no note
        /// shows while the title does.
        /// </summary>
        void StartSong()
        {
            var session = Session;
            double lead = DanBetween.TotalMs / 1000 + Math.Max(2, session.Chart.Offset + 2 - audioOffset - Math.Min(0, judgeOffset));
            BetweenStartedAt = PlayNow * 1000; betweenOpened = false;
            bool hidden = Run.Entry.Songs[SongIndex].Ref.Hidden;
            ShowBetweenText(hidden ? "？？？" : displayInfo.Title, hidden ? "" : displayInfo.Subtitle);
            hitAudio.PlayAudioOneShot(fusumaClose);
            songClock.Start(GameTimeline.AudioNow, lead);
            // Behind the lead as silence where the output can (PlayScene.LeadInMusic).
            music.StopAudio();
            music.SeekAudio(0);
            if (music.AudioLength() > 0 && music.PlayAudioAfter(lead)) songClock.TrackLeadsIn(GameTimeline.AudioNow, lead);
            else StartDueMusic();
        }

        /// <summary>Starts the music once the song clock has reached the track's start; a track that is already over by then is skipped.</summary>
        void StartDueMusic()
        {
            if (songClock.TrackDue(GameTimeline.AudioNow) is not double position) return;
            music.StopAudio();
            if (position >= music.AudioLength()) { songClock.SkipTrack(); return; }
            music.SeekAudio(position);
            music.PlayAudio();
            songClock.TrackStarted(GameTimeline.AudioNow, AudioEngine.EnsureInstance().Timing.StartDelay);
        }

        void Update()
        {
            ShowBetween();
            if (switcher == null || switcher.IsInputBlocked || !songClock.Started || Lane == null) return;
            if (IsFinished) { UpdateEnding(); return; }
            TickSong();
            if (closingPauseMenu || Time.frameCount == resumeFrame || Time.frameCount == pauseOpenedFrame) return;
            if (InputManager.GetKeyDown(InputKey.Back) || InputManager.GetKeyDown(InputKey.Pause)) { TogglePause(); return; }
            if (InputManager.GetKeyDown(InputKey.Restart)) { Restart(); return; }
            if (IsPaused) { pauseMenu.HandleInput(); return; }
            double time = ChartTime;
            if (!SongEnded) Lane.Advance(time);
            Lane.ShowVisuals(time, time - visualOffset, false, false);
            if (kusudama != null) kusudama.ShowTime(time);
            if (!SongEnded)
            {
                songMaxCombo = Math.Max(songMaxCombo, Lane.DisplayCombo);
                if (Progress.Update(Stats(), Gauge.Percent).Count > 0) hitAudio.PlayAudioOneShot(danFailed);
                // YataiDON's end_time: once the last note is judged the song is over for the exams;
                // its music plays out before the next one (capped, for a long silent tail).
                if (time > lastNoteEnd + Math.Max(0, judgeOffset) + Session.BadWindowMs / 1000) EndSong();
            }
            // The course over: its ending from this song's end, the music fading out under it.
            else if (Progress.IsEnded) { if (time >= SongEndNow()) Finish(); }
            else if (double.IsNaN(musicEndedAt))
            {
                if (MusicOver()) musicEndedAt = PlayNow;
            }
            // The music has finished: the next song.
            else NextSong();
            ShowExams();
        }

        /// <summary>The frame's step of the song clock, following the music where it plays, and with it the press times, the movie and the lyrics.</summary>
        void TickSong()
        {
            double? playback = music.AudioClockPosition(songClock.Rate);
            // The position is read a moment after the frame's time was taken; the clock is told where the
            // track was at that time.
            if (playback.HasValue) playback -= (GameTimeline.AudioNow - GameTimeline.AudioFrameTime) * songClock.Rate;
            songClock.Update(GameTimeline.AudioFrameTime, playback);
            pressTimes.Frame(GameTimeline.InputFrameTime, SongTime - audioOffset, Time.frameCount);
            StartDueMusic();
            double heard = HeardTime;
            if (movie != null) movie.Show(heard - movieOffset, songClock.Rate, !IsPaused);
            ShowLyrics(heard);
        }

        /// <summary>The song's end (SongEnd), as PlayScene's.</summary>
        public double SongEndNow() => SongEnd.Of(Session.Chart, judgeOffset);

        /// <summary>The song's music has played out (or it has none), or its tail has run 20 s past the last note.</summary>
        bool MusicOver()
        {
            double audio = music.AudioLength();
            return audio <= 0 || SongTime >= audio || PlayNow - songEndedAt >= MaxTail;
        }

        DanSongStats Stats() => new DanSongStats
        {
            Good = Session.Good, Ok = Session.Ok, Bad = Session.Bad, Rolls = Session.Rolls, Score = Session.Score, MaxCombo = songMaxCombo,
            AdLibGood = Session.AdLibGood, AdLibOk = Session.AdLibOk, Mines = Session.MinesHit,
        };

        /// <summary>The song is over for the exams: those judged at a song's end are, and the song's result and record are kept.</summary>
        void EndSong()
        {
            SongEnded = true;
            songEndedAt = PlayNow;
            Progress.Update(Stats(), Gauge.Percent);
            if (Progress.EndSong().Count > 0) hitAudio.PlayAudioOneShot(danFailed);
            // A failed exam before the last song ends the course with this one; it still plays out.
            if (Progress.IsEnded && !Progress.IsLastSong) FailedOut = true;
            var result = PlayResult.From(Session, song.ScoreKey, autoPlay, playedAudioOffsetMs, Lane.Options);
            result.Side = Run.Resolved(SongIndex).Side;
            result.Title = displayInfo.Title; result.Subtitle = displayInfo.Subtitle;
            // save_song_score: a song counts as cleared unless the course failed out on it.
            result.IsClear = !FailedOut;
            songResults.Add(result);
            songRecords.Add(Lane.Record.Copy());
        }

        /// <summary>Carries the finished song's counts and combo into the lane and starts the next song.</summary>
        void NextSong()
        {
            var finished = Stats();
            Lane.Carry += finished;
            Lane.ComboCarry = Lane.DisplayCombo;
            Progress.Next();
            BeginSong(SongIndex + 1);
            StartSong();
        }

        /// <summary>The course's end: input stops and 合格 or 不合格 plays over the lane while the music fades out.</summary>
        void Finish()
        {
            IsFinished = true;
            DisableDrumPads();
            pauseButton.interactable = false;
            var total = Progress.Total;
            courseResult = new DanPlayResult
            {
                Run = Run, Progress = Progress, Verdict = Progress.Verdict(), Songs = songResults.ToArray(), Records = songRecords.ToArray(),
                Score = total.Score, MaxCombo = total.MaxCombo, GaugePoints = Gauge.Points, AutoPlay = autoPlay,
                CustomJudge = judgeWindows.HasValue,
            };
            if (firstLane.ending != null) firstLane.ending.BeginDan(courseResult.Verdict > 0);
            Lane?.DonChara?.OnEnding(courseResult.Verdict > 0, total.Bad);
            endingDuration = firstLane.ending != null ? firstLane.ending.Duration : 0;
            endingStartedAt = GameTimeline.FrameTime;
            endedAt = ChartTime;
        }

        /// <summary>
        /// Plays the course's ending, then shows the result.
        /// The song clock runs on under the ending and the music fades out linearly over it; the
        /// result follows once it has played. A course finished while paused (tests) carries the
        /// lane on in real time.
        /// </summary>
        void UpdateEnding()
        {
            if (courseResult == null || resultShown) return;
            TickSong();
            double elapsed = GameTimeline.FrameTime - endingStartedAt;
            double time = Math.Max(ChartTime, endedAt + elapsed);
            Lane.ShowVisuals(time, time - visualOffset, false, false);
            if (firstLane.ending != null) firstLane.ending.ShowTime(Math.Min(elapsed, endingDuration));
            music.SetAudioFade(SongEnd.Fade(elapsed, endingDuration));
            if (elapsed < endingDuration) return;
            resultShown = true;
            music.StopAudio();
            // The result screen says its announce as it opens.
            switcher.ShowDanResult(courseResult);
        }

        // ---------------------------------------------------------------- HUD

        /// <summary>The course plate, and the gauge's border plate and cell at the gauge exam's red border.</summary>
        void ShowCourse()
        {
            var course = Run.Entry.Course;
            string language = SettingManager.EnsureInstance().Settings.general.Language;
            view.frame.sprite = view.frames[Mathf.Clamp(course.Color, 0, view.frames.Length - 1)];
            view.horiName.text = course.Title(language);
            view.horiName.Squeeze(200);
            // dan_info.lua: the gauge's border plate overhangs its threshold cell by 24 px.
            var gauge = course.Exams.FirstOrDefault(e => e.Type == DanExamType.Gauge);
            view.gaugePlate.gameObject.SetActive(gauge != null && gauge.Course.Red > 0);
            if (view.gaugeCell != null) view.gaugeCell.gameObject.SetActive(view.gaugePlate.gameObject.activeSelf);
            // The exam's red border in cells (a cell is 2 %): the gauge's red track ends there.
            firstLane.soulGauge.DanBorderCell = gauge != null && gauge.Course.Red > 0 ? Math.Max(1, Math.Min(SoulGaugeView.Cells, gauge.Course.Red / 2)) : 0;
            if (firstLane.soulGauge.DanBorderCell > 0)
            {
                int cell = firstLane.soulGauge.DanBorderCell;
                double x = 738 + SoulGaugeView.CellWidth * cell - SoulGaugeView.CellWidth / 2.0 - 1;
                view.gaugePlate.anchoredPosition = new Vector2(Mathf.Max(0, Mathf.Floor((float)(x - 586 + 24) + 0.5f)), view.gaugePlate.anchoredPosition.y);
                // The cabinet's white strip, centred on that cell over the bar (YataiDON ships it but does not draw it).
                if (view.gaugeCell != null) view.gaugeCell.anchoredPosition = new Vector2(Mathf.Floor((float)x - 14 + 0.5f), view.gaugeCell.anchoredPosition.y);
                view.gaugeValue.text = gauge.Caption(gauge.Course.Red);
            }
            view.between.gameObject.SetActive(false);
        }

        /// <summary>YataiDON draw_exam_row for each exam other than the gauge, up to three rows.</summary>
        void ShowExams()
        {
            var exams = Run.Entry.Course.Exams;
            int slot = 0;
            for (int i = 0; i < exams.Count && slot < view.rows.Length; i++)
            {
                if (exams[i].Type == DanExamType.Gauge) continue;
                ShowRow(view.rows[slot++], exams[i], Progress.View(i, !IsFinished));
            }
            for (; slot < view.rows.Length; slot++) view.rows[slot].root.gameObject.SetActive(false);
        }

        /// <summary>One exam row: badge, icon, caption, bar and count; under a per-song exam, the earlier songs' own bars and counts.</summary>
        void ShowRow(DanPlayView.ExamRowView row, DanExam exam, DanExamView state)
        {
            row.root.gameObject.SetActive(true);
            bool all = !exam.PerSong;
            row.badge.sprite = view.badges[all ? 0 : 1 + Math.Min(SongIndex, 2)];
            row.frameBackAll.enabled = row.frameFrontAll.enabled = all;
            row.overlay1.enabled = row.overlay2.enabled = !all;
            row.icon.sprite = view.icons[(int)exam.Type];
            row.caption.text = state.HasBorder ? exam.Caption(state.Red) : "―";
            float full = all ? 972 : 648;
            if (state.Failed) Fill(row.bar, row.rainbow, view.barFail, null, full, "fail", false);
            else Fill(row.bar, row.rainbow, BarSprite(state.BarState, false), all ? view.rainbowAll : view.rainbow, full * state.Progress, state.BarState, false);
            row.failed.enabled = state.Failed;
            ShowDigits(row.digits, state.Failed || !state.HasBorder ? "" : state.Counter.ToString(), view.valueDigits, 528, 56, false);
            row.percent.enabled = false;
            for (int j = 0; j < row.songs.Length; j++)
            {
                var sub = row.songs[j];
                bool shown = !all;
                sub.root.gameObject.SetActive(shown);
                if (!shown) continue;
                // A song before the one playing: its own bar and count (not reached yet: the stub only).
                bool reached = j < SongIndex && exam.BorderFor(j) != null;
                sub.track.enabled = sub.front.enabled = sub.chip.enabled = reached;
                sub.chip.sprite = view.songChips[Math.Min(j, view.songChips.Length - 1)];
                if (reached) Fill(sub.bar, sub.rainbow, BarSprite(state.SongState[j], true), view.songRainbow, 234 * state.SongProgress[j], state.SongState[j], true);
                else { sub.bar.enabled = false; sub.rainbow.enabled = false; }
                ShowDigits(sub.digits, reached ? state.SongCounter[j].ToString() : "", view.songDigits, 1478, 20, true);
            }
        }

        Sprite BarSprite(string state, bool song)
        {
            switch (state)
            {
                case "up_50": return song ? view.songRed : view.barRed;
                case "up_80": return song ? view.songGold : view.barGold;
                case "down_80": return song ? view.songDown80 : view.barDown80;
                default: return song ? view.songMax : view.barMax;
            }
        }

        /// <summary>Draws a bar at a width. A full bar ("max") is the scrolling rainbow; the others stretch their colour across the width.</summary>
        void Fill(Image bar, RawImage rainbow, Sprite sprite, Texture rainbowTexture, float width, string state, bool song)
        {
            bool empty = width <= 0.01f || state == "empty";
            bool rainbowOn = !empty && state == "max" && rainbowTexture != null;
            bar.enabled = !empty && !rainbowOn;
            rainbow.enabled = rainbowOn;
            if (bar.enabled)
            {
                bar.sprite = sprite;
                bar.rectTransform.sizeDelta = new Vector2(width, bar.rectTransform.sizeDelta.y);
            }
            if (rainbowOn)
            {
                rainbow.texture = rainbowTexture;
                float tw = rainbowTexture.width, period = tw / 2;
                float phase = period - (float)(GameTimeline.FrameTime * (period * 60.0 / 80.0) % period);
                rainbow.uvRect = new Rect(phase / tw, 0, width / tw, 1);
                rainbow.rectTransform.sizeDelta = new Vector2(width, rainbow.rectTransform.sizeDelta.y);
            }
        }

        /// <summary>Digits left-aligned from x (live values), or right-aligned ending at x (song counts).</summary>
        static void ShowDigits(Image[] digits, string value, Sprite[] sprites, float x, float margin, bool rightAligned)
        {
            for (int k = 0; k < digits.Length; k++)
            {
                bool on = k < value.Length;
                digits[k].enabled = on;
                if (!on) continue;
                digits[k].sprite = sprites[value[k] - '0'];
                float left = rightAligned ? x - (value.Length - k) * margin : x + k * margin;
                digits[k].rectTransform.anchoredPosition = new Vector2(left, digits[k].rectTransform.anchoredPosition.y);
            }
        }

        void ShowBetweenText(string text, string sub)
        {
            view.betweenTitle.text = text;
            view.betweenSubtitle.text = sub;
            view.betweenTitle.Squeeze(1300);
            view.betweenSubtitle.Squeeze(1300);
        }

        /// <summary>
        /// Draws the doors and the title for the time since they started.
        /// The doors close over the lane and part again (no black behind them); the song's title is
        /// written on the lane under them, so it shows once they have parted, until their animation
        /// ends and the song begins.
        /// </summary>
        void ShowBetween()
        {
            double elapsed = BetweenElapsedMs;
            bool started = !double.IsNaN(BetweenStartedAt);
            bool doors = started && DanBetween.IsShown(elapsed);
            bool title = doors;
            view.between.gameObject.SetActive(doors || title);
            if (!started) return;
            if (!betweenOpened && !IsPaused && elapsed >= DanBetween.OpenMs) { betweenOpened = true; hitAudio.PlayAudioOneShot(fusumaOpen); }
            view.doorLeft.gameObject.SetActive(doors);
            view.doorRight.gameObject.SetActive(doors);
            view.betweenTitle.gameObject.SetActive(title);
            view.betweenSubtitle.gameObject.SetActive(title);
            if (!doors) return;
            double frame = DanBetween.Frame(elapsed);
            float door = (float)DanBetween.DoorX(betweenClip, frame);
            // lane/dan_between_fusuma at x 849 (lane space); the left door is its mirror.
            view.doorRight.anchoredPosition = new Vector2(849 + door - 498, view.doorRight.anchoredPosition.y);
            view.doorLeft.anchoredPosition = new Vector2(849 - door + 720 - 498, view.doorLeft.anchoredPosition.y);
        }

        // ---------------------------------------------------------------- pause

        public void Hit(bool isKa, bool right) => Lane?.Hit(isKa, right);

        public void TogglePause()
        {
            if (IsFinished || Session == null || !songClock.Started || switcher.IsInputBlocked || closingPauseMenu) return;
            // The pause key chooses Resume like the menu's own button, so it sounds the same don.
            if (IsPaused) { pauseMenu.resume.onClick.Invoke(); return; }
            songClock.Pause();
            IsPaused = true;
            pausedAt = GameTimeline.FrameTime;
            InputManager.DropDelayed();
            pauseOpenedFrame = Time.frameCount;
            music.StopAudio(); hitAudio.StopAudio();
            DisableDrumPads();
            pauseButton.interactable = false;
            pauseMenu.Show();
        }

        public void Resume()
        {
            if (!IsPaused || closingPauseMenu || switcher.IsInputBlocked || IsFinished) return;
            StartCoroutine(ClosePauseMenu(() =>
            {
                songClock.Resume(GameTimeline.AudioNow);
                IsPaused = false;
                if (!double.IsNaN(pausedAt)) pausedTotal += GameTimeline.FrameTime - pausedAt;
                pausedAt = double.NaN;
                InputManager.DropDelayed();
                resumeFrame = Time.frameCount;
                StartDueMusic();
                foreach (var pad in pausedPads) if (pad != null) pad.enabled = true;
                pausedPads.Clear();
                pauseButton.interactable = true;
            }));
        }

        IEnumerator ClosePauseMenu(Action completed)
        {
            closingPauseMenu = true;
            yield return pauseMenu.Hide();
            completed();
            closingPauseMenu = false;
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused && Session != null && !IsPaused && !IsFinished) TogglePause();
        }

        /// <summary>Turns off this scene's drum pads, remembered so that Resume turns them back on.</summary>
        void DisableDrumPads()
        {
            foreach (var pad in FindObjectsByType<DrumPad>())
            {
                if (pad.gameObject.scene != gameObject.scene || !pad.enabled) continue;
                pausedPads.Add(pad);
                pad.enabled = false;
            }
        }

        /// <summary>The whole course again, through the loading curtain.</summary>
        public void Restart() => LeavePlay(() => switcher.PlayDan(switcher.SelectedDan));
        public void Back() => LeavePlay(() => switcher.SwitchScene(SceneSwitcher.DanSelectScene));

        void LeavePlay(Action action)
        {
            if (closingPauseMenu || switcher.IsInputBlocked) return;
            if (IsPaused && !IsFinished) StartCoroutine(ClosePauseMenu(action));
            else action();
        }

        void PrepareToLeave(string scene)
        {
            songClock.Pause(); IsPaused = true;
            music.StopAudio(); hitAudio.StopAudio();
            DisableDrumPads();
        }

        void OnDestroy()
        {
            InputManager.DrumDelay = 0;
            if (switcher != null) switcher.SceneChanging -= PrepareToLeave;
            Lane?.Release();
            // Songs never reached keep no decoded audio.
            Run?.Release();
        }
    }
}
