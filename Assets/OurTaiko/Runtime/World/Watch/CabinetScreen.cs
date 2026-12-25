using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World.Proto;
using UnityEngine;
using UnityEngine.Rendering;

namespace OurTaiko.World
{
    /// <summary>
    /// The screen of one cabinet of the hall: a card of who is there (CabinetCard), or, while somebody is near enough to
    /// watch, the lanes of the play (WatchScene) and what is heard of it, all on the view's clock (WatchClock). The
    /// picture is a texture on the cabinet's mesh, which a close view may lay over the whole screen as well. What cannot
    /// be shown as its players see it (a chart that is not theirs, other rules, a song that cannot be had) stays a card.
    /// </summary>
    public sealed class CabinetScreen : MonoBehaviour
    {
        /// <summary>A card's texture where no play is watched.</summary>
        public static readonly Vector2Int CardSize = new Vector2Int(960, 540);
        /// <summary>How long the result of a watched play stays.</summary>
        public const double ResultSeconds = 10;
        /// <summary>
        /// The most a play waits for its backdrop's files, on the card. Shorter than a play of the player's own waits
        /// (SongLoadingScene.stageSeconds): this one goes on meanwhile.
        /// </summary>
        const double StageSeconds = 8;

        static readonly int BaseMap = Shader.PropertyToID("_BaseMap"), MainTex = Shader.PropertyToID("_MainTex"), BaseColor = Shader.PropertyToID("_BaseColor");

        /// <summary>Where the songs and the players' looks come from; tests and the trial have their own.</summary>
        public static IWatchSource Source { get; set; } = new SiteWatchSource();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Source = new SiteWatchSource();

        /// <summary>A play being got ready or shown.</summary>
        sealed class Watched
        {
            public WatchedPlay Play;
            public CancellationTokenSource Gone = new CancellationTokenSource();
            public Task<(WatchMatch Match, StageChoice Backdrop)> Loading;
            public WatchMatch Match;
            public WatchScene Scene;
            public Task<SongDefinition> LoadingMusic;
            /// <summary>Nobody listens to LoadingMusic any more; the play may go on being watched.</summary>
            public CancellationTokenSource Unheard;
            public WatchMusic Music;
            public bool NoMusic;
            /// <summary>It is over, or could not be shown: the card has the screen again.</summary>
            public bool Done;
            public double ResultUntil = double.NaN;
        }

        Renderer target;
        MaterialPropertyBlock block;
        Cabinet cabinet;
        Watched watched;
        readonly RemotePartner[] partners = new RemotePartner[2];
        /// <summary>By seat, the partner's Version that is shown; -1 for none of this partner's.</summary>
        readonly int[] worn = new int[2];
        Vector2Int size = CardSize;
        int fps = 30;
        double drawnAt = double.NegativeInfinity;
        WatchHearing hearing;
        float loudness = 1;
        bool cardIsOld = true;
        Sprite jacket;
        SongDefinition song;
        string songId, fetched;

        /// <summary>A screen that shows its picture on a mesh; null: nowhere but in Texture.</summary>
        public static CabinetScreen Create(Renderer target)
        {
            var screen = new GameObject(nameof(CabinetScreen)).AddComponent<CabinetScreen>();
            if (target != null) screen.transform.SetParent(target.transform, false);
            screen.target = target;
            return screen;
        }

        /// <summary>What the screen shows. Another object after Watch, Stop or a change of size.</summary>
        public RenderTexture Texture { get; private set; }
        /// <summary>The song time shown, in seconds; NaN while no play is. It moves on every frame, whatever the screen's own rate.</summary>
        public double ViewTime => watched?.Match != null && !watched.Done ? watched.Match.Clock.Time : double.NaN;
        /// <summary>The music as it plays; null while there is none.</summary>
        public WatchMusic Music => watched?.Music;
        /// <summary>Whether the lanes of a play are on the screen.</summary>
        public bool IsLive => watched?.Scene != null;
        /// <summary>A strike as the lanes show it: the seat (0 is 1P) and the strike.</summary>
        public event Action<int, StrikeSeen> Struck;

