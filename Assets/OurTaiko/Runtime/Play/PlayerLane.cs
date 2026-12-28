using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using OurTaiko.Battle;

namespace OurTaiko
{
    /// <summary>
    /// One seat's play (YataiDON's Player): its session, drum, judgment effects and HUD on its own
    /// LaneViews. PlayScene owns the shared song clock, music, pause and title, and drives one lane
    /// (single play, practice) or two (Play.Double). Each lane reads only its seat's drum, so the
    /// input lock (one judged press per frame) holds per player and the players never block each other.
    /// Play.Dan prepares one lane again for each song of a course: the course's own gauge and
    /// the counts of the songs before (Carry) stay on its HUD, as YataiDON's Player keeps them.
    /// </summary>
    public sealed class PlayerLane
    {
        static readonly ProfilerMarker JudgeMarker = new ProfilerMarker("Lane.Judge"), NotesMarker = new ProfilerMarker("Lane.Notes"),
            EffectsMarker = new ProfilerMarker("Lane.Effects");

        public int Seat { get; }
        public LaneViews Views { get; }
        /// <summary>The drum this lane reads: its seat's, or the leading side (SceneSwitcher.Lead) for the first lane.</summary>
        public int DrumSeat { get; set; }
        public PlayerInput Input => InputManager.Players[DrumSeat];
        /// <summary>
        /// Where the lane is drawn, 0 above and 1 below: Seat's, but in a ghost battle and remote two-player play
        /// the first lane may be the lower one.
        /// </summary>
        public int Place { get; set; }
        /// <summary>
        /// The side whose player on this machine the lane belongs to (their settings and Don): the first lane is the
        /// leading side's, a lone 2P's too. -1: a player who is not here.
        /// </summary>
        public int Account { get; set; }
        /// <summary>The side its player plays as (0 1P, 1 2P), whose colours a Don without its own has.</summary>
        public int Side { get; set; }
        /// <summary>What the Don of a lane without an account here wears (a remote partner's); null: the plain one of its Place.</summary>
        public Chara.DonLook? Look { get; set; }
        /// <summary>Nothing of this lane is heard: the partner's drum, voices and pops in remote two-player play.</summary>
        public bool Muted { get; set; }
        /// <summary>What this lane judges and scores, and what its HUD reports.</summary>
        public PlaySession Session { get; internal set; }
        /// <summary>Practice: what the paused lane draws while the stopped attempt stays in Session.</summary>
        public PlaySession Preview { get; set; }
        public PlaySession Shown => Preview ?? Session;
        /// <summary>Misses in a row; any other judged note ends the streak. The Don and the backdrop darken on it.</summary>
        public int MissStreak { get; private set; }
        public const int MissStreakDark = 6;
        /// <summary>オート strikes this drum. Only a paused practice changes it (SetAutoPlay).</summary>
        public bool AutoPlay { get; private set; }
        /// <summary>Whether オート's strikes show the early/late text as the player's do (practice).</summary>
        internal bool ShowsAutoTiming { get; set; }
        public PlayOptions Options { get; }
        /// <summary>Every judged drum press of this play, sent with an online score (scoreReplayVersion 1).</summary>
        public Online.PlayRecord Record { get; }
        /// <summary>A recorded play striking this drum instead of the seat's input (PlayMode.ReplayOf: a replay, a ghost battle's recording).</summary>
        public ReplayFeed Replay { get; set; }
        /// <summary>The remote partner's drum (PlayMode.RemoteOf): it decides how far the lane is judged, behind the chart drawn.</summary>
        public RemotePlayout Remote { get; set; }
        /// <summary>The partner's notes fade out over this distance before the judge circle (NoteLaneRenderer.PartnerFade).</summary>
        public double PartnerFade { get; set; }
        public PlayResult Result { get; internal set; }
        /// <summary>Drum sounds started so far.</summary>
        public int DrumSounds { get; private set; }
        public double RenderedTime => renderer?.RenderedTime ?? 0;
        /// <summary>The drum sounds this lane plays. 音色: hit_sounds/&lt;neiro>/don.ogg and ka.ogg; 無音 leaves both empty.</summary>
        public AudioClip Don, Ka;
        /// <summary>段位道場: the course's soul gauge, fed every judgment instead of the session's own.</summary>
        public SoulGauge SharedGauge { get; set; }
        /// <summary>
        /// 段位道場: what the songs before this one counted (score, judgments, rolls); ComboCarry
        /// below is the combo running into it, which goes on until this song's first 不可.
        /// </summary>
        public DanSongStats Carry { get; set; }
        public int ComboCarry { get; set; }
        bool comboCarried;
        public int DisplayCombo => comboCarried ? ComboCarry + Session.Combo : Session.Combo;
        public double GaugePoints => SharedGauge?.Points ?? Session.GaugePoints;
        /// <summary>The judgement counts on the HUD: this song's plus what Carry brought in.</summary>
        public (int good, int ok, int bad, int rolls) ShownCounts =>
            (Carry.Good + Session.Good, Carry.Ok + Session.Ok, Carry.Bad + Session.Bad, Carry.Rolls + Session.Rolls);
        /// <summary>After the HUD shows new counts (a judgement, a reset); for panels outside the lane's own HUD.</summary>
        public event System.Action HudUpdated;
        double GaugeThreshold => SharedGauge?.ClearThreshold ?? Session.ClearThreshold;

