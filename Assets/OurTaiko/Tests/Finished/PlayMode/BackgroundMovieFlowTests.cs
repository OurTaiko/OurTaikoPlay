using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The background movie decoded by the vendored FFmpeg player (FFmpegMoviePlayer) in the real play scenes: an 8 s
    /// 320×180 30 fps H.264 test pattern (Fixtures/Movie~, kept out of the asset import).
    /// </summary>
    public sealed class BackgroundMovieFlowTests
    {
        static string Fixture(string name) => Path.GetFullPath("Assets/OurTaiko/Tests/Fixtures/Movie~/" + name);
        const string Chart = "TITLE:Movie\nBPM:120\nMOVIEOFFSET:1\nCOURSE:Oni\nLEVEL:1\n#START\n0010,\n0010,\n0010,\n0010,\n0010,\n0010,\n0010,\n0010,\n#END";

        [UnityTest]
        public IEnumerator MovieStartsAtMovieOffsetAndFollowsTheSongClock()
        {
            PlayScene play = null; BackgroundMovieView movie = null;
            yield return Play(Fixture("testsrc.mp4"), false, false, (p, m) => { play = p; movie = m; });
            try
            {
                Assert.That(movie.HasMovie, Is.True);
                Assert.That(movie.stageArt.Select(g => g.name), Is.EquivalentTo(new[] { "Backdrop", "Dancers", "StageUpper", "StageLower", "StageRenda", "StageFooter", "StageCrowd" }));
                Assert.That(movie.stageArt.All(g => g.alpha == 0), Is.True, "the stage art is hidden");
                Assert.That(movie.laneBackgrounds.All(g => Mathf.Approximately(g.alpha, .4f)), Is.True);
                Assert.That(movie.blackout.enabled, Is.True);
                // Before MOVIEOFFSET: black, the first frame waiting.
                yield return Wait(() => movie.player.IsPrepared);
                Assert.That(play.SongTime, Is.LessThan(1));
                Assert.That(movie.IsShowing, Is.False);
                yield return Wait(() => play.SongTime >= 2);
                Assert.That(movie.IsShowing, Is.True);
                Assert.That(movie.screen.texture, Is.Not.Null);
                Assert.That(movie.screen.rectTransform.sizeDelta, Is.EqualTo(new Vector2(1920, 1080)));
                // Give the rate correction a second to pull in the start.
                yield return Wait(() => play.SongTime >= 3);
                Assert.That(movie.player.IsPlaying, Is.True);
                AssertMovieInSync(play, movie);
                TestCapture.Capture("BackgroundMovie.png");
                // Pausing the song pauses the movie where it is.
                play.TogglePause();
                yield return Wait(() => !movie.player.IsPlaying, "The movie played on under the pause.");
                Assert.That(movie.player.IsPlaying, Is.False);
                double paused = movie.player.Position;
                yield return new WaitForSecondsRealtime(.3f);
                Assert.That(movie.player.Position, Is.EqualTo(paused).Within(1e-6));
                play.Resume();
                yield return Wait(() => !play.IsPaused);
                double resumedAt = play.SongTime;
                yield return Wait(() => play.SongTime >= resumedAt + SongClock.SyncSeconds + MovieSync.CatchUpSeconds);
                AssertMovieInSync(play, movie);
                // After its 8 s: the last frame stays.
                yield return Wait(() => play.SongTime >= 9.5 || play.IsFinished);
                Assert.That(movie.player.IsEnded, Is.True);
                Assert.That(movie.IsShowing, Is.True);
            }
            finally { Cleanup(); }
        }

        [UnityTest]
        public IEnumerator PracticeMovesTheMovieWithTheMeasure()
        {
            PlayScene play = null; BackgroundMovieView movie = null;
            yield return Play(Fixture("testsrc.mp4"), true, false, (p, m) => { play = p; movie = m; });
            try
            {
                Assert.That(play.IsPractice, Is.True);
                Assert.That(play.movie, Is.SameAs(movie));
                Assert.That(movie.HasMovie, Is.True);
                yield return Wait(() => play.Practice?.Progress != null && play.IsPaused && movie.player.IsPrepared);
                // Measure 3 starts at 4 s (BPM 120): 3 s into the movie, followed while paused.
                play.Practice.MoveMeasure(1); play.Practice.MoveMeasure(1);
                yield return Wait(() => !movie.player.IsSeeking && System.Math.Abs(movie.player.Position - (play.SongTime - 1)) < .05);
                Assert.That(movie.player.IsPlaying, Is.False);
                Assert.That(movie.IsShowing, Is.True);
                // The speed is kept at 1: practice plays from just before the measure.
                play.Practice.StartAttempt();
                yield return Wait(() => !play.IsPaused);
                // As after a resume above: the clock's sync, then the rate correction's catch-up.
                double startedAt = play.SongTime;
                yield return Wait(() => play.SongTime >= startedAt + SongClock.SyncSeconds + MovieSync.CatchUpSeconds, "The practice attempt did not play on.");
                Assert.That(movie.player.IsPlaying, Is.True);
                Assert.That(movie.player.Position, Is.EqualTo(play.SongTime - 1).Within(.06));
                TestCapture.Capture("BackgroundMoviePractice.png");
            }
            finally { Cleanup(); }
        }

        [UnityTest]
        public IEnumerator SettingOffAndBrokenFilesKeepTheStageArt()
        {
            BackgroundMovieView movie = null;
            yield return Play(Fixture("testsrc.mp4"), false, false, (_, m) => movie = m, new GameSettings { display = new DisplaySettings { backgroundMovie = false } });
            try { Assert.That(movie.HasMovie, Is.False); Assert.That(movie.stageArt.All(g => g.alpha == 1), Is.True); }
            finally { Cleanup(); }
            yield return null;

            LogAssert.ignoreFailingMessages = true;
            try
            {
                yield return Play(Fixture("broken.mp4"), false, false, (_, m) => movie = m);
                yield return Wait(() => !movie.HasMovie);
                Assert.That(movie.stageArt.All(g => g.alpha == 1), Is.True);
                Assert.That(movie.laneBackgrounds.All(g => g.alpha == 1), Is.True);
                Assert.That(movie.blackout.enabled, Is.False);
            }
            finally { Cleanup(); LogAssert.ignoreFailingMessages = false; }
        }

        /// <summary>
        /// #LANE_ALPHA over a movie: the chart's opacity times the movie's (40%), not one overwriting
        /// the other.
        /// </summary>
        [UnityTest]
        public IEnumerator TheChartsLaneAlphaMultipliesTheMovies()
        {
            PlayScene play = null; BackgroundMovieView movie = null;
            yield return Play(Fixture("testsrc.mp4"), false, false, (p, m) => { play = p; movie = m; },
                chart: Chart.Replace("#START\n", "#START\n#LANE_ALPHA 50\n"));
            try
            {
                Assert.That(movie.HasMovie, Is.True);
                yield return Wait(() => play.SongTime >= 0.5);
                Assert.That(movie.laneBackgrounds.All(g => Mathf.Approximately(g.alpha, .2f)), Is.True);
            }
            finally { Cleanup(); }
        }

        /// <summary>
        /// The offsets move the chart against the music; the movie is timed on the music and stays
        /// with it.
        /// </summary>
        [UnityTest]
        public IEnumerator ThePlayersAudioOffsetDoesNotMoveTheMovie()
        {
            PlayScene play = null; BackgroundMovieView movie = null;
            yield return Play(Fixture("testsrc.mp4"), false, false, (p, m) => { play = p; movie = m; },
                new GameSettings { play = new PlaySettings { audioOffsetMs = 300 } });
            try
            {
                yield return Wait(() => play.SongTime >= 3.3);
                Assert.That(movie.player.IsPlaying, Is.True);
                AssertMovieInSync(play, movie);
            }
            finally { Cleanup(); }
        }

        /// <summary>A Sent clock reads the music a latency before it is heard; the movie is with the music heard.</summary>
        [UnityTest]
        public IEnumerator TheMovieIsWithTheHeardMusicOnASentClock()
        {
            PlayScene play = null; BackgroundMovieView movie = null;
            var engine = AudioEngine.EnsureInstance();
            double latency = engine.OutputLatency;
            yield return Play(Fixture("testsrc.mp4"), false, false, (p, m) => { play = p; movie = m; },
                new GameSettings { audio = new AudioOptions { clock = AudioClock.Sent } });
            try
            {
                engine = AudioEngine.EnsureInstance();
                latency = engine.OutputLatency;
                engine.OutputLatency = .2;
                yield return Wait(() => play.SongTime >= 4.5);
                Assert.That(movie.player.IsPlaying, Is.True);
                AssertMovieInSync(play, movie, .2);
            }
            finally { engine.OutputLatency = latency; Cleanup(); }
        }

        static SongDefinition song;

        static IEnumerator Play(string moviePath, bool practice, bool twoPlayers, Action<PlayScene, BackgroundMovieView> started, GameSettings settings = null, string chart = null)
        {
            SettingManager.EnsureInstance().UseUnsaved(settings ?? new GameSettings());
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(chart ?? Chart);
            song.music = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            song.moviePath = moviePath;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene); yield return null;
            var switcher = SceneSwitcher.Instance;
            switcher.PracticeMode = practice;
            if (twoPlayers) switcher.SetSeats(Side.P1, Side.P2); else switcher.SetSeats(Side.P1);
            yield return TestPlay.Open(song, new SeatPlay("Oni", true), new SeatPlay(twoPlayers ? "Oni" : null, true));
            yield return Wait(() => !switcher.IsInputBlocked && SceneManager.GetActiveScene().name == switcher.SelectedPlayScene);
            var play = Object.FindAnyObjectByType<PlayScene>();
            yield return Wait(() => play.Session != null);
            started(play, play.movie != null ? play.movie : Object.FindAnyObjectByType<BackgroundMovieView>());
        }

        static void Cleanup()
        {
            var play = Object.FindAnyObjectByType<PlayScene>();
            if (play != null) Object.Destroy(play.gameObject);
            if (SceneSwitcher.Instance != null)
            {
                SceneSwitcher.Instance.SetSeats(Side.P1); SceneSwitcher.Instance.PracticeMode = false;
                Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
            if (song != null) { Object.Destroy(song.chart); Object.Destroy(song); song = null; }
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
        }

        static void AssertMovieInSync(PlayScene play, BackgroundMovieView movie, double heardLag = 0)
        {
            double liveSongTime = play.SongTime + (GameTimeline.AudioNow - GameTimeline.AudioFrameTime);
            Assert.That(movie.player.Position, Is.EqualTo(liveSongTime - heardLag - 1).Within(.06));
        }

        static IEnumerator Wait(Func<bool> condition, string message = "Timed out waiting on the play with a background movie.") =>
            Waits.Until(condition, message);
    }
}
