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
    /// The chart backdrop (ChartBackdropView) in the real play scenes: its background movie decoded
    /// by the vendored FFmpeg player (FFmpegMoviePlayer): an 8 s
    /// 320×180 30 fps H.264 test pattern (Fixtures/Movie~, kept out of the asset import).
    /// </summary>
    public sealed class BackgroundMovieFlowTests
    {
        static string Fixture(string name) => Path.GetFullPath("Assets/OurTaiko/Tests/Fixtures/Movie~/" + name);
        const string Chart = "TITLE:Movie\nBPM:120\nMOVIEOFFSET:1\nCOURSE:Oni\nLEVEL:1\n#START\n0010,\n0010,\n0010,\n0010,\n0010,\n0010,\n0010,\n0010,\n#END";

        [UnityTest]
        public IEnumerator MovieStartsAtMovieOffsetAndFollowsTheSongClock()
        {
            PlayScene play = null; ChartBackdropView movie = null;
            yield return Play(Fixture("testsrc.mp4"), (p, m) => { play = p; movie = m; });
            try
            {
                Assert.That(movie.ShowsMovie, Is.True);
                Assert.That(movie.Shown, Is.EqualTo(ChartBackdrop.Movie));
                Assert.That(movie.stageArt.All(g => g.alpha == 0), Is.True, "the stage art is hidden");
                Assert.That(movie.blackout.enabled, Is.True);
                // Before MOVIEOFFSET: black, the first frame waiting.
                yield return Wait(() => movie.player.IsPrepared);
                Assert.That(play.SongTime, Is.LessThan(1));
                Assert.That(movie.IsShowing, Is.False);
                yield return Wait(() => play.SongTime >= 2);
                Assert.That(movie.IsShowing, Is.True);
                Assert.That(movie.screen.texture, Is.Not.Null);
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
            }
            finally { Cleanup(); }
        }

        [UnityTest]
        public IEnumerator ABrokenFileKeepsTheStageArt()
        {
            ChartBackdropView movie = null;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                yield return Play(Fixture("broken.mp4"), (_, m) => movie = m);
                yield return Wait(() => !movie.ShowsMovie);
                Assert.That(movie.stageArt.All(g => g.alpha == 1), Is.True);
                Assert.That(movie.laneBackgrounds.All(g => g.alpha == 1), Is.True);
                Assert.That(movie.blackout.enabled, Is.False);
            }
            finally { Cleanup(); LogAssert.ignoreFailingMessages = false; }
        }

        static SongDefinition song;

        static IEnumerator Play(string moviePath, Action<PlayScene, ChartBackdropView> started)
        {
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Chart);
            song.music = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            song.moviePath = moviePath;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene); yield return null;
            var switcher = SceneSwitcher.Instance;
            switcher.PracticeMode = false;
            switcher.SetSeats(Side.P1);
            yield return TestPlay.Open(song, new SeatPlay("Oni", true), new SeatPlay(null, true));
            yield return Wait(() => !switcher.IsInputBlocked && SceneManager.GetActiveScene().name == switcher.SelectedPlayScene);
            var play = Object.FindAnyObjectByType<PlayScene>();
            yield return Wait(() => play.Session != null);
            started(play, play.backdrop != null ? play.backdrop : Object.FindAnyObjectByType<ChartBackdropView>());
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

        static void AssertMovieInSync(PlayScene play, ChartBackdropView movie)
        {
            double liveSongTime = play.SongTime + (GameTimeline.AudioNow - GameTimeline.AudioFrameTime);
            Assert.That(movie.player.Position, Is.EqualTo(liveSongTime - 1).Within(.06));
        }

        static IEnumerator Wait(Func<bool> condition, string message = "Timed out waiting on the play with a background movie.") =>
            Waits.Until(condition, message);
    }
}