        readonly PlaySceneBase scene;
        NoteLaneRenderer renderer;
        /// <summary>The seat's 3D Don above (or, for a 2P lane, below) the lane; null where a scene has none.</summary>
        public DonLaneDriver DonChara { get; private set; }
        /// <summary>The partner's times come with their own offset taken off, and this machine's is not theirs.</summary>
        internal double JudgeOffset => Remote != null ? 0 : scene.JudgeOffset;
        /// <summary>How far the lane is judged in a frame that draws the chart at `time`.</summary>
        internal double JudgedTime(double time) => Remote != null ? Remote.JudgedTo : time;
        readonly List<INoteLaneOverlay> overlays = new List<INoteLaneOverlay>();
        bool hitKa, nextAutoRight = true;
        double feedbackTime = -10;
        readonly double[] flashedAt = { -10, -10, -10, -10 };
        ClipSampler[] flashClips;
        ClipSampler judgmentFade;
        int lastCombo;

        public PlayerLane(PlaySceneBase scene, int seat, LaneViews views, PlayOptions options, bool autoPlay, Online.PlayRecord record)
        {
            this.scene = scene; Seat = seat; DrumSeat = Place = Account = Side = seat; Views = views; Options = options; AutoPlay = autoPlay; Record = record;
        }

        public RectTransform NoteRoot(int index) => renderer.NoteRoot(index);
        public RectTransform MojiRoot(int index) => renderer.MojiRoot(index);
        public RectTransform BarRoot(int index) => renderer.BarRoot(index);

        double ChartTime => scene.ChartTimeNow;

        /// <summary>
        /// Puts a session on this lane and starts its HUD, sounds and notes over. Called once per play,
        /// or once per song of a 段位 course (the renderer is kept and cleared).
        /// </summary>
        public void Prepare(PlaySession session)
        {
            if (Session != null) Session.Judged -= OnJudged;
            Session = session;
            ResetSoundAhead();
            comboCarried = ComboCarry > 0;
            lastCombo = DisplayCombo;
            var v = Views;
            v.combo.gameObject.SetActive(false); v.combo.ResetDisplay(); v.comboAnnounce.Hide();
            ShowModifiers();
            ShowDifficulty(session.Chart.Course);
            v.balloonCounter.ResetDisplay();
            v.drumrollCounter.ResetDisplay();
            v.soulGauge.Initialize(GaugeThreshold, Place);
            // A course's gauge carries on from the song before, without the newly-filled-cell fade.
            if (SharedGauge != null && SharedGauge.Points > 0) v.soulGauge.SetPoints(SharedGauge.Points, -1e6);
            PutSoulGaugeUnderNotes();
            Session.Judged += OnJudged;
            if (v.branchLane != null) v.branchLane.Initialize(Session.Chart.Branches.Count > 0);
            if (renderer == null)
            {
                renderer = new NoteLaneRenderer(new NoteLaneRenderer.Assets
                {
                    NoteLayer = v.noteLayer, BarLayer = v.barLayer, MojiLayer = v.mojiLayer,
                    NoteSprites = scene.noteSprites, AlternateNoteSprites = scene.alternateNoteSprites, AngryNoteSprites = scene.angryNoteSprites,
                    RollBodySprites = scene.rollBodySprites, RollTailSprites = scene.rollTailSprites, MojiSprites = scene.mojiSprites,
                    BalloonTailSprite = scene.balloonTailSprite, MojiRollSprite = scene.mojiRollSprite,
                    PartnerDonSprites = Art(scene.partnerDonSprites), PartnerKaSprites = Art(scene.partnerKaSprites),
                    PartnerArmSprites = Art(scene.partnerArmSprites), PartnerArmsUp = IsLowerLane,
                }, v.balloonCounter);
                foreach (var overlay in overlays) renderer.AddOverlay(overlay);
            }
            if (scene.kusudama != null) scene.kusudama.PrepareFrames(session);
            renderer.PartnerFade = PartnerFade;
            renderer.Prepare(Session);
            MissStreak = 0;
            PrepareDon();
            LoadHitSounds();
            // Count all routes as a safe upper bound. Dan carries a streak across songs.
            int voiceCount = ComboAnnounceView.VoiceCount(ComboCarry + session.Chart.Notes.Count);
            if (!Muted && v.comboAnnounce.voices != null && voiceCount > 0)
                scene.hitAudio.PrepareAudioEffects(v.comboAnnounce.voices.Take(voiceCount).ToArray());
            // The seat's player's Judgment Counter off (their account's, else the device's) leaves the
            // panel out. It is only ever hidden here: a mode that hides it itself (演奏バトル) is not
            // undone, and settings cannot change inside a play scene. The timing display is read with it.
            if (v.judgeCounter != null && !PlayerDefaults.JudgeCounterOf(Account >= 0 ? Account : InputManager.Lead.Index()))
                v.judgeCounter.gameObject.SetActive(false);
            // The early/late text is for one's own hands.
            timingDisplay = Account >= 0 ? PlayerDefaults.TimingDisplayOf(Account) : TimingDisplay.Off;
            UpdateHud();
        }

