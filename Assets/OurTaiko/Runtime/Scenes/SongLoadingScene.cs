using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Shown behind the parked rainbow curtain (arcade loading_song frame 55): parses the TJA with
    /// the play options applied and loads the song audio into memory, then hands both to
    /// the play scene of the mode (SceneSwitcher.SelectedPlayScene; a dan course's songs go to its
    /// own play scene), whose load opens the curtain. An online song is first downloaded and
    /// verified (fanmade.cpp prepare) with its progress on the curtain; Back cancels the download.
    /// </summary>
    public sealed class SongLoadingScene : MonoBehaviour
    {
        [Tooltip("The title and hints stay up at least this long, however fast the song loads.")]
        [Min(0)] public float minimumSeconds = 2;
        [Tooltip("How long a download error stays on the curtain before returning to the song list.")]
        [Min(0)] public float errorSeconds = 3;

        public bool IsLoaded { get; private set; }
        /// <summary>Set when an online download failed or was cancelled; the scene then returns instead of playing.</summary>
        public string Error { get; private set; }
        CancellationTokenSource downloadCancellation;
        /// <summary>A remote play's line to the room; null for any other play.</summary>
        Remote.IRemoteLink remote;
        /// <summary>The remote round came to nothing while this loads: whatever is under way is dropped and no failure is shown.</summary>
        bool GivenUp => remote != null && remote.Abandoned;
        void OnDisable() => downloadCancellation?.Cancel();

        IEnumerator Start()
        {
            var switcher = SceneSwitcher.EnsureInstance();
            if (switcher.TakeDanLoad() is DanRun dan) { yield return LoadDan(switcher, dan); yield break; }
            var request = switcher.Request;
            var song = request?.Song;
            if (song == null)
            {
                Log.Warn("Loading", "No song is selected; returning to Entry.", this);
                switcher.SwitchScene(SceneSwitcher.MenuScene);
                yield break;
            }
            string course = request.Seats[0].Course;
            if (!switcher.IsCovered)
            {
                // Entered directly (Play mode on this scene): show the parked curtain at once.
                switcher.ShowSongOnCurtain(song);
                switcher.ParkCurtain();
            }
            double started = GameTimeline.FrameTime;
            Log.Info("Loading", song.name + (string.IsNullOrEmpty(course) ? "" : " " + course) + (switcher.PracticeMode ? " (practice)" : ""));

            var online = OnlineManager.EnsureInstance();
            if (switcher.PlaysRemote) remote = request.Remote.Link;
            if (online.IsOnline(song))
            {
                yield return Download(switcher, online, song);
                if (GivenUp) { yield return LeaveLoading(switcher, 0); yield break; }
                if (Error != null)
                {
                    // A room's round goes on without this player.
                    if (switcher.PlaysMulti) Multi.MultiSession.Loaded(false, Error);
                    if (switcher.PlaysRemote) request.Remote.Link.LoadFailed(Error);
                    switcher.SetCoverStatus(Shown(Error), new Color(1, 0.35f, 0.35f));
                    double failedAt = GameTimeline.FrameTime;
                    while (GameTimeline.FrameTime - failedAt < errorSeconds || switcher.IsSwitching) yield return null;
                    switcher.SwitchScene(switcher.ReturnScene);
                    yield break;
                }
            }

            if (switcher.PlaysRemote) { yield return LoadRemote(switcher, online, request, started); yield break; }

            // GameScreen::init_tja, moved behind the curtain: the parse and Player::reset_chart's options.
            try
            {
                // A ghost battle's lanes both read the recording's block with its options.
                if (switcher.PlaysGhost)
                {
                    switcher.SetPreparedChart(song, course, GhostMode.PrepareChart(song, request.Ghost));
                    switcher.SetPreparedChart(song, request.Seats[1].Course, GhostMode.PrepareChart(song, request.Ghost), 1);
                }
                else switcher.SetPreparedChart(song, course, PlayScene.PrepareChart(song, course, request.Seats[0].Side, switcher.Lead.Index()));
                // 2P reads its own block of its own course with its own options.
                var second = request.Seats[1];
                if (switcher.Seated.Count == 2)
                    switcher.SetPreparedChart(song, second.Course, PlayScene.PrepareChart(song, second.Course, second.Side, 1), 1);
            }
            catch (Exception error) { Log.Exception("Loading", error, this); }  // The play scene parses again and shows it.
            yield return PrepareStage(switcher, online, request);
            yield return DecodeAudio(song);
            if (Error != null)
            {
                if (switcher.PlaysMulti) Multi.MultiSession.Loaded(false, Error);
                switcher.SetCoverStatus(Shown(Error), new Color(1, 0.35f, 0.35f));
                yield return new WaitForSecondsRealtime(errorSeconds);
                while (switcher.IsSwitching) yield return null;
                switcher.SwitchScene(switcher.ReturnScene);
                yield break;
            }
            IsLoaded = true;

            while (GameTimeline.FrameTime - started < minimumSeconds || switcher.IsSwitching) yield return null;
            switcher.SetCoverStatus("", Color.white);
            switcher.SwitchScene(switcher.SelectedPlayScene);
        }

        /// <summary>
        /// A remote room's play, once the song is here: the own seat's chart with its options, whose flipped notes
        /// (ランダム) only this machine knows; then, with the partner's, the other seat's if somebody plays at it. The round given
        /// up meanwhile, or Back, returns to where the song was picked. The play scene says when it is loaded:
        /// how long opening it takes is known only there (RemoteMode.Ready).
        /// </summary>
        IEnumerator LoadRemote(SceneSwitcher switcher, OnlineManager online, PlayRequest request, double started)
        {
            var song = request.Song;
            var match = request.Remote;
            var own = match.Seats[match.LocalSeat];
            TaikoChart chart = null;
            try
            {
                chart = song.ParseBlock(own.Course, own.Side);
                ChartModifiers.Apply(chart, RemoteMode.OptionsOf(own), new System.Random());
            }
            catch (Exception error) { Error = "CHART_LOAD_FAILED"; Log.Exception("Loading", error, this); }
            if (Error == null) yield return DecodeAudio(song);
            if (GivenUp) { yield return LeaveLoading(switcher, 0); yield break; }
            if (Error == null)
            {
                own.Options.Flipped.Clear();
                own.Options.Flipped.AddRange(ChartModifiers.FlippedIn(chart));
                switcher.SetPreparedChart(song, own.Course, chart);
                match.Link.Prepared(online.ChartOf(song)?.AudioHash, own.Options.Flipped);
                yield return PrepareStage(switcher, online, request);
                if (!match.IsAlone) yield return PreparePartner(switcher, song, match);
                if (GivenUp) { yield return LeaveLoading(switcher, 0); yield break; }
            }
            if (Error != null)
            {
                match.Link.LoadFailed(Error);
                switcher.SetCoverStatus(Shown(Error), new Color(1, 0.35f, 0.35f));
                yield return LeaveLoading(switcher, errorSeconds);
                yield break;
            }
            IsLoaded = true;
            while (!GivenUp && GameTimeline.FrameTime - started < minimumSeconds || switcher.IsSwitching) yield return null;
            if (GivenUp) { yield return LeaveLoading(switcher, 0); yield break; }
            switcher.SetCoverStatus("", Color.white);
            switcher.SwitchScene(switcher.SelectedPlayScene);
        }

        /// <summary>
        /// Waits for the partner's flipped notes and makes their seat's chart. Error is set when it cannot be made; Back
        /// meanwhile leaves the round, which is given up then.
        /// </summary>
        IEnumerator PreparePartner(SceneSwitcher switcher, SongDefinition song, Remote.RemoteMatch match)
        {
            while (match.Link.PartnerFlipped == null && !match.Link.Abandoned)
            {
                if (InputManager.GetKeyDown(InputKey.Back)) match.Link.Leave();
                yield return null;
            }
            if (match.Link.Abandoned) yield break;
            var partner = match.Seats[match.PartnerSeat];
            try
            {
                partner.Options.Flipped.Clear();
                partner.Options.Flipped.AddRange(match.Link.PartnerFlipped);
                var theirs = song.ParseBlock(partner.Course, partner.Side);
                ChartModifiers.Apply(theirs, partner.Options);
                switcher.SetPreparedChart(song, partner.Course, theirs, 1);
            }
            catch (Exception error) { Error = "CHART_LOAD_FAILED"; Log.Exception("Loading", error, this); }
        }

        static IEnumerator LeaveLoading(SceneSwitcher switcher, float after)
        {
            double from = GameTimeline.FrameTime;
            while (GameTimeline.FrameTime - from < after || switcher.IsSwitching) yield return null;
            switcher.SetCoverStatus("", Color.white);
            switcher.ReturnToMenu();
        }

        [Tooltip("The most a play waits for its backdrop's files; past it, it plays on one that is already here.")]
        [Min(0)] public float stageSeconds = 20;

        /// <summary>
        /// Chooses the play's backdrop (the chart's SCENEPRESET, then its folders') and downloads the
        /// files the game does not carry. Never an error: a backdrop that cannot be had in time is
        /// passed over, and the play scene draws one out of what is here.
        /// </summary>
        IEnumerator PrepareStage(SceneSwitcher switcher, OnlineManager online, PlayRequest request)
        {
            var song = request.Song;
            string[] presets;
            try { presets = request.ScenePresets(song.ReadDisplayInfo().ScenePreset); }
            catch (Exception error) { Log.Warn("Loading", "The chart's backdrop could not be read: " + error.Message); yield break; }
            using var cancel = new CancellationTokenSource();
            var task = StageDownloads.ResolveAsync(presets, switcher.SelectedStageMode, switcher.PlaysRemotePair ? 2 : Math.Max(1, switcher.Seated.Count), new System.Random(),
                ServerConfig.Site, cancel.Token);
            double started = GameTimeline.FrameTime;
            bool shown = false;
            while (!task.IsCompleted)
            {
                if (GivenUp || GameTimeline.FrameTime - started > stageSeconds || InputManager.GetKeyDown(InputKey.Back)) cancel.Cancel();
                long expected = StageDownloads.Expected, received = StageDownloads.Received;
                if (expected > 0)
                {
                    shown = true;
                    switcher.SetCoverStatus(L10n.Format("Menu", "loading.stageFile", $"{received * 100 / expected}% ({Size(received)}/{Size(expected)})"), Color.white);
                }
                yield return null;
            }
            if (shown) switcher.SetCoverStatus("", Color.white);
            if (task.IsCompletedSuccessfully) switcher.SetPreparedStage(song, task.Result);
            else if (!task.IsCanceled) Log.Warn("Loading", "The backdrop could not be prepared: " + task.Exception?.GetBaseException().Message);
        }

        /// <summary>Decodes the song's audio into memory for the play scene; Error is set when it cannot.</summary>
        IEnumerator DecodeAudio(SongDefinition song)
        {
            var engine = AudioEngine.EnsureInstance();
            // Without BASS the song plays silently; the chart clock does not need the audio.
            if (!engine.Available || song == null || (song.music == null && string.IsNullOrEmpty(song.audioPath))) yield break;
            byte[] encoded = null;
            try { if (string.IsNullOrEmpty(song.audioPath)) encoded = AudioAssetCatalog.Read(song.music); }
            catch (Exception error) { Error = "AUDIO_LOAD_FAILED"; Log.Exception("Loading", error); }
            if (Error != null) yield break;
            string path = song.audioPath;
            song.measuredOffsetMs = 0;
            // TextAsset.text is the main thread's; the measurement reads the copy.
            string chartText = SettingManager.EnsureInstance().Settings.play.autoOffset && song.chart != null ? song.chart.text : null;
            // A cancelled scene still releases a completed native decode.
            using (var decode = new BackgroundAudioDecode(() => encoded ?? System.IO.File.ReadAllBytes(path), engine, true, onsets: chartText != null))
            {
                while (!decode.IsDone && !GivenUp) yield return null;
                if (GivenUp) yield break;
                if (decode.Succeeded)
                {
                    var audio = decode.Take();
                    RecordLevel(song, audio.Level);
                    song.SetPreparedAudio(audio);
                    if (chartText != null) yield return MeasureOffset(song, audio.Onsets, chartText);
                }
                else { Error = "AUDIO_DECODE_FAILED"; Log.Exception("Loading", decode.Error); }
            }
        }

        /// <summary>
        /// Measures the song's offset correction (song.measuredOffsetMs) from the audio's onsets, with
        /// AutoOffset off the main thread; a chart it cannot read keeps its own OFFSET.
        /// </summary>
        IEnumerator MeasureOffset(SongDefinition song, Offset.OnsetEnvelope onsets, string chartText)
        {
            var task = Task.Run(() => AutoOffset.Measure(onsets, chartText));
            while (!task.IsCompleted && !GivenUp) yield return null;
            if (GivenUp) yield break;
            if (!task.IsCompletedSuccessfully)
            {
                Log.Warn("AutoOffset", song.name + ": not measured: " + task.Exception?.GetBaseException().Message);
                yield break;
            }
            song.measuredOffsetMs = AutoOffset.Correction(task.Result);
            if (task.Result != null) Log.Info("AutoOffset", song.name + ": " + task.Result + (song.measuredOffsetMs != 0 ? " (applied)" : ""));
        }

        /// <summary>
        /// Stores a server song's measured level by its audio's hash.
        /// A server song's preview plays at its full audio's level from now on (AudioLevelStore).
        /// </summary>
        static void RecordLevel(SongDefinition song, AudioLevel level)
        {
            var online = OnlineManager.Instance;
            var chart = online?.ChartOf(song);
            if (chart == null) return;
            try { online.Client.AudioLevels.Save(chart.AudioHash, level); }
            catch (SQLite.SQLiteException error) { Log.Warn("Loading", "Audio level not stored: " + error.Message); }
        }

        /// <summary>
        /// 段位道場 (under its own loading cover): every song of the course, in order: a server's song is downloaded first, then
        /// each chart is parsed with the play options and its audio decoded. Any failure returns to
        /// the course select with the reason on the curtain.
        /// </summary>
        IEnumerator LoadDan(SceneSwitcher switcher, DanRun dan)
        {
            if (!switcher.IsCovered) switcher.ParkDanCover();
            double started = GameTimeline.FrameTime;
            var online = OnlineManager.EnsureInstance();
            for (int i = 0; i < dan.Count && Error == null; i++)
            {
                var song = dan.Song(i);
                bool repeat = System.Array.IndexOf(Songs(dan), song) < i;
                if (online.IsOnline(song) && !repeat) yield return Download(switcher, online, song, false, backdrop: false);
                if (Error != null) break;
                try { dan.Charts[i] = PlayScene.PrepareChart(dan.Resolved(i)); }
                catch (Exception error) { Error = "CHART_LOAD_FAILED"; Log.Exception("Loading", error, this); break; }
                // Each entry keeps its own decoded audio, so a song played twice starts at once both times.
                yield return DecodeAudio(song);
                dan.Audio[i] = (NativeAudioSample)song.TakePreparedAudio();
            }
            if (Error != null)
            {
                dan.Release();
                switcher.SetCoverStatus(Shown(Error), new Color(1, 0.35f, 0.35f));
                double failedAt = GameTimeline.FrameTime;
                while (GameTimeline.FrameTime - failedAt < errorSeconds || switcher.IsSwitching) yield return null;
                switcher.SwitchScene(SceneSwitcher.DanSelectScene);
                yield break;
            }
            IsLoaded = true;
            while (GameTimeline.FrameTime - started < minimumSeconds || switcher.IsSwitching) yield return null;
            switcher.SetCoverStatus("", Color.white);
            switcher.SwitchScene(SceneSwitcher.DanPlayScene);
        }

        static SongDefinition[] Songs(DanRun dan)
        {
            var songs = new SongDefinition[dan.Count];
            for (int i = 0; i < songs.Length; i++) songs[i] = dan.Song(i);
            return songs;
        }

        /// <summary>
        /// Downloads and verifies a server's song with its progress on the cover, then points the
        /// song at the files that came. Error is set when it fails or Back cancels it.
        /// </summary>
        /// <param name="titleSong">The curtain shows the downloaded song's title (a course keeps its own).</param>
        /// <param name="backdrop">
        /// Whether its BGMOVIE and BGIMAGE may be fetched, each as its setting says: a 段位 course
        /// shows neither.
        /// </param>
        IEnumerator Download(SceneSwitcher switcher, OnlineManager online, SongDefinition song, bool titleSong = true, bool backdrop = true)
        {
            var cancel = downloadCancellation = new CancellationTokenSource();
            DownloadProgress latest = null;
            var display = SettingManager.EnsureInstance().Settings.display;
            var task = online.Client.PrepareAsync(online.ChartOf(song), cancel.Token, progress => Volatile.Write(ref latest, progress),
                backdrop && display.backgroundMovie, display.lyrics, backdrop && display.backgroundImage);
            while (!task.IsCompleted)
            {
                // The parked curtain blocks scene input, so Back is read directly.
                if (GivenUp || InputManager.GetKeyDown(InputKey.Back)) cancel.Cancel();
                var progress = Volatile.Read(ref latest);
                if (progress != null) switcher.SetCoverStatus(Describe(progress), Color.white);
                yield return null;
            }
            downloadCancellation = null;
            cancel.Dispose();
            if (GivenUp) yield break;
            if (!task.IsCompletedSuccessfully)
            {
                var error = task.Exception?.GetBaseException();
                Log.Warn("Loading", "Online chart download failed: " + error?.Message);
                Error = error is OnlineException ? error.Message : "DOWNLOAD_FAILED";
                yield break;
            }
            var (text, audio, chart) = task.Result;
            switcher.SetCoverStatus(L10n.Get("Menu", "loading.audio"), Color.white);
            online.SetPrepared(song, chart, text, null);
            song.audioPath = audio;
            song.moviePath = chart.MoviePath;
            song.backgroundImagePath = chart.BackgroundImagePath;
            song.lyrics = chart.Lyrics == null ? System.Array.Empty<LyricSource>() : new[] { chart.Lyrics };
            if (titleSong) switcher.ShowSongOnCurtain(song);
            switcher.SetCoverStatus("", Color.white);
        }

        /// <summary>The download card's lines (chart / audio, and the movie when one is fetched) as one status text.</summary>
        public static string Describe(DownloadProgress progress)
        {
            if (progress.Step == DownloadProgress.Stage.Checking) return L10n.Get("Menu", "loading.checking");
            if (progress.Step == DownloadProgress.Stage.Preparing || progress.Step == DownloadProgress.Stage.Ready) return L10n.Get("Menu", "loading.preparing");
            string text = L10n.Format("Menu", "loading.chartFile", Describe(progress.Chart)) + "　" + L10n.Format("Menu", "loading.audioFile", Describe(progress.Audio));
            return progress.Movie == null ? text : text + "　" + L10n.Format("Menu", "loading.movieFile", Describe(progress.Movie));
        }

        static string Describe(FileProgress file)
        {
            switch (file.Status)
            {
                case FileProgress.State.Waiting: return L10n.Get("Menu", "loading.waiting");
                case FileProgress.State.Verifying: return L10n.Get("Menu", "loading.verifying");
                case FileProgress.State.Cached: return L10n.Get("Menu", "loading.cached");
                case FileProgress.State.Complete: return L10n.Get("Menu", "loading.complete");
                default:
                    return file.Total > 0
                        ? $"{file.Received * 100 / file.Total}% ({Size(file.Received)}/{Size(file.Total)})"
                        : Size(file.Received);
            }
        }

        /// <summary>
        /// The curtain's text for Error: this scene's own codes in the selected language; a server's
        /// error passes through as it came.
        /// </summary>
        static string Shown(string error)
        {
            switch (error)
            {
                case "DOWNLOAD_FAILED": return L10n.Get("Menu", "loading.downloadFailed");
                case "AUDIO_LOAD_FAILED": return L10n.Get("Menu", "loading.audioLoadFailed");
                case "AUDIO_DECODE_FAILED": return L10n.Get("Menu", "loading.audioDecodeFailed");
                case "CHART_LOAD_FAILED": return L10n.Get("Menu", "loading.chartLoadFailed");
                default: return error;
            }
        }

        static string Size(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1048576.0:0.0} MB" : $"{bytes / 1024.0:0} KB";
    }
}
