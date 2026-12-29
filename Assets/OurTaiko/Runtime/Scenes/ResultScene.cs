using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Nijiiro result screen (scenes/result.cpp + Scripts/result/*.lua), one ResultBoard per player:
    /// 1P's board on the left, 2P's on the right after a two-player play (result_2p.cpp). The screen is
    /// saved in the scene (ResultView); Awake binds it and fills in the run, and the sprites below are
    /// the per-run art.
    /// </summary>
    public sealed partial class ResultScene : MonoBehaviour, ISettledScreen
    {
        public RectTransform stage;
        public ResultView view;

        [Header("Board")]
        public Sprite[] difficulties;
        [Tooltip("mod_sanbai: the option plate for 1 .. 5 icons.")]
        public Sprite[] optionPlates;
        public OptionBadgeArt optionBadges;
        public Sprite[] judgeDigits, scoreDigits;

        [Header("Gauge")]
        [Tooltip("game/gauge/SoulGaugeArt: the play lanes' empty cells, shared with them.")]
        public SoulGaugeArt gauge;
        public Sprite[] rainbow;    // 8 cells per art, easy / normal / hard
        public Sprite clearCaption, clearCaptionDark, soul, soulDark;
        public Sprite[] soulFire;

        [Header("Crown and message")]
        public Sprite[] crowns;     // clear, full combo, donderful combo
        public Sprite[] gleam, messages;
        [Tooltip("crown/shine_clear, shine_fc, shine_dfc: crown_loop's three sweep frames for each crown, nine in that order. Empty: every crown sweeps with gleam's plain white frames.")]
        public Sprite[] crownShine;
        [Tooltip("crown/message 4..7: 2P's right-hand bubbles.")]
        public Sprite[] messages2P;

        [Header("High score")]
        public Sprite[] highScoreDigits;

        [Header("Timelines")]
        public TextAsset backgroundTimeline;
        public TextAsset fujiTimeline, successTimeline, crownTimeline, crownLoopTimeline, messageTimeline,
            judgeDigitTimeline, scoreDigitTimeline, fireTimeline, rainbowTimeline, highScoreTimeline;

        [Header("Audio")]
        public AudioSource bgm;
        public AudioSource loop, sfx, voice;
        public AudioClip rankSound;
        public AudioClip don, donBig, countStop, countLoop, achieve, atmosClear, crownSilver, crownGold, crownRainbow, highScoreVoice, fullComboVoice;
        public AudioClip[] messageVoices; // miss, near, success, perfect
        [Header("2P audio")]
        public AudioClip highScoreVoice2P, fullComboVoice2P;
        public AudioClip[] messageVoices2P;

        public const float GaugeScale = 0.7f, GaugeUnit = 21 * GaugeScale;
        /// <summary>The speech line under each message picture (miss, near, success, perfect).</summary>
        public static string MessageText(ResultMessage message) => L10n.Get("Result", MessageKeys[(int)message]);
        static readonly string[] MessageKeys = { "result.message.miss", "result.message.near", "result.message.success", "result.message.perfect" };
        /// <summary>
        /// The first clear cell per gauge art (easy, normal, hard); ClearCaptionX below is the クリア
        /// caption's x for the same arts.
        /// </summary>
        public static readonly int[] ClearCell = { 30, 35, 40 };
        public static readonly float[] ClearCaptionX = { 518, 585, 663 };
        /// <summary>
        /// The rainbow gauge's cels (anim/gauge_rainbow): each timeline track and the sprite frame it
        /// shows. FireLeaves (anim/fever_fire) and ShineLeaves (crown_loop) below likewise.
        /// </summary>
        internal static readonly (string Track, int Frame)[] RainbowLeaves = {
            ("#15@0", 0), ("#17@1", 1), ("#19@2", 2), ("#21@3", 3), ("#23@4", 4), ("#25@5", 5), ("#27@6", 6), ("#29@7", 7), ("#15@8", 0) };
        internal static readonly (string Track, int Frame)[] FireLeaves = {
            ("#40@0", 0), ("#44@0", 1), ("#46@0", 2), ("#48@0", 3), ("#50@0", 4), ("#52@0", 5), ("#54@0", 6), ("#56@0", 7) };
        internal static readonly (string Track, int Frame)[] ShineLeaves = { ("#65@1", 0), ("#67@1", 1), ("#69@1", 2) };

        /// <summary>
        /// crown_loop's sweep frame (0..2) for a crown: that crown's own art crossed by the light band
        /// (result_crown.lua t_shine) where the skin has it, else gleam's plain frame of the same shape.
        /// </summary>
        public static Sprite ShineFrame(Sprite[] crownShine, Sprite[] gleam, Crown crown, int frame)
        {
            int own = (Math.Max(1, (int)crown) - 1) * ShineLeaves.Length + frame;
            return crownShine != null && own < crownShine.Length && crownShine[own] != null ? crownShine[own] : gleam[frame];
        }

        /// <summary>1P's run; Boards[1] holds 2P's after a two-player play.</summary>
        public PlayResult Result { get; private set; }
        public ResultSequence Sequence => boards[0].Sequence;
        public IReadOnlyList<ResultBoard> Boards => boards;
        public bool IsLeaving { get; private set; }
        /// <summary>"How was this chart?", asked when the player leaves (ResultScene.Rating.cs).</summary>
        public ChartRatingPrompt Rating { get; private set; }
        /// <summary>"Add it to a playlist?", asked after an upvote (ResultScene.Rating.cs).</summary>
        public ChartPlaylistPrompt Playlists { get; private set; }
        /// <summary>One of the two questions is up and takes the player's drum.</summary>
        bool IsAsking => (Rating?.IsOpen ?? false) || (Playlists?.IsOpen ?? false);

        SceneSwitcher switcher;
        internal LumenClip SuccessClip, CrownClip, CrownLoop, MessageClip, JudgePop, ScorePop, FireClip, RainbowClip, HighScoreClip;
        LumenClip bgClip;
        ResultBackground background, fadeIn;
        readonly List<ResultBoard> boards = new List<ResultBoard>();
        double sceneStart, revealStart = -1;
        int countLoops;
        /// <summary>The frame each seat last acted on (1P and 2P can turn their own pages in the same frame).</summary>
        readonly int[] lastActionFrame = { -1, -1 };

        double Clock => GameTimeline.FrameTime * 1000;
        double Reveal => revealStart < 0 ? -1 : Clock - revealStart;

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            Result = switcher.ResultOf(0) ?? Placeholder();
            // A two-player result needs 2P's board in the scene; without it only 1P's is shown.
            var result2P = view.secondBoard != null ? switcher.ResultOf(1) : null;
            var played = SaveScores();
            PrepareRating(played, result2P);
            bgClip = Clip(backgroundTimeline); SuccessClip = Clip(successTimeline); CrownClip = Clip(crownTimeline);
            CrownLoop = Clip(crownLoopTimeline); MessageClip = Clip(messageTimeline); JudgePop = Clip(judgeDigitTimeline);
            ScorePop = Clip(scoreDigitTimeline); FireClip = Clip(fireTimeline); RainbowClip = Clip(rainbowTimeline);
            HighScoreClip = Clip(highScoreTimeline);
            sceneStart = Clock;
            Bind();
            boards.Add(new ResultBoard(this, 0, view, Result, result2P != null));
            if (view.secondBoard != null) view.secondBoard.gameObject.SetActive(result2P != null);
            if (result2P != null) boards.Add(new ResultBoard(this, 1, view.secondBoard, result2P, true));
            if (result2P != null && switcher.PlaysGhost) ShowGhostPlates(switcher.Request.Ghost);
            if (IsCabinetSolo) view.nameplate?.Pin(Remote.RemoteDirector.OwnPlayer(), LonePlace);
            if (view.secondAnalysis != null)
            {
                view.secondAnalysis.gameObject.SetActive(result2P != null);
                if (result2P != null) BindAnalysis(view.secondAnalysis, result2P, 1);
                else view.secondAnalysis.detailPage.gameObject.SetActive(false);
            }
            switcher.SceneChanging += OnSceneChanging;
            BuildRemote();
        }

        bool IsCabinetSolo => switcher.PlaysRemote && switcher.Request.Remote.IsAlone;
        /// <summary>The side a lone player's board is marked with: their drum's here, but at a cabinet of the hall their seat there.</summary>
        internal int LonePlace => IsCabinetSolo ? switcher.Request.Remote.LocalSeat : switcher.Lead.Index();

        /// <summary>The player's plate on their side and the recording's player on the other.</summary>
        void ShowGhostPlates(GhostMatch ghost)
        {
            var plates = new[] { view.nameplate, view.secondBoard.nameplate };
            var controller = PlayerInfoController.EnsureInstance();
            int own = switcher.Lead.Index();
            plates[ghost.PlayerLane]?.Pin(own == 0 ? controller.Info : controller.SecondInfo, ghost.PlayerLane);
            plates[ghost.GhostLane]?.Pin(new PlayerInfo { name = string.IsNullOrEmpty(ghost.Nickname) ? L10n.Get("Play", "ghost.defaultName") : ghost.Nickname }, ghost.GhostLane);
        }

        /// <summary>
        /// Takes the completed play from the switcher and saves each seat's score.
        /// Only entering ResultScene commits a completed play. Practice never enters this scene.
        /// Consume before saving so scene reloads and Editor previews cannot submit a run twice.
        /// </summary>
        /// <returns>The song of the play this entry committed; null when there was none to commit.</returns>
        SongDefinition SaveScores()
        {
            if (!switcher.TakeCompletedPlay(out var song, out var records)) return null;
            Online.PlayRecord RecordOf(int seat) => seat < records.Count ? records[seat] : null;
            // A ghost battle keeps the player's play only, as the player's own (SceneSwitcher.Lead); the
            // recording's result is shown and never saved.
            if (switcher.PlaysGhost)
            {
                bool below = switcher.Request.Ghost.PlayerLane == 1;
                var played = below ? switcher.ResultOf(1) : Result;
                if (played != null) SaveScore(song, played, RecordOf(below ? 1 : 0), switcher.Lead.Index());
                return song;
            }
            // A remote play with a partner keeps the player's own half; the lane is 1P's whichever seat the room gave them.
            if (switcher.RemoteOutcome is { } remote)
            {
                SaveRemoteScore(song, Result, RecordOf(0), switcher.Lead.Index(), remote.MatchId, remote.Match.LocalSeat);
                return song;
            }
            // A lone player's score is their side's account's (SceneSwitcher.Lead; 1P's with two players).
            var second = switcher.ResultOf(1);
            var match = second != null ? MatchOf(song, Result, second) : default;
            SaveScore(song, Result, RecordOf(0), switcher.Lead.Index(), match: match.First);
            if (second != null) SaveScore(song, second, RecordOf(1), 1, match: match.Second);
            return song;
        }

        /// <summary>
        /// Saves a remote two-player play's own half: the partner's game sends theirs. Both name the match the
        /// remote service gave, each with the seat it gave too, which is not the seat of the account here.
        /// </summary>
        /// <param name="own">The result of the lane this player played, not the partner's as shown here.</param>
        /// <param name="account">The seat whose account it is (SceneSwitcher.Lead).</param>
        /// <param name="matchId">IRemoteLink.MatchId.</param>
        /// <param name="seat">RemoteMatch.LocalSeat: 0 is 1P, 1 is 2P.</param>
        internal static void SaveRemoteScore(SongDefinition song, PlayResult own, Online.PlayRecord record, int account, string matchId, int seat)
            => SaveScore(song, own, record, account, match: new Online.ScoreMatch(matchId, seat + 1, remote: true));

        /// <summary>
        /// The two scores of a two-player play as one play, new for every play; none unless both go up,
        /// each to an account of its own (a remembered one while the server cannot be reached).
        /// </summary>
        static (Online.ScoreMatch First, Online.ScoreMatch Second) MatchOf(SongDefinition song, PlayResult first, PlayResult second)
        {
            if (!first.IsRecordable || !second.IsRecordable || !SongScores.IsOnline(song)) return default;
            var online = Online.OnlineManager.Instance;
            var chart = online != null ? online.ChartOf(song) : null;
            if (chart == null) return default;
            string account = online.UploadAccount(chart, (int)first.Difficulty, 0, first.Side), other = online.UploadAccount(chart, (int)second.Difficulty, 1, second.Side);
            return account != null && other != null && account != other ? Online.ScoreMatch.New() : default;
        }

        /// <summary>
        /// Saves one seat's result where its chart keeps scores.
        /// Local charts keep every seat's best in the one score database. Online, each seat uploads
        /// its own course and block with its own account; a seat without a login is skipped.
        /// A play from the offline cache is queued for the seat's account on that server
        /// and goes up once the server connects again.
        /// </summary>
        /// <param name="withDan">
        /// The song was played in an attempt at one of the site's 段位 courses: the score is returned to go
        /// up with the attempt instead of alone.
        /// </param>
        /// <param name="match">The two-player play it is one of the two scores of (MatchOf, SaveRemoteScore).</param>
        /// <returns>The score for the 段位 attempt; null when it was saved or queued here, or is not a result to keep.</returns>
        internal static Newtonsoft.Json.Linq.JObject SaveScore(SongDefinition song, PlayResult result, Online.PlayRecord record, int seat,
            bool withDan = false, Online.ScoreMatch match = null)
        {
            // Auto play and a custom judge window are not real results.
            if (!result.IsRecordable) return null;
            if (!SongScores.IsOnline(song)) { ScoreStore.Shared.Save(result); return null; }
            var online = Online.OnlineManager.Instance;
            var chart = online != null ? online.ChartOf(song) : null;
            if (chart == null) return null;
            int difficulty = (int)result.Difficulty;
            var best = online.Client.Best(chart, difficulty, seat, result.Side);
            if (best != null) result.PreviousBest = (int)Math.Min(int.MaxValue, Math.Max(result.PreviousBest, best.Score));
            var score = new Online.OnlineScore
            {
                Good = result.Good, Ok = result.Ok, Bad = result.Bad, Score = result.Score,
                Drumroll = result.Rolls, MaxCombo = result.MaxCombo, ClearStatus = (int)result.StoredCrown,
                AdLibGood = result.AdLibGood, AdLibOk = result.AdLibOk, Mines = result.Mines,
            };
            var withAttempt = withDan ? online.Client.DanAttemptScore(chart, difficulty, score, record, result.Side, seat) : null;
            if (withAttempt == null) online.Submit(chart, difficulty, score, record, seat, result.Side, match);
            return withAttempt;
        }


        static LumenClip Clip(TextAsset asset) => asset != null ? LumenClip.Parse(asset.text) : LumenClip.Empty;

        /// <summary>Opening the Result scene on its own shows a sample failed run instead of an empty board.</summary>
        static PlayResult Placeholder() => new PlayResult
        {
            Title = "TEST PULSE", Subtitle = "OurTaiko", Course = "Oni", Difficulty = Difficulty.Oni, Level = 9,
            Score = 754320, Good = 612, Ok = 98, Bad = 47, MaxCombo = 233, Rolls = 41, GaugePoints = 6420, AutoPlay = true,
        };

        void Start()
        {
            bgm.SetAudioGroup(AudioGroup.Bgm);
            voice.SetAudioGroup(AudioGroup.Voice);
            sfx.PrepareAudioEffects(don, donBig, countStop, achieve, atmosClear, crownSilver, crownGold, crownRainbow, rankSound);
            voice.PrepareAudioTracks(highScoreVoice, fullComboVoice, highScoreVoice2P, fullComboVoice2P);
            voice.PrepareAudioTracks(messageVoices);
            if (messageVoices2P != null) voice.PrepareAudioTracks(messageVoices2P);
            loop.PrepareAudioTracks(countLoop);
            bgm.loop = true;
            bgm.PlayAudio();
        }

        void OnDestroy()
        {
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
        }

        void OnSceneChanging(string scene)
        {
            IsLeaving = true;
            loop.StopAudio();
        }

        void Update()
        {
            double clock = Clock;
            // The reveal clock starts once the global cover has opened, like the play scene.
            // A remote play's two results come first (ResultScene.Remote): the own one is counted out when it is asked for.
            if (revealStart < 0 && !switcher.IsInputBlocked && !RemoteShown) revealStart = clock;
            // The sky clears with whichever board cleared first.
            float clear = 0;
            foreach (var board in boards)
            {
                float own = board.Clear(clock);
                board.ShowSuccess(own);
                clear = Math.Max(clear, own);
            }
            background.Draw(clock - sceneStart, clear);
            UpdateRemote();
            if (revealStart < 0) { fadeIn.Group.alpha = 1; fadeIn.Draw(clock - sceneStart, 0); return; }

            double now = Reveal;
            foreach (var board in boards) board.Advance(now, clock);
            if (!RemoteShown) HandleInput();
            if (view.analysis != null) view.analysis.SetReady(CanAdvance);
            if (boards.Count > 1 && view.secondAnalysis != null) view.secondAnalysis.SetReady(CanAdvance);

            // result animation 15: the backdrop drawn on top, faded out after 100 ms over 316.67 ms.
            float cover = 1 - (float)Math.Min(1, Math.Max(0, (now - ResultSequence.FadeInDelayMs) / ResultSequence.FadeInMs));
            fadeIn.Group.alpha = cover;
            fadeIn.Group.gameObject.SetActive(cover > 0);
            if (cover > 0) fadeIn.Draw(clock - sceneStart, clear);
            foreach (var board in boards) board.Draw(now);
        }

        /// <summary>Result2PScreen::reveal_end_ms: the screen settles once every board has.</summary>
        bool RevealEnded => boards.All(board => board.Sequence.RevealEndMs > 0);
        /// <summary>
        /// Everything has come in and the screen is not asking how the chart was, nor leaving. The
        /// result of a room's round, or of a song played with a remote partner, is never settled: the room goes on
        /// without the player meanwhile.
        /// </summary>
        public bool IsSettled => RevealEnded && !IsLeaving && !IsAsking && !switcher.PlaysMulti && !switcher.PlaysRemote;
        bool CanAdvance => boards.All(board => board.Sequence.CanAdvance);

        /// <summary>
        /// Each board's player's first drum press of the frame: its ka turns its own board's pages, a
        /// don from either skips or leaves. A single board is the lone player's, on their own side's
        /// drum (SceneSwitcher.Lead: 1P, or a lone 2P's 2P).
        /// </summary>
        void HandleInput()
        {
            if (IsAsking) { HandleRatingInput(); return; }
            // A ghost battle has one player: only their own drum works the result, and their ka turns
            // both boards' pages together.
            if (boards.Count > 1 && switcher.PlaysGhost)
            {
                foreach (var press in InputManager.Players[switcher.Lead.Index()].PressesThisFrame)
                {
                    if (press.Key.IsKa()) for (int board = 0; board < boards.Count; board++) ChangePage(board, press.Key.IsRight() ? 1 : -1);
                    else Don(switcher.Request.Ghost.PlayerLane);
                    break;
                }
                return;
            }
            for (int board = 0; board < boards.Count; board++)
                foreach (var press in InputManager.Players[boards.Count > 1 ? board : switcher.Lead.Index()].PressesThisFrame)
                {
                    if (press.Key.IsKa()) ChangePage(board, press.Key.IsRight() ? 1 : -1);
                    else Don(board);
                    break;
                }
        }

        ResultAnalysisView AnalysisOf(int seat) => seat == 0 ? view.analysis : boards.Count > 1 ? view.secondAnalysis : null;

        /// <summary>ResultScreen::handle_input: a don press skips the reveal, or leaves once it has settled.</summary>
        public void Don() => Don(0);

        void Don(int seat)
        {
            if (!CanAct(seat)) return;
            lastActionFrame[0] = lastActionFrame[1] = Time.frameCount;
            if (!RevealEnded)
            {
                if (!SkipAll()) return;
                sfx.PlayAudioOneShot(this.don);
                sfx.PlayAudioOneShot(donBig);
                return;
            }
            if (!CanAdvance) return;
            sfx.PlayAudioOneShot(this.don);
            Leave();
        }

        /// <summary>
        /// Whether a seat's press counts now: the reveal has started and faded in, nothing covers or
        /// leaves the screen, and the seat has not already acted this frame.
        /// </summary>
        bool CanAct(int seat) => !IsLeaving && !switcher.IsInputBlocked && revealStart >= 0 && !IsAsking
            && Sequence.FadeInFinished && lastActionFrame[seat] != Time.frameCount;

        /// <summary>Lands every board's reveal at once; false when none could skip.</summary>
        bool SkipAll()
        {
            bool skipped = false;
            foreach (var board in boards) skipped |= board.Skip(Reveal, Clock);
            if (skipped) { countLoops = 0; loop.StopAudio(); }
            return skipped;
        }

        public void ChangePage(int direction) => ChangePage(0, direction);
        public void ChangePage(int seat, int direction) => ShowPage(seat, !(AnalysisOf(seat)?.Details ?? false), direction);

        void AdjustTiming(int seat, bool audio)
        {
            var analysis = AnalysisOf(seat);
            if (!CanAct(seat) || analysis == null || !analysis.ApplyOffset(audio)) return;
            lastActionFrame[seat] = Time.frameCount;
            sfx.PlayAudioOneShot(don);
        }

        public void ShowPage(bool details, int direction = 1) => ShowPage(0, details, direction);

        /// <summary>One board's score / timing-detail pages; the first turn also lands every reveal.</summary>
        public void ShowPage(int seat, bool details, int direction = 1)
        {
            var analysis = AnalysisOf(seat);
            if (!CanAct(seat) || analysis == null || analysis.IsTransitioning || analysis.Details == details) return;
            lastActionFrame[seat] = Time.frameCount;
            if (!RevealEnded && !SkipAll()) return;
            analysis.SetPage(details, direction);
        }

        void Leave()
        {
            if (LeaveToRemote() || IsLeaving || AskRating()) return;
            IsLeaving = true;
            // With another song to come a cabinet's room asks for it; else there is only the way out.
            if (switcher.CabinetTurn is { MayPlayAgain: false }) { Remote.RemoteSession.Current.Leave(); switcher.LeaveCabinet(); }
            else switcher.ReturnToMenu();
        }

        /// <summary>A board's cue: shared sounds, and that seat's voices (the 2p voices for 2P).</summary>
        internal void PlayCue(ResultCue cue, ResultBoard board)
        {
            bool second = board.Seat == 1;
            switch (cue)
            {
                // Two boards count at once on the one loop: it stops when the last one lands.
                case ResultCue.CountLoopStart:
                    if (countLoops++ == 0) { loop.clip = countLoop; loop.loop = true; loop.PlayAudio(); }
                    break;
                case ResultCue.CountLoopStop: if (--countLoops <= 0) { countLoops = 0; loop.StopAudio(); } break;
                case ResultCue.AchieveSoul: sfx.PlayAudioOneShot(achieve); break;
                case ResultCue.RowLanded: sfx.PlayAudioOneShot(countStop); break;
                case ResultCue.ScoreLanded: sfx.PlayAudioOneShot(donBig); break;
                case ResultCue.HighScore: PlayVoice(second ? highScoreVoice2P : highScoreVoice); break;
                case ResultCue.ScoreRank: sfx.PlayAudioOneShot(rankSound); break;
                case ResultCue.Crown:
                    var crown = board.Result.ResultCrown;
                    sfx.PlayAudioOneShot(crown == Crown.DonderfulCombo ? crownRainbow : crown == Crown.FullCombo ? crownGold : crownSilver);
                    if (crown == Crown.FullCombo || crown == Crown.DonderfulCombo) PlayVoice(second ? fullComboVoice2P : fullComboVoice);
                    break;
                case ResultCue.Message:
                    var voices = second && messageVoices2P != null && messageVoices2P.Length > 0 ? messageVoices2P : messageVoices;
                    PlayVoice(voices[(int)board.Result.Message]);
                    break;
                case ResultCue.SuccessBackground: sfx.PlayAudioOneShot(atmosClear); break;
            }
        }

        void PlayVoice(AudioClip clip)
        {
            if (clip == null) return;
            voice.StopAudio();
            voice.clip = clip;
            voice.PlayAudio();
        }

        // ---------------------------------------------------------------- binding

        /// <summary>The shared screen: backdrop, song title and the analysis pages (1P's).</summary>
        void Bind()
        {
            background = new ResultBackground(view.background, bgClip, Clip(fujiTimeline));
            fadeIn = new ResultBackground(view.fadeIn, bgClip, Clip(fujiTimeline));
            view.songTitle.text = Result.Title;
            view.songTitle.Squeeze(view.songTitle.rectTransform.sizeDelta.x);

            if (view.analysis != null) BindAnalysis(view.analysis, Result, 0);
        }

        /// <summary>A board's pages: its own result, page controls and timing adjustments.</summary>
        void BindAnalysis(ResultAnalysisView analysis, PlayResult result, int seat)
        {
            analysis.Bind(result);
            analysis.action.Clicked = Don;
            analysis.previous.Clicked = () => ChangePage(seat, -1);
            analysis.next.Clicked = () => ChangePage(seat, 1);
            analysis.scoreTab.Clicked = () => ShowPage(seat, false, -1);
            analysis.detailTab.Clicked = () => ShowPage(seat, true, 1);
            analysis.swipeArea.Swiped = direction => ChangePage(seat, direction);
            if (analysis.adjustAudio != null)
            {
                analysis.adjustAudio.Clicked = () => AdjustTiming(seat, true);
                analysis.adjustJudge.Clicked = () => AdjustTiming(seat, false);
                analysis.adjustAudio.Swiped = analysis.adjustJudge.Swiped = direction => ChangePage(seat, direction);
            }
        }
    }
}