        /// <summary>
        /// The drum sounds of the seat's 音色 (Options.neiro); none for 無音 or a set without clips, the
        /// scene's own where it has no library. Practice calls it again when the option changes.
        /// </summary>
        public void LoadHitSounds()
        {
            Don = scene.don; Ka = scene.ka;
            if (scene.hitSounds != null) scene.hitSounds.TryGet(Options.neiro, out Don, out Ka);
            scene.hitAudio.PrepareAudioEffects(Don, Ka);
        }

        /// <summary>Who strikes the drum from the next attempt on; its badge follows.</summary>
        internal void SetAutoPlay(bool value)
        {
            AutoPlay = value;
            ShowModifiers();
        }

        void ShowModifiers()
        {
            if (Views.modifierBadges != null) Views.modifierBadges.Show(Options, AutoPlay);
        }

        /// <summary>Whether this is the lower lane: the 2P lane of Play.Double sits under the 1P lane.</summary>
        bool IsLowerLane => Views.transform is RectTransform rt && rt.anchoredPosition.y < -400;
        /// <summary>A scene's optional art: none unless every frame is there.</summary>
        static Sprite[] Art(Sprite[] sprites) => sprites != null && sprites.Length >= 3 && Array.TrueForAll(sprites, s => s != null) ? sprites : null;

        /// <summary>
        /// Makes the seat's 3D Don, or resets the one it has. The Don stands on lanes that show a
        /// nameplate (play, practice, 段位); a 2P lane is the lower one. Settings → 3D Don off (or a
        /// scene without the slot) leaves it out.
        /// </summary>
        void PrepareDon()
        {
            if (DonChara == null)
            {
                if (!SettingManager.EnsureInstance().Settings.display.chara3D) return;
                DonChara = new DonLaneDriver(this, Views.transform, IsLowerLane);
            }
            DonChara.Reset();
        }

        /// <summary>The look of a player who is not here, which came after their lane did.</summary>
        internal void Wear(Chara.DonLook look)
        {
            if (look.Equals(Look)) return;
            Look = look;
            DonChara?.Wear(look);
        }

        public void Release()
        {
            if (Session != null) Session.Judged -= OnJudged;
        }

        /// <summary>Swaps in another session for the same lane (practice attempts).</summary>
        public void Replace(PlaySession session)
        {
            if (Session != null) Session.Judged -= OnJudged;
            Session = session;
            Preview = null;
            ResetSoundAhead();
            if (Session != null) Session.Judged += OnJudged;
        }

        /// <summary>What a mode draws on this lane's notes (INoteLaneOverlay); add before Prepare.</summary>
        public void AddOverlay(INoteLaneOverlay overlay)
        {
            overlays.Add(overlay);
            renderer?.AddOverlay(overlay);
        }

        void ShowDifficulty(string course)
        {
            var image = Views.laneDifficulty;
            var sprites = scene.laneDifficultySprites;
            if (image == null || sprites == null || sprites.Length == 0) return;
            int index = (int)(SongInfo.DifficultyOf(course) ?? Difficulty.Oni);
            image.sprite = sprites[Math.Min(index, sprites.Length - 1)];
        }

        /// <summary>Judges this frame and draws the branch that is shown.</summary>
        public void Advance(double time)
        {
            using var marker = JudgeMarker.Auto();
            if (Remote != null)
            {
                remoteHit ??= RemoteHit;
                if (Remote.Advance(time, Session, remoteHit)) ShowRestored(time);
                UpdateBranchLane(time);
                return;
            }
            if (AutoPlay) SoundAhead(time);
            // Each recorded press is judged at its own time, before the frame's, as the play judged it.
            if (Replay != null)
                while (Replay.TryTake(time, out double at, out bool ka, out bool right)) ReplayHit(ka, right, at);
            // A press is judged where the chart was when it happened, before the frame's own time passes
            // the notes it could still hit: the order a recorded press is judged in too.
            if (!AutoPlay && Replay == null) HitFirstDrumPress();
            Session.Advance(time, AutoPlay);
            UpdateBranchLane(time);
        }

        void ReplayHit(bool isKa, bool right, double time)
        {
            PlayDrum(isKa);
            Feedback(isKa, right);
            hitKa = isKa;
            Session.Hit(isKa, time);
        }

