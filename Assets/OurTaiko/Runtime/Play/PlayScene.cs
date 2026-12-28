using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The play scenes' driver: the song clock, music, pause, title and ending around one PlayerLane per
    /// seat. The 1P lane's views are firstLane (on NoteLane); Play.Double adds secondLane.
    /// The art and sounds the lanes draw with are PlaySceneBase's.
    /// </summary>
    public sealed partial class PlayScene : PlaySceneBase
    {
        [Tooltip("The touch drum; Settings > Play > Enable Drumpad for Single Player Mode turns it on or off. It strikes 1P.")]
        public DrumPad drumPad;
        public TMP_Text title, subtitle, resultText;
        [Tooltip("DoublePlayScene: 2P's lane. Empty in the single-player scenes.")]
        public LaneViews secondLane;
        public GameObject pausePanel, resultPanel;
        public PauseMenuView pauseMenu;
        public UnityEngine.UI.Button pauseButton, resultRestart, resultBack;
        [Tooltip("The backdrop: the sets the chart's #SCENEPRESET asks for or a draw, following the players' gauges, misses and drumrolls.")]
        public StageView stage;
        [Tooltip("The chart's movie or picture behind the lanes in place of the stage, or none; practice moves the movie with the measure.")]
        public ChartBackdropView backdrop;
        double movieOffset;
        [Tooltip("Play.Practice's menu. A scene with one plays PracticeMode; empty in every other play scene.")]
        public PracticeView practiceView;
        public bool IsPractice => practiceView != null;
        /// <summary>The practice menu and its attempts (a ReplayMode when it watches a record); null outside practice.</summary>
        public PracticeMode Practice { get; private set; }
        /// <summary>A ghost battle in Play.Double, a room's round in Play.Single; null otherwise.</summary>
        public GhostMode Ghost { get; private set; }
        public MultiMode Multi { get; private set; }
        /// <summary>A remote room's song: with a partner in Play.Double, alone in Play.Single; null otherwise.</summary>
        public RemoteMode Remote { get; private set; }
        /// <summary>The same with a partner; null otherwise.</summary>
        public RemotePairMode RemotePair => Remote as RemotePairMode;
        /// <summary>演奏バトル in Play.RPG; null otherwise.</summary>
        public BattleMode Battle { get; private set; }
        public bool IsBattle => Battle != null;
        /// <summary>How this play differs from a normal one (PlayMode); chosen once, in ChooseMode.</summary>
        PlayMode mode = PlayMode.Normal;

        /// <summary>One lane per seat: 1P, then 2P in Play.Double.</summary>
        public IReadOnlyList<PlayerLane> Lanes => lanes;
        readonly List<PlayerLane> lanes = new List<PlayerLane>();
        public PlayerLane Lane1 => lanes.Count > 0 ? lanes[0] : null;
        public PlaySession Session
        {
            get => Lane1?.Session;
            internal set => Lane1.Replace(value);
        }
        /// <summary>
        /// Whether the play is stopped. A drum press still waiting out the input delay must not land on
        /// the other side of a pause.
        /// </summary>
        public bool IsPaused
        {
            get => paused;
            private set
            {
                if (paused != value) InputManager.DropDelayed();
                paused = value;
            }
        }
        bool paused;
        /// <summary>1P's drum sounds started so far.</summary>
        public int DrumSounds => Lane1?.DrumSounds ?? 0;
        public bool IsFinished { get; private set; }
        public PlayResult Result => Lane1?.Result;
        public Online.PlayRecord Record => Lane1?.Record;
        readonly SongClock songClock = new SongClock();
        public double SongTime => songClock.Time;
        public double RenderedTime => Lane1?.RenderedTime ?? 0;
        /// <summary>
        /// The root of a 1P note's view; MojiRoot and BarRoot below are its text's and a bar line's.
        /// Views come from pools while a note is on the lane; null when it is not drawn.
        /// </summary>
        public RectTransform NoteRoot(int index) => Lane1.NoteRoot(index);
        public RectTransform MojiRoot(int index) => Lane1.MojiRoot(index);
        public RectTransform BarRoot(int index) => Lane1.BarRoot(index);
        SongDefinition song;
        /// <summary>
        /// The play's offsets.
        /// Configured in real seconds. Chart time runs at the clock's rate (practice speed), so they are
        /// scaled by it wherever they meet chart time.
        /// </summary>
        double audioOffset, visualOffset, judgeOffset;
        /// <summary>The judge offset of the player's own presses; judgeOffset is 0 instead while オート strikes.</summary>
        double pressJudgeOffset;
        /// <summary>PlaySettings.CustomJudgeWindows (null: the course's own), read once per play like the offsets.</summary>
        JudgeWindows? judgeWindows;
        int playedAudioOffsetMs;
        /// <summary>
        /// The chart time now: the song time less the audio offset. OpenTaiko judges and draws at a
        /// whole millisecond of the play clock (cut toward zero).
        /// </summary>
        internal double ChartTime => TjaTime.Truncate(SongTime - audioOffset * songClock.Rate);
        internal override double ChartTimeNow => ChartTime;
        /// <summary>
        /// The music's position as it is heard, whatever the clock reads: the song time less what a
        /// Sent clock is ahead of the output (ClockTiming.HeardLag). The movie and the lyrics are
        /// timed on the music alone, so they are shown by this; the offsets, which move the chart
        /// against the music, do not move them.
        /// </summary>
        internal double HeardTime => SongTime - AudioEngine.EnsureInstance().Timing.HeardLag * songClock.Rate;
        PressTimeMap pressTimes;
        internal override double ChartTimeAt(double inputTime) => TjaTime.Truncate(pressTimes.At(inputTime));
        internal override double JudgeOffset => judgeOffset * songClock.Rate;
        internal override double ClockRate => songClock.Rate;
        internal override bool AcceptsHits => songClock.Started && !switcher.IsInputBlocked && !IsPaused && !IsFinished;
        internal override float MovieLaneAlpha => backdrop != null ? backdrop.LaneAlpha : 1;
        SongInfo displayInfo;
        /// <summary>
        /// The subtitle line shows the SUBTITLE and, when the chart names one, the MAKER in turn, each
        /// for this long.
        /// </summary>
        const float SubtitleRotationSeconds = 4f;
        string[] subtitleLines = Array.Empty<string>();
        int subtitleIndex;
        float subtitleShownAt;
        bool autoPlay;
        SceneSwitcher switcher;
        /// <summary>What this scene plays (SceneSwitcher.Request); null for a direct run without a song.</summary>
        PlayRequest request;
        readonly List<DrumPad> pausedPads = new List<DrumPad>();
        bool closingPauseMenu;
        bool resuming, resumeLostFocus;
        int resumeFrame = -1;
        int pauseOpenedFrame = -1;
        /// <summary>When the play ends (SongEnd), for the seats' charts both played.</summary>
        double? songEnd;
        /// <summary>After the play's end: the lanes playing an ending, under which the music fades out.</summary>
        List<PlayerLane> endings;
        double endingDuration, endingStartedAt, endedAt;
        bool resultShown;

        IEnumerator Start()
        {
            switcher = SceneSwitcher.EnsureInstance();
            PlayfieldMask.Cover(this);
            request = switcher.Request;
            ChooseMode();
            // A mode with a backdrop of its own has neither the stage nor the chart's movie and picture.
            if (!mode.Backdrop) { stage = null; backdrop = null; }
            switcher.SceneChanging += PrepareToLeave;
            song = request?.Song;
            // Play scenes start from the song list; a direct run without a song goes back to Entry.
            if (song == null)
            {
                Log.Warn("Play", "No song is selected; returning to Entry.", this);
                switcher.SwitchScene(SceneSwitcher.MenuScene);
                yield break;
            }
            autoPlay = request.Seats[0].AutoPlay;
            var playSettings = SettingManager.EnsureInstance().Settings.play;
            playedAudioOffsetMs = playSettings.audioOffsetMs;
            audioOffset = (song.audioOffsetMs + song.measuredOffsetMs + (double)playSettings.audioOffsetMs) / 1000.0;
            visualOffset = song.visualOffsetMs / 1000.0;
            pressJudgeOffset = mode.KeepsJudgeOffset ? playSettings.judgeOffsetMs / 1000.0 : 0;
            judgeOffset = autoPlay ? 0 : pressJudgeOffset;
            // A record or a room's round is played by the standard rules: standard windows, no オート.
            judgeWindows = mode.StandardWindows ? null : playSettings.CustomJudgeWindows;
            if (mode.StandardRules) autoPlay = false;
            InputManager.DrumDelay = Math.Min(Math.Max(0, playSettings.inputDelayMs), PlaySettings.InputDelayMaxMs) / 1000.0;
            RoundButton.Over(pauseButton).DrawPause();
            pauseButton.onClick.AddListener(TogglePause);
            pauseMenu.resume.onClick.AddListener(Resume);
            pauseMenu.restart.onClick.AddListener(Restart);
            pauseMenu.back.onClick.AddListener(Back);
            resultRestart.onClick.AddListener(Restart);
            resultBack.onClick.AddListener(Back);
            pausePanel.SetActive(false); resultPanel.SetActive(false);
            // Disabled and hidden together: an inactive pad neither draws nor registers with InputManager,
            // and pause/resume only re-enables the pads it disabled itself.
            // The touch drum is a single-player setting; two players use the keyboard. A ghost battle
            // has one player, whose side the touch drum strikes (InputManager.Lead).
            var touch = SettingManager.EnsureInstance().Settings.play;
            if (drumPad != null)
            {
                drumPad.Use(touch.DrumPadLayout, touch.DrumPadSizePercent);
                drumPad.gameObject.SetActive(touch.singlePlayerDrumPad && switcher.Seated.Count < 2 && mode.TouchDrum);
            }
            try
            {
                if (kusudama != null) kusudama.ResetDisplay();
                var sessions = new List<PlaySession> { AddLane(0, mode.Views(0, firstLane)) };
                if (secondLane != null) sessions.Add(AddLane(1, mode.Views(1, secondLane)));
                // Both seats' kusudama at the same time are one ball; a lone one is a balloon.
                // Partner notes (A, B) at the same time on both seats hold hands.
                if (sessions.Count > 1 && mode.JoinsSeats) { Kusudama.Share(sessions[0], sessions[1]); PartnerNotes.Link(sessions[0], sessions[1]); }
                else if (sessions.Count > 1) sessions.ForEach(Kusudama.Separate);
                mode.Attach();
                for (int i = 0; i < lanes.Count; i++) lanes[i].Prepare(sessions[i]);
                // The single-player scenes' don/ka are 1P's neiro (tests read them).
                don = Lane1.Don; ka = Lane1.Ka;
                displayInfo = song.ReadDisplayInfo();
                mode.Prepared();
                title.text = displayInfo.Title;
                pauseMenu.ShowSong(displayInfo.Title);
                ShowSubtitleLines(displayInfo);
                if (stage != null)
                {
                    // SongLoadingScene chose it and fetched what it needs; a play entered any other
                    // way gets one out of what is here.
                    var prepared = switcher.PreparedStage(song);
                    if (prepared.HasValue) stage.Use(prepared.Value);
                    else stage.Setup(request.ScenePresets(displayInfo.ScenePreset), request.StageDraw);
                }
                music.SetAudioSong(song);
                hitAudio.PrepareAudioEffects(balloonPop, kusudamaPop, adLibHit, mineHit);
                // The chart's BGMOVIE, else its BGIMAGE, else the stage (ChartBackdropView). Both are
                // loaded while turned off too, for the pause menu to turn on. Both seats play one
                // file, so the song's one movie plays behind both lanes.
                if (backdrop != null)
                {
                    movieOffset = song.MovieOffset();
                    backdrop.UsePicture(song.backgroundImagePath, PictureOn);
                    backdrop.UseMovie(song.moviePath, MovieOn);
                }
                LoadLyrics(song, (secondLane != null ? secondLane : firstLane).transform);
            }
            catch (Exception error)
            {
                Log.Exception("Play", error);
                IsFinished = true; resultPanel.SetActive(true);
                resultText.text = L10n.Get("Play", "play.chartLoadFailed") + "\n<size=22>" + error.Message + "</size>";
            }
            if (IsFinished) { mode.LoadFailed(); yield break; }
            AddModeSwitch();
            AddBackdropRows();
            while (switcher.IsInputBlocked) yield return null;
            // The mode may hold the countdown (a room's round starts for every player at once).
            var ready = mode.Ready();
            if (ready != null)
            {
                yield return ready;
                if (mode.Abandoned) yield break;
            }
            // The full countdown starts only after the global cover has opened. Both seats play the same
            // file, so one OFFSET leads the song in.
            double countdown = mode.Countdown(LeadIn);
            songClock.Start(GameTimeline.AudioNow, countdown);
            if (!mode.Begin()) LeadInMusic(countdown);
        }

        /// <summary>The seconds before song time 0 the play has to start: two on the lane before the first note could be struck.</summary>
        internal double LeadIn => Math.Max(2, Session.Chart.Offset + 2 - audioOffset - Math.Min(0, judgeOffset));

        /// <summary>
        /// Whether the song's background movie and picture show: as the pause menu turned them for
        /// this song (PlayRequest.ShowsMovie, ShowsPicture), else as the settings say.
        /// </summary>
        bool MovieOn => request.ShowsMovie ?? SettingManager.EnsureInstance().Settings.display.backgroundMovie;
        bool PictureOn => request.ShowsPicture ?? SettingManager.EnsureInstance().Settings.display.backgroundImage;
        (bool movie, bool picture) keptBackdrops;

        /// <summary>
        /// The pause menu's rows for the background movie and picture the song has here (a movie file
        /// it names, a picture that loaded), which turn them on or off for this song at once. An
        /// online chart downloads them as the settings say, so one fetched with a setting off has no
        /// row for it. The pause key on a row being changed puts both back.
        /// </summary>
        void AddBackdropRows()
        {
            if (backdrop == null) return;
            bool hasMovie = !string.IsNullOrEmpty(song.moviePath), hasPicture = backdrop.HasPicture;
            if (!hasMovie && !hasPicture) return;
            pauseMenu.UseBackdrops(hasMovie, hasPicture, StepMovie, StepPicture);
            pauseMenu.ShowBackdrops(MovieOn, PictureOn);
            pauseMenu.AdjustBegan += () => keptBackdrops = (MovieOn, PictureOn);
            pauseMenu.AdjustCancelled += () => TurnBackdrops(keptBackdrops.movie, keptBackdrops.picture);
        }

        /// <summary>The menu's movie and picture rows: a step either way turns it over, with ka.</summary>
        public void StepMovie(int direction) { if (TurnBackdrops(!MovieOn, PictureOn)) pauseMenu.PlayMove(); }
        public void StepPicture(int direction) { if (TurnBackdrops(MovieOn, !PictureOn)) pauseMenu.PlayMove(); }

        /// <summary>
        /// Turns the background movie and picture on or off for this song, on the paused menu; the
        /// backdrop chooses again what shows (a movie turned on opens where the song is, TickSong
        /// keeps it there). False when nothing changed.
        /// </summary>
        bool TurnBackdrops(bool movieOn, bool pictureOn)
        {
            if (!IsPaused || closingPauseMenu || backdrop == null) return false;
            bool movieChanged = movieOn != MovieOn, pictureChanged = pictureOn != PictureOn;
            if (movieChanged)
            {
                request.ShowsMovie = movieOn;
                backdrop.ShowMovie(movieOn);
            }
            if (pictureChanged)
            {
                request.ShowsPicture = pictureOn;
                backdrop.ShowPicture(pictureOn);
            }
            pauseMenu.ShowBackdrops(MovieOn, PictureOn);
            return movieChanged || pictureChanged;
        }

        /// <summary>
        /// The one place a play mode is registered, each with its data from the request. A direct Editor
        /// run must return to the same mode after Back and another song; PracticeMode reads
        /// SceneSwitcher.PracticeMode as it takes the mode switch's hand-over, and PlaysGhost and
        /// PlaysMulti read it, so that is written first. A replay is watched in the practice scene; a
        /// ghost battle needs two lanes, a room's round one. Play.RPG is 演奏バトル's own scene.
        /// </summary>
        void ChooseMode()
        {
            switcher.PracticeMode = IsPractice;
            if (IsPractice) mode = Practice = request?.Replay != null
                ? new ReplayMode(this, practiceView, switcher, request.Replay)
                : new PracticeMode(this, practiceView, switcher);
            else if (secondLane != null && switcher.PlaysGhost) mode = Ghost = new GhostMode(this, switcher, request.Ghost);
            else if (secondLane != null && switcher.PlaysRemotePair) mode = Remote = new RemotePairMode(this, switcher, request.Remote);
            else if (secondLane == null && switcher.PlaysRemote) mode = Remote = new RemoteMode(this, switcher, request.Remote);
            else if (secondLane == null && switcher.PlaysMulti) mode = Multi = new MultiMode(this, switcher, request.Multi);
            else if (gameObject.scene.name == SceneSwitcher.RpgPlayScene) mode = Battle = new BattleMode(this, switcher, request?.Battle);
        }

        /// <summary>
        /// Makes a seat's lane and its session.
        /// SongLoadingScene parsed each seat's chart behind the curtain; restarts and direct runs parse
        /// here. Each seat reads the block of the side decided before the play, with its own options
        /// (a replay or a ghost battle: its record's, PlayMode.Options and Chart). The lane is
        /// prepared with the returned session once every seat has one.
        /// </summary>
        PlaySession AddLane(int seat, LaneViews views)
        {
            var part = request.Seats[seat];
            string course = part.Course;
            // The first lane is played on the leading side (SceneSwitcher.Lead) unless two play.
            int side = seat == 0 ? switcher.Lead.Index() : seat;
            var options = mode.Options(seat, side);
            var chart = mode.Chart(song, course, part.Side, switcher.TakePreparedChart(song, course, seat))
                ?? PrepareChart(song, course, part.Side, side);
            // A record striking the drum instead of the seat's input.
            var recording = mode.ReplayOf(seat);
            var remote = mode.RemoteOf(seat);
            bool recorded = recording != null || remote != null;
            var lane = new PlayerLane(this, seat, views, options, seat == 0 ? autoPlay : !recorded && part.AutoPlay, new Online.PlayRecord
            {
                // Replay v1 stores already corrected judgment time. Keep its two-offset convention:
                // visual time = recorded judgment time - VisualOffsetMs (B cancels here).
                AudioOffsetMs = (int)Math.Round((audioOffset + judgeOffset) * 1000),
                VisualOffsetMs = (int)Math.Round((visualOffset - judgeOffset) * 1000),
            });
            lane.Record.SetOptions(options, chart);
            lane.Replay = recording;
            lane.Remote = remote;
            lane.DrumSeat = lane.Account = lane.Side = side;
            lanes.Add(lane);
            // The recording's times are judged as played, without the player's offset.
            var session = new PlaySession(chart, recorded ? 0 : judgeOffset, mode.ForcedBranch, 1, judgeWindows);
            foreach (string warning in session.Chart.Warnings) Log.Warn("Play", "Ignored TJA command: " + warning);
            return session;
        }

        void ShowSubtitleLines(SongInfo info)
        {
            subtitleLines = new[] { info.Subtitle, info.Maker }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
            subtitleIndex = 0;
            subtitleShownAt = Time.unscaledTime;
            subtitle.text = subtitleLines.Length > 0 ? subtitleLines[0] : "";
        }

        /// <summary>Alternates the subtitle and the maker on a fixed cadence, through pauses too.</summary>
        void RotateSubtitle()
        {
            if (subtitleLines.Length < 2 || Time.unscaledTime - subtitleShownAt < SubtitleRotationSeconds) return;
            subtitleIndex = (subtitleIndex + 1) % subtitleLines.Length;
            subtitleShownAt = Time.unscaledTime;
            subtitle.text = subtitleLines[subtitleIndex];
        }

        /// <summary>
        /// A seat's block with the seat's play options applied.
        /// Player::reset_chart: the play options change the chart before load times are taken.
        /// </summary>
        public static TaikoChart PrepareChart(SongDefinition song, string course, string side, int seat = 0)
        {
            var chart = song.ParseBlock(course, side);
            ChartModifiers.Apply(chart, PlayOptions.ForSeat(seat), new System.Random());
            return chart;
        }

        /// <summary>
        /// Practice: 1P's block parsed again with the lane's options as they stand now. ランダム flips
        /// the notes it flipped in the chart played so far, unless `reroll` (its own value changed).
        /// </summary>
        internal TaikoChart RemakeChart(bool reroll)
        {
            var lane = Lane1;
            var part = request.Seats[0];
            var chart = song.ParseBlock(part.Course, part.Side);
            if (reroll) ChartModifiers.Apply(chart, lane.Options, new System.Random());
            else
            {
                var kept = new Online.PlayRecord();
                kept.SetOptions(lane.Options, Session.Chart);
                ChartModifiers.Apply(chart, kept);
            }
            return chart;
        }

        /// <summary>
        /// Practice: 1P's lane plays `chart` from now on (RemakeChart's, or one it played before), and
        /// starts over on it as at the play's start.
        /// </summary>
        internal void UseChart(TaikoChart chart)
        {
            var lane = Lane1;
            lane.Record.SetOptions(lane.Options, chart);
            lane.Prepare(new PlaySession(chart, judgeOffset, mode.ForcedBranch, 1, judgeWindows));
            don = lane.Don; ka = lane.Ka;
        }

        /// <summary>Whether オート strikes 1P's drum.</summary>
        internal bool AutoPlay => autoPlay;

        /// <summary>
        /// Practice: オート strikes 1P's drum, or the player does again, from the next attempt on. The judge
        /// offset is the presses' alone, so the next attempt's session takes it from here.
        /// </summary>
        internal void SetAutoPlay(bool value)
        {
            autoPlay = value;
            judgeOffset = value ? 0 : pressJudgeOffset;
            Lane1.SetAutoPlay(value);
        }

        /// <summary>Practice: 1P's drum sounds follow a changed 音色.</summary>
        internal void UseHitSounds()
        {
            Lane1.LoadHitSounds();
            don = Lane1.Don; ka = Lane1.Ka;
        }

        /// <summary>
        /// A 段位 course's song: the block the resolver settled on (a server course may pin the side),
        /// never the seat's own choice; dan is always played from the 1P seat.
        /// </summary>
        public static TaikoChart PrepareChart(DanResolvedSong song)
        {
            var chart = song.Song.ParseBlock(song.Course, song.Side);
            ChartModifiers.Apply(chart, PlayOptions.ForSeat(InputManager.Lead.Index()), new System.Random());
            return chart;
        }

        /// <summary>
        /// The music starts now behind `countdown` of silence where the output can do that (after
        /// MajdataPlay's pre-roll): the clock is on the audio before the first sound. Where it cannot,
        /// the track starts when the clock reaches it.
        /// </summary>
        void LeadInMusic(double countdown)
        {
            music.StopAudio();
            music.SeekAudio(0);
            if (music.AudioLength() > 0 && music.PlayAudioAfter(countdown)) songClock.TrackLeadsIn(GameTimeline.AudioNow, countdown);
            else StartDueMusic();
        }

        /// <summary>
        /// Starts the track if the clock has reached it.
        /// MajdataPlay plays the track once the clock reaches it and restarts the clock from there.
        /// </summary>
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
            RotateSubtitle();
            mode.Update();
            if (switcher == null || switcher.IsInputBlocked || !songClock.Started) return;
            if (IsFinished) { UpdateEnding(); return; }
            TickSong();
            if (closingPauseMenu || Time.frameCount == resumeFrame || Time.frameCount == pauseOpenedFrame) return;
            if (mode.Pauses && (InputManager.GetKeyDown(InputKey.Back) || InputManager.GetKeyDown(InputKey.Pause)))
            { TogglePause(); return; }
            if (mode.RestartKey && InputManager.GetKeyDown(InputKey.Restart))
            {
                if (!mode.RestartByKey()) Restart();
                return;
            }
            if (IsPaused)
            {
                if (!mode.UpdatePaused()) pauseMenu.HandleInput();
                return;
            }
            if (Session == null || IsFinished) return;
            double time = ChartTime;
            foreach (var lane in lanes) lane.Advance(time);
            UpdatePlayVisuals(time);
            mode.Played(time);
            // The mode ended its attempt in this frame (practice, at its range's end): the song's end at the
            // same time is not another one.
            if (IsPaused) return;
            if (time >= SongEndNow()) Finish();
        }

        /// <summary>The frame's song time, and what a press of this frame is placed against (PressTimeMap).</summary>
        internal void TickSong()
        {
            StallWatch.Doing("play: reading the music's position");
            double? playback = music.AudioClockPosition(songClock.Rate);
            StallWatch.Doing("play");
            // The position is read a moment after the frame's time was taken; the clock is told where the
            // track was at that time.
            if (playback.HasValue) playback -= (GameTimeline.AudioNow - GameTimeline.AudioFrameTime) * songClock.Rate;
            songClock.Update(GameTimeline.AudioFrameTime, playback);
            pressTimes.Frame(GameTimeline.InputFrameTime, SongTime - audioOffset * songClock.Rate, Time.frameCount);
            LogProgress();
            StartDueMusic();
            double heard = HeardTime;
            if (backdrop != null) backdrop.Show(heard - movieOffset, songClock.Rate, !IsPaused);
            ShowLyrics(heard);
        }

        /// <summary>
        /// The chart time the play ends at, later by a positive judgment offset.
        /// Every seat must reach its end (OpenTaiko IsChartEnded: all players).
        /// </summary>
        public double SongEndNow() => (songEnd ??= lanes.Max(lane => SongEnd.Of(lane.Session.Chart))) + Math.Max(0, JudgeOffset);

        /// <summary>
        /// Draws every lane, the kusudama and the stage at a chart time.
        /// Presentation can keep running after the result is captured, without advancing judgment.
        /// </summary>
        void UpdatePlayVisuals(double time)
        {
            var (preview, hideSkipped) = mode.Notes(IsPaused);
            foreach (var lane in lanes) lane.ShowVisuals(time, time - visualOffset * songClock.Rate, preview, hideSkipped);
            if (kusudama != null) kusudama.ShowTime(time);
            SampleStage(time);
        }

        /// <summary>1P's drum (touch drum, tests); see PlayerLane.Hit.</summary>
        public void Hit(bool isKa, bool right) => Lane1?.Hit(isKa, right);

        /// <summary>
        /// Stops the play and opens the pause menu; in the menu it gives up a change being made, or else
        /// chooses Resume.
        /// </summary>
        public void TogglePause()
        {
            if (IsFinished || Session == null || !songClock.Started || switcher.IsInputBlocked || closingPauseMenu || !mode.Pauses) return;
            if (mode.TogglePause()) return;
            // The pause key gives up a change being made in the menu; otherwise it chooses Resume like
            // the menu's own button, so it sounds the same don.
            if (IsPaused)
            {
                if (!pauseMenu.CancelAdjust()) pauseMenu.resume.onClick.Invoke();
                return;
            }
            HaltPlayback();
            OpenPauseMenu();
        }

        /// <summary>
        /// Closes the pause menu and plays on. If the window lost focus while it closed, the menu comes
        /// back instead.
        /// </summary>
        public void Resume()
        {
            if (!IsPaused || closingPauseMenu || switcher.IsInputBlocked || IsFinished) return;
            if (mode.Resume()) return;
            resuming = true;
            resumeLostFocus = false;
            StartCoroutine(ClosePauseMenu(() =>
            {
                resuming = false;
                if (resumeLostFocus)
                {
                    pauseOpenedFrame = Time.frameCount;
                    pauseMenu.Show();
                    return;
                }
                ResumePlayback();
                RestorePads();
            }));
        }

        IEnumerator ClosePauseMenu(Action completed, float seconds = PauseMenuView.FadeDuration)
        {
            closingPauseMenu = true;
            yield return pauseMenu.Hide(seconds);
            completed();
            closingPauseMenu = false;
        }

        /// <summary>Disables this scene's enabled pads, noted for RestorePads.</summary>
        void DisableDrumPads()
        {
            foreach (var pad in FindObjectsByType<DrumPad>())
            {
                if (pad.gameObject.scene != gameObject.scene || !pad.enabled) continue;
                pausedPads.Add(pad);
                pad.enabled = false;
            }
        }
        /// <summary>A phone put the game away (or brought it back); a desktop only loses its focus.</summary>
        void OnApplicationPause(bool paused)
        {
            if (!paused && songClock.Started && !IsFinished) mode.Suspended();
        }
        void OnApplicationFocus(bool focused)
        {
            if (focused) return;
            if (resuming) resumeLostFocus = true;
            if (mode.LostFocus()) return;
            if (Session != null && !IsPaused && !IsFinished) TogglePause();
        }
        /// <summary>
        /// The play's end (SongEnd), unless the mode takes it (practice loops). A play (OpenTaiko
        /// Game_EndChart) captures the result and stops input, and each lane plays its own ending
        /// (Player::spawn_ending_anim) over its lane while the music fades out; ResultScene (which
        /// persists the result) follows.
        /// </summary>
        void Finish()
        {
            if (mode.Finish()) return;
            if (IsFinished) return;
            IsFinished = true;
            foreach (var lane in lanes) lane.Result = ResultOf(lane);
            DisableDrumPads();
            pauseButton.interactable = false;
            mode.Finished();
            if (mode.OwnEnding) return;
            endings = lanes.Where(lane => lane.Views.ending != null && mode.PlaysEnding(lane)).ToList();
            foreach (var lane in endings) lane.Views.ending.Begin(lane.Result, lane.Muted);
            foreach (var lane in lanes) if (mode.PlaysEnding(lane)) lane.DonChara?.OnEnding(lane.Result.IsClear, lane.Result.Bad);
            endingDuration = endings.Count > 0 ? endings.Max(lane => lane.Views.ending.Duration) : 0;
            endingStartedAt = GameTimeline.FrameTime;
            endedAt = ChartTime;
        }

        /// <summary>A lane's play as it stands, as the result screen and the scores take it.</summary>
        PlayResult ResultOf(PlayerLane lane)
        {
            var result = PlayResult.From(lane.Session, song.ScoreKey, lane.AutoPlay, playedAudioOffsetMs, lane.Options);
            result.Side = request.Seats[lane.Seat].Side;
            result.Title = displayInfo.Title;
            result.Subtitle = displayInfo.Subtitle;
            return result;
        }

        /// <summary>
        /// A frame of the ending, then the result.
        /// The stopped Session stays untouched: dancers, gauge loops and existing hit effects keep
        /// playing on the song clock while input and scoring stay disabled, and the music fades out
        /// linearly over the ending, which the result follows. A play finished while paused (tests)
        /// carries the presentation on in real time.
        /// </summary>
        void UpdateEnding()
        {
            if (endings == null || resultShown) return;
            TickSong();
            double elapsed = GameTimeline.FrameTime - endingStartedAt;
            double time = Math.Max(ChartTime, endedAt + elapsed);
            mode.Ending(time);
            UpdatePlayVisuals(time);
            foreach (var lane in lanes) lane.ShowBranchTime(time);
            foreach (var lane in endings) lane.Views.ending.ShowTime(Math.Min(elapsed, endingDuration));
            music.SetAudioFade(SongEnd.Fade(elapsed, endingDuration));
            if (elapsed < endingDuration) return;
            resultShown = true;
            if (mode.ShowResult()) return;
            switcher.ShowResult(song, lanes.Select(lane => new SeatResult(lane.Result, lane.Record)).ToArray());
        }
        const double ProgressSeconds = 10;
        double progressLoggedAt = double.NegativeInfinity;

        /// <summary>
        /// Every ten seconds of a play at Debug level: where the song is and how the clock stands on the
        /// audio. A log that ends in the middle of a play then says how far the play had come.
        /// </summary>
        void LogProgress()
        {
            if (IsPaused || !Log.Enabled(LogLevel.Debug) || GameTimeline.FrameTime - progressLoggedAt < ProgressSeconds) return;
            progressLoggedAt = GameTimeline.FrameTime;
            Log.Debug("Play", $"At {SongTime:F2} s, frame {Time.frameCount}; clock {songClock.AudioDifference * 1000:+0.0;-0.0;0.0} ms from the audio, "
                + $"rate {(songClock.LockRate - 1) * 1e6:+0;-0;0} ppm");
        }

        public void Restart()
        {
            Log.Info("Play", $"Restart asked at {SongTime:F2} s");
            if (mode.Restart()) return;
            LeavePlay(() => SceneSwitcher.EnsureInstance().Restart());
        }
        public void Back()
        {
            Log.Info("Play", $"Back asked at {SongTime:F2} s");
            if (mode.Back()) return;
            LeavePlay(() => SceneSwitcher.EnsureInstance().SwitchScene(SceneSwitcher.SongSelectScene));
        }

        /// <summary>Closes the pause menu, if open, before leaving the play.</summary>
        internal void LeavePlay(Action action)
        {
            if (closingPauseMenu || switcher.IsInputBlocked) return;
            if (IsPaused && !IsFinished) StartCoroutine(ClosePauseMenu(action));
            else action();
        }
        void PrepareToLeave(string scene)
        {
            HaltPlayback();
            InputManager.DropDelayed();
            DisableDrumPads();
        }
        void OnDestroy()
        {
            InputManager.DrumDelay = 0;
            if (switcher != null) switcher.SceneChanging -= PrepareToLeave;
            mode.Release();
            foreach (var lane in lanes) lane.Release();
        }

        public const int SoulGaugeOrder = -20;

        /// <summary>What a PlayMode drives the scene with. The offsets are the configured ones, in real seconds.</summary>
        internal SongClock Clock => songClock;
        internal SongDefinition Song => song;
        internal double ConfiguredAudioOffset => audioOffset;
        internal double ConfiguredVisualOffset => visualOffset;
        internal double ConfiguredJudgeOffset => judgeOffset;
        internal bool InputBlocked => switcher.IsInputBlocked;
        internal bool PauseMenuOpen => pausePanel.activeSelf;
        internal bool ClosingPauseMenu => closingPauseMenu;
        /// <summary>Input this frame belongs to whatever just opened; nothing else may act on it.</summary>
        internal void HoldPauseInput() => pauseOpenedFrame = Time.frameCount;
        internal bool PauseInputHeld => pauseOpenedFrame == Time.frameCount;

        /// <summary>Stops the clock and every sound where they are.</summary>
        internal void HaltPlayback()
        {
            HaltSong();
            hitAudio.StopAudio();
        }
        /// <summary>Stops the clock and the music only: the drum struck last rings out.</summary>
        internal void HaltSong()
        {
            if (!IsPaused) Log.Info("Play", $"Stopped at {SongTime:F2} s");
            songClock.Pause(); IsPaused = true;
            music.StopAudio();
        }
        /// <summary>
        /// Runs the clock on from where it stands, with the music. Before the music's start (a practice's
        /// lead-in to the first notes) that is behind silence, as at the play's start: a track started
        /// only when the clock gets there would still be pulling the clock onto it as they are struck.
        /// </summary>
        internal void ResumePlayback()
        {
            Log.Info("Play", $"Goes on from {SongTime:F2} s");
            songClock.Resume(GameTimeline.AudioNow);
            IsPaused = false;
            resumeFrame = Time.frameCount;
            if (SongTime < 0) LeadInMusic(-SongTime / songClock.Rate);
            else StartDueMusic();
        }
        internal void OpenPauseMenu()
        {
            HoldPauseInput();
            DisableDrumPads();
            pauseButton.interactable = false;
            pauseMenu.Show();
        }
        /// <summary>Enables again the pads the pause menu disabled, and the pause button.</summary>
        internal void RestorePads()
        {
            foreach (var pad in pausedPads) if (pad != null) pad.enabled = true;
            pausedPads.Clear();
            pauseButton.interactable = true;
        }
        internal void CloseMenuThen(Action completed, float seconds = PauseMenuView.FadeDuration) =>
            StartCoroutine(ClosePauseMenu(completed, seconds));

        /// <summary>
        /// Draws every lane's notes as they stand at the chart time, whatever the song clock says.
        /// The frame loop draws through here; a test of what the lane shows at a given moment calls
        /// it on a paused play.
        /// </summary>
        public void RenderNotes(double time)
        {
            var (preview, hideSkipped) = mode.Notes(IsPaused);
            foreach (var lane in lanes) lane.RenderNotes(time, preview, hideSkipped);
        }

        /// <summary>The stage's players: 1P above and 2P below, whichever lane is this machine's.</summary>
        List<PlayerLane> stageLanes;
        internal void SampleStage(double time)
        {
            if (stage == null) return;
            stageLanes ??= lanes.OrderBy(lane => lane.Place).ToList();
            stage.Show(time, stageLanes);
        }

        internal override void StageJudged(int seat, bool missed, double bpm) => stage?.Judged(seat, missed, bpm);

        internal override void DrumrollHit(int seat)
        {
            if (stage != null) stage.DrumrollHit(seat);
        }
    }
}