        /// <summary>By user id: whom the player has blocked. They play here without name, plate or Don of their own.</summary>
        public Func<string, bool> IsBlocked { get; set; } = userId => false;

        /// <summary>
        /// What is heard of the play watched here; a card is silent. Several screens may be heard at once, each with its
        /// own song. From Nearby to Focus and back the music plays on.
        /// </summary>
        public WatchHearing Hearing
        {
            get => hearing;
            set
            {
                if (hearing == value) return;
                hearing = value;
                if (watched?.Scene != null) watched.Scene.Hearing = value;
                if (value == WatchHearing.Nothing) StopMusic();
            }
        }

        /// <summary>How loud it is heard Nearby, from 0 to 1 (as in a play). Whoever knows how far off the player is says so on every frame.</summary>
        public float Loudness
        {
            get => loudness;
            set
            {
                if (loudness == value) return;
                loudness = value;
                if (watched?.Scene != null) watched.Scene.Loudness = value;
            }
        }

        /// <summary>What the hall knows of the cabinet. It is shown while no play is watched, and once one is over.</summary>
        public void ShowCard(Cabinet cabinet)
        {
            this.cabinet = cabinet;
            cardIsOld = true;
            if (watched == null || watched.Done) KnowPlayers(cabinet.Room);
            if (hearing != WatchHearing.Nothing && cabinet.Room?.Phase == Phase.Loading) _ = FetchMusicAsync(cabinet.Room.Song);
        }

        /// <summary>
        /// The next song's music, while its players load it as well: it is on the disk by the time their play is
        /// watched. The room carries the chart until they begin; a watched play has its own.
        /// </summary>
        async Task FetchMusicAsync(Song next)
        {
            string id = next.Source + "/" + next.ChartId;
            if (fetched == id) return;
            fetched = id;
            try { await Source.LoadAsync(next, true, destroyCancellationToken); }
            // Asked for again, and said, when the play is there.
            catch (Exception) { fetched = null; }
        }

        /// <summary>
        /// Shows a play in a 16:9 texture of a size, drawn so many times a second; the card stays until the play is
        /// ready. The same play again only changes the picture.
        /// </summary>
        public void Watch(WatchedPlay play, Vector2Int size, int fps)
        {
            this.size = size;
            this.fps = Math.Max(1, fps);
            cardIsOld = true;
            if (watched?.Play == play) return;
            Drop();
            watched = new Watched { Play = play };
            KnowPlayers(play.Room);
            watched.Loading = LoadAsync(play, watched.Gone.Token);
        }

        /// <summary>Back to the card; the play, its texture and its sounds are let go of.</summary>
        public void Stop()
        {
            if (watched == null) return;
            Drop();
            size = CardSize;
            cardIsOld = true;
            if (cabinet != null) KnowPlayers(cabinet.Room);
        }

        void Drop()
        {
            if (watched == null) return;
            watched.Gone.Cancel();
            Finish();
            watched = null;
        }

        /// <summary>The lanes go; what the play came to may still be shown.</summary>
        void Finish()
        {
            StopMusic();
            if (watched.Scene != null) Destroy(watched.Scene.gameObject);
            watched.Scene = null;
            watched.Done = true;
            cardIsOld = true;
        }

        // ---------------------------------------------------------------- getting ready

        static async Task<(WatchMatch, StageChoice)> LoadAsync(WatchedPlay play, CancellationToken cancel)
        {
            if (!WatchMatch.KnowsRules(play)) throw new InvalidOperationException("it is judged by rules " + play.Rules);
            var (tja, _) = await Source.LoadAsync(play.Room.Song, false, cancel);
            var blocks = play.Room.Members.OrderBy(member => member.Seat).Select(member => (member.Setup.Course, member.Setup.Side)).ToList();
            var charts = await Task.Run(() => blocks.Select(block => TjaParser.Parse(tja, block.Course, block.Side)).ToList(), cancel);
            cancel.ThrowIfCancellationRequested();
            // Each seat changes its chart by its own options, so each has one of its own.
            int next = 0;
            var match = WatchMatch.Of(play, (_, _) => charts[next++], out string refusal);
            if (match == null) throw new InvalidOperationException(refusal);
            return (match, await ChooseBackdropAsync(play, match, SongInfo.Read(tja).ScenePreset, cancel));
        }