        Action<bool, bool> remoteHit;
        /// <summary>The long note last struck during a silent catch-up; -1 for none.</summary>
        int restoredRoll = -1;
        bool IsSilent => Remote != null && Remote.Silent;

        void RemoteHit(bool isKa, bool right)
        {
            hitKa = isKa;
            if (IsSilent) return;
            PlayDrum(isKa);
            Feedback(isKa, right);
        }

        /// <summary>
        /// A silent catch-up brought the partner's play up to date: the lane shows how it stands (score, counts,
        /// combo, gauge, the long note under way), with none of the effects that led there.
        /// </summary>
        void ShowRestored(double time)
        {
            var v = Views;
            lastCombo = DisplayCombo;
            UpdateHud();
            v.soulGauge.SetPoints(GaugePoints, -1e6);
            if (v.balloonCounter.IsVisible && Session.Resolved[v.balloonCounter.NoteIndex]) v.balloonCounter.ResetDisplay();
            int index = restoredRoll;
            restoredRoll = -1;
            if (index < 0 || Session.Resolved[index]) return;
            var note = Session.Chart.Notes[index];
            if (note.IsDrumroll) v.drumrollCounter.RecordHit(index, Session.LongHits[index], time);
            else if (HasLeft(index, note, time)) return;
            else v.balloonCounter.RecordHit(index, note.BalloonHits, Session.LongHits[index], note.EndTime, time, Remote.JudgedTo);
        }

        /// <summary>
        /// The partner's balloon went at its tail before any hit on it was shown: a late hit
        /// counts, but does not bring it back.
        /// </summary>
        bool HasLeft(int index, ChartNote note, double time) => Remote != null && note.IsBalloon && time > note.EndTime
            && Views.balloonCounter.NoteIndex != index;

        BattleView battleEffects;

        /// <summary>
        /// 演奏バトル: the fight's view draws this lane's flying notes, and the lane's own hit face,
        /// ring, judgment text and timing text stay out.
        /// </summary>
        internal void UseBattleHitEffects(BattleView effects)
        {
            battleEffects = effects;
            // The fight's count of defeated enemies stands where the Don does.
            if (DonChara != null) DonChara.View.Alpha = 0;
            Views.hitFace.ResetDisplay();
            Views.hitRing.ResetDisplay();
            if (Views.noteArcs != null) Views.noteArcs.ResetDisplay();
            if (Views.timingFeedback != null) Views.timingFeedback.Clear();
        }

        /// <summary>
        /// Draws this frame's notes, HUD and effects. Presentation can keep running after the result
        /// is captured, without advancing judgment.
        /// </summary>
        public void ShowVisuals(double time, double renderTime, bool preview, bool hideSkipped)
        {
            using var marker = EffectsMarker.Auto();
            var v = Views;
            v.balloonCounter.ShowTime(time, Remote?.JudgedTo);
            v.drumrollCounter.ShowTime(time);
            RenderNotes(renderTime, preview, hideSkipped);
            v.soulGauge.ShowTime(time);
            if (battleEffects == null)
            {
                if (v.noteArcs != null) v.noteArcs.ShowTime(time);
                judgmentFade ??= v.judgment.GetComponent<ClipSampler>();
                judgmentFade.SampleOnce(GameTimeline.FrameTime - feedbackTime);
                v.hitFace.ShowTime(time);
                v.hitRing.ShowTime(time);
            }
            v.combo.ShowTime(time);
            v.comboAnnounce.ShowTime(time);
            for (int i = 0; i < v.drumFlashes.Length; i++) ShowFlash(i);
            DonChara?.Update(time);
        }

        /// <summary>How fast the shown session's lane scrolls at a chart time, in lane units a chart second.</summary>
        public double ScrollSpeed(double time, bool preview) => renderer.ScrollSpeed(Shown, time, preview);

        /// <summary>
        /// Draws the shown session's notes at a chart time, with the judge where #JPOSSCROLL has it.
        /// A paused practice previews its routes; while it plays (or rewinds) it hides what the
        /// attempt skipped, and browsing measures keeps past notes.
        /// </summary>
        public void RenderNotes(double time, bool preview, bool hideSkipped)
        {
            using var marker = NotesMarker.Auto();
            ShiftJudge(time);
            if (!renderer.Render(Shown, time, preview, hideSkipped)) return;
            if (Views.gogo != null) Views.gogo.ShowTime(Shown, time, preview);
            ShowLaneAlpha(time, preview);
        }

        /// <summary>
        /// The groups ShowLaneAlpha fades, found on first use.
        /// #LANE_ALPHA (TJAParser Documentation~/TJA-Specification.md §13): the lane background and
        /// the tints drawn on it (the branch route's, GOGO's) fade together; the notes, the judge
        /// circle and the HUD do not. A CanvasGroup each, so the clips that animate those images'
        /// own colours keep working under it. Over a background movie the lanes are see-through too
        /// (ChartBackdropView, the same groups): the two opacities multiply.
        /// </summary>
        CanvasGroup[] laneBackground;
        public float LaneAlphaShown => laneBackground != null && laneBackground.Length > 0 ? laneBackground[0].alpha : 1;

        void ShowLaneAlpha(double time, bool preview)
        {
            if (laneBackground == null)
            {
                var v = Views;
                laneBackground = new Component[] { v.noteLayer.parent.parent.Find("LaneBackground"),
                        v.branchLane != null ? v.branchLane.background : null, v.gogo != null ? v.gogo.lane : null }
                    .Where(c => c != null)
                    .Select(c => c.TryGetComponent(out CanvasGroup group) ? group : c.gameObject.AddComponent<CanvasGroup>())
                    .ToArray();
            }
            float alpha = (float)Shown.LaneAlphaAt(time, preview) * scene.MovieLaneAlpha;
            foreach (var group in laneBackground)
                if (group.alpha != alpha) group.alpha = alpha;
        }

        /// <summary>
        /// Input mutex: a frame judges only this seat's earliest drum press; later ones in the same frame are
        /// dropped, except one of the other colour when the first left a Kadon waiting for it.
        /// </summary>
        void HitFirstDrumPress()
        {
            bool first = true, kadonDone = false;
            foreach (var press in Input.PressesThisFrame)
            {
                bool ka = press.Key.IsKa();
                double time = scene.ChartTimeAt(press.Time + InputManager.DrumDelay);
                if (first) { Hit(ka, press.Key.IsRight(), time); first = false; continue; }
                if (kadonDone || Session == null || !Session.AwaitsKadon(ka, time))
                {
                    InputLog.Drop(Seat, press, "an earlier press this frame was judged");
                    continue;
                }
                Hit(ka, press.Key.IsRight(), time);
                kadonDone = true;
            }
        }

        void PlayDrum(bool isKa)
        {
            if (Muted) return;
            var clip = isKa ? Ka : Don;
            StallWatch.Doing("play: starting a drum sound");
            if (clip != null) scene.hitAudio.PlayAudioOneShot(clip, AudioGroup.Drum);
            StallWatch.Doing("play");
            DrumSounds++;
        }

        void Sound(AudioClip clip, AudioGroup? group = null)
        {
            if (!Muted && clip != null) scene.hitAudio.PlayAudioOneShot(clip, group);
        }

        /// <summary>
        /// SoundAhead's state, the three lines below likewise: per note, the strikes sounded ahead and
        /// those of them not judged yet; the notes that may have more to sound; the balloons whose pop
        /// already sounded; the first note the look-ahead has not reached.
        /// </summary>
        int[] aheadStrikes = Array.Empty<int>(), aheadOwed = Array.Empty<int>();
        readonly List<int> aheadOpen = new List<int>();
        readonly HashSet<int> aheadPopped = new HashSet<int>();
        int aheadHead;

        void ResetSoundAhead()
        {
            int count = Session?.Chart.Notes.Count ?? 0;
            // A repeating practice resets this for every pass over the same chart.
            if (aheadStrikes.Length != count) { aheadStrikes = new int[count]; aheadOwed = new int[count]; }
            else { Array.Clear(aheadStrikes, 0, count); Array.Clear(aheadOwed, 0, count); }
            aheadOpen.Clear(); aheadPopped.Clear(); aheadHead = 0;
        }

        /// <summary>
        /// Autoplay starts each strike's sound one output latency before its judgment while the play clock is
        /// the heard position of the music (AudioOptions.clock): a sound started at a note's time is itself
        /// heard one latency later, so the drum would come after the music. A clock on the sent position
        /// needs no lead (ClockTiming.SoundLead is 0). The note is still
        /// judged, and its effects shown, on time; the judgment skips the sounds already started.
        /// A strike the look-ahead did not see (a branch decided within the latency, a chart whose notes
        /// are not in time order) sounds at its judgment as before.
        /// </summary>
        void SoundAhead(double time)
        {
            var engine = AudioEngine.Instance;
            double lead = engine != null ? engine.Timing.SoundLead * scene.ClockRate : 0;
            if (lead <= 0) return;
            time += lead;
            var notes = Session.Chart.Notes;
            for (int k = aheadOpen.Count - 1; k >= 0; k--)
                if (!SoundAhead(aheadOpen[k], time)) aheadOpen.RemoveAt(k);
            for (; aheadHead < notes.Count && notes[aheadHead].Time <= time; aheadHead++)
                if (SoundAhead(aheadHead, time)) aheadOpen.Add(aheadHead);
        }