        /// <summary>
        /// The play's backdrop, chosen as its players' own games choose it: the chart's SCENEPRESET, else a draw (a
        /// remote play has no folder to ask for one), with the files that are not here downloaded. Where they do not
        /// come in time it is drawn out of what is here. The draw is the players' own (Room.stage_seed); a server that
        /// sends none leaves it to each, and the play then gets the same one when it is come back to.
        /// </summary>
        public static async Task<StageChoice> ChooseBackdropAsync(WatchedPlay play, WatchMatch match, string preset, CancellationToken cancel)
        {
            var mode = WatchScene.StageModeOf(match);
            var presets = new[] { preset };
            var draw = StageDraw.Of(play.Room.StageSeed);
            // Nobody else is to come to the same, so a hash that may differ from machine to machine will do.
            if (!draw.IsShared) draw = StageDraw.Own(play.MatchId.GetHashCode());
            using var inTime = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            inTime.CancelAfter(TimeSpan.FromSeconds(StageSeconds));
            try { return await StageDownloads.ResolveAsync(presets, mode, match.Seats.Count, draw, ServerConfig.Site, inTime.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                Log.Info("World", "The backdrop of " + play.MatchId + " did not come in time; it is drawn out of what is here.");
                return StageLibrary.ChooseHere(presets, mode, draw);
            }
        }

        static async Task<SongDefinition> LoadMusicAsync(WatchedPlay play, CancellationToken cancel)
        {
            var (tja, path) = await Source.LoadAsync(play.Room.Song, true, cancel);
            var engine = AudioEngine.EnsureInstance();
            var music = ScriptableObject.CreateInstance<SongDefinition>();
            music.name = play.Room.Song.ChartId;
            music.audioPath = path;
            if (!engine.Available || string.IsNullOrEmpty(path)) return music;
            try
            {
                string measured = SettingManager.EnsureInstance().Settings.play.autoOffset ? tja : null;
                using var decode = new BackgroundAudioDecode(() => System.IO.File.ReadAllBytes(path), engine, true, onsets: measured != null);
                while (!decode.IsDone && !cancel.IsCancellationRequested) await Task.Yield();
                cancel.ThrowIfCancellationRequested();
                if (!decode.Succeeded) throw decode.Error;
                var audio = decode.Take();
                music.SetPreparedAudio(audio);
                if (measured != null) music.measuredOffsetMs = await MeasureAsync(music.name, audio.Onsets, measured);
                return music;
            }
            catch { LetGo(music); throw; }
        }

        /// <summary>As in a play (SongLoadingScene): a song with a chart that cannot be read keeps its own OFFSET.</summary>
        static async Task<float> MeasureAsync(string name, Offset.OnsetEnvelope onsets, string tja)
        {
            try { return AutoOffset.Correction(await Task.Run(() => AutoOffset.Measure(onsets, tja))); }
            catch (Exception error)
            {
                Log.Warn("AutoOffset", name + ": not measured: " + error.Message);
                return 0;
            }
        }

        void StopMusic()
        {
            if (watched?.LoadingMusic == null) return;
            watched.Music?.Stop();
            watched.Music = null;
            _ = LetGoAsync(watched.LoadingMusic);
            watched.LoadingMusic = null;
            // After LetGoAsync has it in hand: what is still on its way is given up, and does not hold up the next.
            watched.Unheard.Cancel();
            watched.NoMusic = false;
        }

        /// <summary>A song nobody listens to any more, which may still be on its way.</summary>
        static async Task LetGoAsync(Task<SongDefinition> loading)
        {
            SongDefinition song;
            try { song = await loading; }
            catch (Exception) { return; } // Said when it was missed, or given up with the play.
            LetGo(song);
        }

        static void LetGo(SongDefinition song)
        {
            song.TakePreparedAudio()?.Dispose();
            Destroy(song);
        }

        // ---------------------------------------------------------------- frames

        void Update()
        {
            if (watched != null && !watched.Done) Advance();
            for (int seat = 0; seat < 2; seat++)
            {
                if (partners[seat] == null || worn[seat] == partners[seat].Version) continue;
                worn[seat] = partners[seat].Version;
                if (watched?.Scene != null) watched.Scene.Wear(partners[seat]); else cardIsOld = true;
            }
            if (watched?.Scene == null) DrawCard();
        }

        void Advance()
        {
            if (watched.Match == null)
            {
                if (!watched.Loading.IsCompleted) return;
                if (!watched.Loading.IsCompletedSuccessfully)
                {
                    Log.Warn("World", "The play " + watched.Play.MatchId + " cannot be shown: " + watched.Loading.Exception?.GetBaseException().Message);
                    Finish();
                    return;
                }
                watched.Match = watched.Loading.Result.Match;
            }
            var clock = watched.Match.Clock;
            watched.Match.Advance();
            if (!clock.Started) return;
            bool first = watched.Scene == null;
            if (first)
            {
                var titles = Titles(watched.Play.Room.Song);
                try { watched.Scene = WatchScene.Create(watched.Match, watched.Loading.Result.Backdrop, titles.Title, titles.Subtitle, partners, hearing); }
                catch (Exception error)
                {
                    // The card stays: it would go wrong again on every frame.
                    Log.Exception("World", error);
                    Finish();
                    return;
                }
                watched.Scene.Loudness = loudness;
                watched.Scene.Struck += (seat, strike) => Struck?.Invoke(seat, strike);
            }
            if (hearing != WatchHearing.Nothing) FollowMusic(clock);
            double now = GameTimeline.FrameTime;
            // Half a frame of the game early rather than one late.
            bool due = first || now - drawnAt >= 1.0 / fps - Time.unscaledDeltaTime / 2;
            watched.Scene.view.enabled = due;
            if (!due) return;
            drawnAt = now;
            watched.Scene.view.targetTexture = Fit();
            watched.Scene.Show(clock.Time);
            if (!watched.Scene.IsOver) return;
            Finish();
            if (watched.Play.Stats.Any(stats => stats != null)) watched.ResultUntil = now + ResultSeconds;
        }

        void FollowMusic(WatchClock clock)
        {
            if (watched.LoadingMusic == null)
            {
                watched.Unheard = new CancellationTokenSource();
                watched.LoadingMusic = LoadMusicAsync(watched.Play, watched.Unheard.Token);
            }
            if (watched.Music == null)
            {
                if (!watched.LoadingMusic.IsCompleted) return;
                if (!watched.LoadingMusic.IsCompletedSuccessfully)
                {
                    if (watched.NoMusic) return;
                    // It is asked for again when the play is next heard.
                    watched.NoMusic = true;
                    Log.Warn("World", "The music of " + watched.Play.MatchId + " cannot be played: " + watched.LoadingMusic.Exception?.GetBaseException().Message);
                    return;
                }
                var song = watched.LoadingMusic.Result;
                double offset = (song.measuredOffsetMs + (double)SettingManager.EnsureInstance().Settings.play.audioOffsetMs) / 1000;
                watched.Music = new WatchMusic(watched.Scene.music, song, offset);
            }
            watched.Music.Follow(clock.Time, clock.Rate, watched.Scene.MusicFade);
        }

        // ---------------------------------------------------------------- the card

        /// <summary>The player has blocked somebody, or no longer does: whoever plays here is shown accordingly at once, in the middle of a play too.</summary>
        public void KnowPlayers() => KnowPlayers(watched != null && !watched.Done ? watched.Play.Room : cabinet?.Room);

        void KnowPlayers(Room room)
        {
            for (int seat = 0; seat < 2; seat++)
            {
                var member = room?.Members.FirstOrDefault(m => SeatOf(m) == seat);
                bool isBlocked = member != null && IsBlocked(member.UserId);
                if (isBlocked) member = new Member { Seat = member.Seat };
                if (partners[seat] != null && (member == null || !partners[seat].Is(member, seat)))
                {
                    partners[seat].Dispose();
                    partners[seat] = null;
                }
                if (member == null) continue;
                if (partners[seat] == null) { partners[seat] = new RemotePartner(member, seat); worn[seat] = -1; }
                if (!isBlocked) Source.Dress(partners[seat], room.Phase);
            }
        }

        static int SeatOf(Member member) => member.Seat == Remote.Proto.Seat._2P ? 1 : 0;

        /// <summary>The song's titles in the player's language where the game knows the song, else as the room has them.</summary>
        (string Title, string Subtitle) Titles(Song named)
        {
            Know(named);
            var info = song != null ? song.ReadDisplayInfo() : null;
            return string.IsNullOrEmpty(info?.Title) ? (named?.Title ?? "", named?.Subtitle ?? "") : (info.Title, info.Subtitle);
        }

        void Know(Song named)
        {
            string id = named == null || named.ChartId.Length == 0 ? null : named.Source + "/" + named.ChartId;
            if (id == songId && (song != null || id == null || named.ChartJson.Length == 0)) return;
            songId = id;
            song = id == null ? null : Source.Find(named);
        }

        void DrawCard()
        {
            if (watched != null && watched.ResultUntil <= GameTimeline.FrameTime) { watched.ResultUntil = double.NaN; cardIsOld = true; if (cabinet != null) KnowPlayers(cabinet.Room); }
            var picture = SongJackets.Get(song);
            if (picture != jacket) { jacket = picture; cardIsOld = true; }
            if (!cardIsOld && Texture != null && Texture.IsCreated() || !CabinetCard.IsFree) return;
            cardIsOld = false;
            var shown = watched != null && !double.IsNaN(watched.ResultUntil) ? Card(CabinetState.Result, watched.Play.Room, watched.Play.Stats)
                : watched != null && !watched.Done ? Card(CabinetState.Playing, watched.Play.Room, null)
                : cabinet == null ? Card(CabinetState.Idle, null, null)
                : Card(cabinet.State, cabinet.Room, cabinet.Stats);
            shown.Jacket = jacket = SongJackets.Get(song);
            CabinetCard.Draw(shown, Fit());
        }

        CabinetCard.Shown Card(CabinetState state, Room room, IEnumerable<SeatStats> stats)
        {
            var (title, subtitle) = Titles(room?.Song);
            var shown = new CabinetCard.Shown { State = state, Title = title, Subtitle = subtitle, Seats = new List<CabinetCard.SeatShown>() };
            if (room == null || state == CabinetState.Idle) return shown;
            foreach (var member in room.Members.OrderBy(member => member.Seat))
            {
                int seat = SeatOf(member);
                string course = title.Length > 0 ? member.Setup?.Course ?? "" : "";
                shown.Seats.Add(new CabinetCard.SeatShown
                {
                    Seat = seat, Player = partners[seat]?.Player ?? new PlayerInfo { name = RemoteText.Name(member.Nickname) }, Course = course,
                    Level = course.Length > 0 ? member.Setup.Level : 0,
                    Stats = stats?.FirstOrDefault(s => s != null && s.Seat == member.Seat)?.Stats,
                });
            }
            return shown;
        }

        // ---------------------------------------------------------------- the texture

        /// <summary>The texture at the size wanted now, on the mesh.</summary>
        RenderTexture Fit()
        {
            if (Texture != null && Texture.width == size.x && Texture.height == size.y) return Texture;
            Free();
            // The lanes' masks need the stencil.
            Texture = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32) { name = "Cabinet screen", hideFlags = HideFlags.DontSave };
            Texture.Create();
            if (target == null) return Texture;
            block ??= new MaterialPropertyBlock();
            target.GetPropertyBlock(block);
            block.SetTexture(BaseMap, Texture);
            block.SetTexture(MainTex, Texture);
            // Lit: a screen that is off is dark.
            block.SetColor(BaseColor, Color.white);
            target.SetPropertyBlock(block);
            return Texture;
        }

        void Free()
        {
            if (Texture == null) return;
            if (watched?.Scene != null) watched.Scene.view.targetTexture = null;
            Texture.Release();
            Destroy(Texture);
            Texture = null;
        }

        void Awake() => CabinetCard.Use();

        void OnDestroy()
        {
            CabinetCard.Leave();
            Drop();
            foreach (var partner in partners) partner?.Dispose();
            Free();
        }
    }
}