        /// <summary>Starts the sounds of what autoplay strikes on one note by `time`.</summary>
        /// <returns>
        /// Whether the note may have more to sound later: a long note still running, or a note on
        /// a branch not decided yet.
        /// </returns>
        bool SoundAhead(int i, double time)
        {
            var note = Session.Chart.Notes[i];
            if (Session.Resolved[i] || note.IsMine) return false;
            if (!Session.IsActive(note)) return Session.SelectedRoute(note.BranchId) == null;
            if (!note.IsLong)
            {
                StrikeAhead(i, note);
                return false;
            }
            int hits = Session.AutoLongHitsBy(i, time);
            while (aheadStrikes[i] < hits) StrikeAhead(i, note);
            if (Session.KindOf(i) == NoteKind.Balloon && aheadStrikes[i] >= note.BalloonHits)
            {
                if (aheadPopped.Add(i)) Sound(scene.balloonPop);
                return false;
            }
            return time < note.EndTime;
        }

        void StrikeAhead(int i, ChartNote note)
        {
            aheadStrikes[i]++; aheadOwed[i]++;
            PlayDrum(note.IsKa);
            if (note.IsKadon) PlayDrum(true);
            if (note.IsAdLib) Sound(scene.adLibHit, AudioGroup.Drum);
        }

        /// <summary>A strike with no time of its own (a test's, a mode's): at the frame's chart time.</summary>
        public void Hit(bool isKa, bool right) => Hit(isKa, right, ChartTime);

        /// <summary>
        /// Sounds, shows, records and judges one press of this lane's drum. The drum sounds in the
        /// frame that judges the press, so it waits out the input delay with the judgment.
        /// </summary>
        /// <param name="time">The chart time the press is judged at.</param>
        void Hit(bool isKa, bool right, double time)
        {
            if (Session == null || !scene.AcceptsHits || AutoPlay)
            {
                if (InputLog.Enabled)
                    InputLog.Judge(Seat, isKa, right, time, Session == null ? "no chart" : AutoPlay ? "autoplay" : "not accepting hits");
                return;
            }
            PlayDrum(isKa);
            Feedback(isKa, right);
            hitKa = isKa;
            Record.Inputs.Add(((time - scene.JudgeOffset) * 1000, Online.PlayRecord.TypeOf(isKa, right)));
            var result = Session.Hit(isKa, time);
            if (InputLog.Enabled) InputLog.Judge(Seat, isKa, right, time, result.ToString());
        }
        /// <summary>The seat's player's timing display, read when the lane is prepared.</summary>
        TimingDisplay timingDisplay = TimingDisplay.GoodAndOk;
        bool ShowsTiming(Judgment result) => timingDisplay.Shows(result);

        void Feedback(bool isKa, bool right)
        {
            int flash = (isKa ? 2 : 0) + (right ? 1 : 0);
            flashedAt[flash] = GameTimeline.FrameTime;
            ShowFlash(flash);
            scene.DrumStruck(Place, isKa, right);
        }
        /// <summary>Samples one drum flash's clip at the real time since that drum's last hit; the clip ends switched off.</summary>
        void ShowFlash(int index)
        {
            flashClips ??= Array.ConvertAll(Views.drumFlashes, flash => flash.GetComponent<ClipSampler>());
            flashClips[index].SampleOnce(GameTimeline.FrameTime - flashedAt[index]);
        }

        void OnJudged(int index, Judgment result)
        {
            var v = Views;
            if (result == Judgment.Bad) comboCarried = false;
            // Player::on_miss / on_note_correct: a drumroll or balloon hit neither adds to the streak nor ends it.
            if (result == Judgment.Bad) MissStreak++;
            else if (result != Judgment.Roll) MissStreak = 0;
            var judged = Session.Chart.Notes[index];
            if (result == Judgment.Roll) restoredRoll = IsSilent ? index : -1;
            if (IsSilent) return;
            bool left = HasLeft(index, judged, ChartTime);
            if (!left) DonChara?.OnJudged(index, result);
            if (result == Judgment.Roll && judged.IsDrumroll) scene.DrumrollHit(Place);
            if (result != Judgment.Roll)
            {
                scene.StageJudged(Place, result == Judgment.Bad, Session.BpmAt(ChartTime));
                // A mine is shown as 不可 but costs its own damage.
                if (judged.IsMine) SharedGauge?.ApplyMine();
                else SharedGauge?.ApplyJudgment(result, Session.GaugeRoute(index));
                v.soulGauge.SetPoints(GaugePoints, ChartTime);
            }
            // Autoplay: this strike's sounds were started ahead (SoundAhead).
            bool sounded = AutoPlay && index < aheadOwed.Length && aheadOwed[index] > 0;
            if (sounded) aheadOwed[index]--;
            if (AutoPlay)
            {
                // Alternate actual strikes, including every hit within the same long note. A Kadon
                // strikes don and ka together with opposite hands.
                var struck = Session.Chart.Notes[index];
                if (!sounded) PlayDrum(struck.IsKa);
                Feedback(struck.IsKa, nextAutoRight);
                if (struck.IsKadon) { if (!sounded) PlayDrum(true); Feedback(true, !nextAutoRight); }
                nextAutoRight = !nextAutoRight;
            }
            SpawnArc(index, result);
            if (judged.IsAdLib && !sounded) Sound(scene.adLibHit, AudioGroup.Drum);
            if (judged.IsMine) Sound(scene.mineHit, AudioGroup.Drum);
            bool big = judged.IsBigNote || judged.IsKadon;
            double judgedAt = ChartTime;
            if (battleEffects == null)
            {
                v.hitFace.Play(result, big, judgedAt);
                v.hitRing.Play(result, big, judgedAt);
            }
            if (result != Judgment.Roll)
            {
                // A note nobody hit says nothing and leaves the last press's text alone: 不可 is drawn for a press only.
                if (battleEffects == null && !Session.Missed[index])
                {
                    double? offset = Session.TimingOffsetMs(index);
                    if (v.timingFeedback != null)
                    {
                        if ((!AutoPlay || ShowsAutoTiming) && offset.HasValue && ShowsTiming(result)) v.timingFeedback.Show(offset.Value);
                        else v.timingFeedback.Clear();
                    }
                    // Long-note hits must not restart the previous normal judgment's text animation.
                    feedbackTime = GameTimeline.FrameTime;
                    v.judgment.sprite = scene.judgmentSprites[(int)result - 1];
                }
            }
            else if (Session.KindOf(index) == NoteKind.Balloon)
            {
                if (!left)
                    v.balloonCounter.RecordHit(index, judged.BalloonHits, Session.LongHits[index], judged.EndTime + JudgeOffset,
                        ChartTime, Remote?.JudgedTo);
                if (Session.LongHits[index] == judged.BalloonHits && !aheadPopped.Remove(index)) Sound(scene.balloonPop);
            }
            else if (Session.KusudamaOf(index) is Kusudama ball)
            {
                if (scene.kusudama != null) scene.kusudama.RecordHit(ball);
                if (ball.IsBroken && ball.BrokenBy == Session) Sound(scene.kusudamaPop);
            }
            else if (judged.IsDrumroll)
                v.drumrollCounter.RecordHit(index, Session.LongHits[index], judgedAt);
            UpdateHud();
        }

        /// <summary>
        /// Sends the judged note flying to the soul gauge.
        /// Good/ok notes 1-4 and Kadon fly as themselves, an Ad-Lib as the small note of the struck drum (autoplay
        /// strikes don); popped balloons fly as big don. Roll hits use the roll's size and the struck drum's colour
        /// (autoplay rolls with don). Kusudama never flies.
        /// </summary>
        void SpawnArc(int index, Judgment result)
        {
            if (Views.noteArcs == null && battleEffects == null) return;
            var note = Session.Chart.Notes[index];
            NoteKind shown = Session.KindOf(index), kind;
            if ((result == Judgment.Good || result == Judgment.Ok) && note.IsAdLib) kind = hitKa && !AutoPlay ? NoteKind.Ka : NoteKind.Don;
            else if (result == Judgment.Good || result == Judgment.Ok) kind = note.Kind;
            else if (result != Judgment.Roll || shown == NoteKind.Kusudama) return;
            else if (shown == NoteKind.Balloon)
            {
                if (Session.LongHits[index] != note.BalloonHits) return;
                kind = NoteKind.BigDon;
            }
            else if (note.Kind == NoteKind.BigRoll)
                kind = hitKa && !AutoPlay ? NoteKind.BigKa : NoteKind.BigDon;
            else kind = hitKa && !AutoPlay ? NoteKind.Ka : NoteKind.Don;
            // NoteArc's is_big picks the gauge burst's circle; popped balloons fly as big don.
            bool big = kind == NoteKind.BigDon || kind == NoteKind.BigKa || kind == NoteKind.Kadon;
            // The note leaves the judge where #JPOSSCROLL has it now (user request; OpenTaiko's
            // FlyingNotes start from the fixed skin point).
            var shift = JudgeShift.At(Session.Chart.JudgeMoves, ChartTime);
            if (battleEffects != null)
                battleEffects.SpawnArc(kind, shown == NoteKind.Balloon, ChartTime, new Vector2((float)shift.X, (float)shift.Y));
            else
                Views.noteArcs.Spawn(scene.noteSprites[(int)kind], big, ChartTime, shift.X, shift.Y);
        }

        public void UpdateHud()
        {
            var v = Views;
            var c = Carry;
            v.scoreCounter.Show(c.Score + Session.Score, Session.KiwamiThreshold);
            if (v.judgeCounter != null && v.judgeCounter.gameObject.activeSelf)
            {
                var (good, ok, bad, rolls) = ShownCounts;
                v.judgeCounter.Show(good, ok, bad, rolls);
            }
            int combo = DisplayCombo;
            v.combo.Show(combo);
            // Announce at 50, then at each 100th combo, once per combo change.
            if (combo != lastCombo && (combo == 50 || combo > 0 && combo % 100 == 0))
            {
                var voice = v.comboAnnounce.Announce(combo, ChartTime);
                Sound(voice, AudioGroup.Voice);
            }
            lastCombo = combo;
            HudUpdated?.Invoke();
        }

        void UpdateBranchLane(double time)
        {
            if (Views.branchLane == null) return;
            Views.branchLane.Select(Shown.DisplayBranchAt(time), time);
            Views.branchLane.ShowTime(time);
        }
        public void ShowBranchTime(double time)
        {
            if (Views.branchLane != null) Views.branchLane.ShowTime(time);
        }

        /// <summary>
        /// Practice: the attempt stopped. Its score, counts, combo and gauge stay up; what was
        /// still animating on the chart clock does not.
        /// </summary>
        public void StopAttempt()
        {
            ResetSoundAhead();
            Views.comboAnnounce.Hide();
            ResetEffects();
            MissStreak = 0;
            DonChara?.Reset();
        }

        /// <summary>Practice: everything this lane shows starts over at a new attempt.</summary>
        public void ResetAttempt()
        {
            var v = Views;
            Record.Inputs.Clear();
            ResetSoundAhead();
            nextAutoRight = true;
            // A replay opens with what the play had by then; a practice attempt has nothing.
            lastCombo = DisplayCombo;
            v.comboAnnounce.Hide();
            ResetEffects();
            MissStreak = 0;
            DonChara?.Reset();
            v.soulGauge.Initialize(GaugeThreshold, Place);
            if (GaugePoints > 0) v.soulGauge.SetPoints(GaugePoints, -1e6);
            UpdateHud();
        }

        /// <summary>
        /// Clears the effects timed on the chart clock (counters, kusudama, judgment text and faces, flying
        /// notes, drum flashes); a new attempt or a 段位 course's next song starts its clock over.
        /// </summary>
        public void ResetEffects()
        {
            var v = Views;
            v.balloonCounter.ResetDisplay();
            v.drumrollCounter.ResetDisplay();
            if (scene.kusudama != null) scene.kusudama.ResetDisplay();
            if (v.timingFeedback != null) v.timingFeedback.Clear();
            v.hitFace.ResetDisplay(); v.hitRing.ResetDisplay();
            if (v.noteArcs != null) v.noteArcs.ResetDisplay();
            feedbackTime = double.NegativeInfinity;
            judgmentFade ??= v.judgment.GetComponent<ClipSampler>();
            judgmentFade.SampleOnce(double.PositiveInfinity);
            for (int i = 0; i < flashedAt.Length; i++) { flashedAt[i] = double.NegativeInfinity; ShowFlash(i); }
        }

        public void ResetBranchLane(double time)
        {
            if (Views.branchLane == null) return;
            Views.branchLane.Initialize(Session.Chart.Branches.Count > 0);
            Views.branchLane.SetImmediate(Shown.DisplayBranchAt(time));
        }

        /// <summary>
        /// Gives the soul gauge a canvas of its own sorted under the note sprites.
        /// OpenTaiko draws the soul gauge after the lane and before the notes (t進行描画_ゲージ, then
        /// t進行描画_チップ), so notes a vertical SCROLL or #JPOSSCROLL carries up pass over it. The
        /// rest of the HUD (combo, score, flying notes…) stays above them. The note sprites sort at
        /// -1 (bar lines) to 10 (text); the lane's canvas is at -50.
        /// </summary>
        void PutSoulGaugeUnderNotes()
        {
            var gauge = Views.soulGauge;
            if (gauge == null) return;
            var canvas = gauge.GetComponent<Canvas>();
            if (canvas == null) canvas = gauge.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = PlayScene.SoulGaugeOrder;
        }

        /// <summary>
        /// What #JPOSSCROLL moves with the note origin, as OpenTaiko adds GetJPOSCROLLX/Y to them:
        /// the judge frame, judgment text, hit effects, GOGO fire and balloon counter, and the notes
        /// flying to the soul gauge leave from the moved judge (SpawnArc). The lane and its GOGO tint stay.
        /// </summary>
        RectTransform[] judgeFollowers;
        Vector2[] judgeHomes;
        void ShiftJudge(double time)
        {
            var v = Views;
            if (judgeFollowers == null)
            {
                var lane = v.noteLayer.parent.parent;
                judgeFollowers = new[] { lane.Find("JudgeCircle") as RectTransform, v.judgment != null ? v.judgment.rectTransform : null,
                        v.hitFace != null ? (RectTransform)v.hitFace.transform : null, v.hitRing != null ? (RectTransform)v.hitRing.transform : null,
                        v.gogo != null && v.gogo.fire != null ? v.gogo.fire.rectTransform : null,
                        v.balloonCounter != null ? (RectTransform)v.balloonCounter.transform : null }
                    .Where(t => t != null).ToArray();
                judgeHomes = judgeFollowers.Select(t => t.anchoredPosition).ToArray();
            }
            var shift = JudgeShift.At(Session.Chart.JudgeMoves, time);
            var offset = new Vector2((float)shift.X, -(float)shift.Y);
            for (int i = 0; i < judgeFollowers.Length; i++) judgeFollowers[i].anchoredPosition = judgeHomes[i] + offset;
        }
    }
}
