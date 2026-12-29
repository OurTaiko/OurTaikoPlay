using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Remote;
using OurTaiko.World;
using OurTaiko.World.Proto;
using OurTaiko.World.Trial;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The screens of a hall's cabinets against made-up plays (WatchTrial): two draw their lanes at once, the one watched closely is
    /// heard, a seat that is cut off waits in the dark, the play ends in its result, and nothing of it stays.
    /// </summary>
    public sealed class CabinetScreenFlowTests
    {
        const string Tja = "TITLE:Watched\nSUBTITLE:--from the hall\nBPM:240\nOFFSET:0\nCOURSE:Oni\nLEVEL:7\nBALLOON:5\n#START\n0,\n1020,\n3111,\n5000000850000008,\n#GOGOSTART\n1212,\n7000000000080000,\n"
            + "#GOGOEND\n1121,\n1212,\n1121,\n1212,\n1000,\n#END\n";

        SongDefinition song;
        WatchTrial trial;
        GameSettings saved;

        [SetUp]
        public void SetUp()
        {
            saved = SettingManager.EnsureInstance().Settings.Clone();
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Tja);
            song.course = "Oni";
            song.audioPath = Path.Combine(Application.dataPath, "OurTaiko/Tests/Shared/Songs~/TEST PULSE.ogg");
            StageLibrary.UseFolder(Path.Combine(Application.temporaryCachePath, "watch-stage-none"));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (trial != null) Object.Destroy(trial.gameObject);
            yield return null;
            SettingManager.EnsureInstance().UseUnsaved(saved);
            Object.Destroy(song.chart); Object.Destroy(song);
            StageLibrary.Forget();
        }

        /// <summary>The song goes on for some seconds more.</summary>
        void Lengthen(int seconds)
        {
            Object.Destroy(song.chart);
            song.chart = new TextAsset(Tja.Replace("#END", string.Concat(Enumerable.Repeat("1121,\n", seconds)) + "#END"));
        }

        static void Capture(CabinetScreen screen, string name)
        {
            if (!TestCapture.Enabled) return;
            var active = RenderTexture.active;
            RenderTexture.active = screen.Texture;
            var picture = new Texture2D(screen.Texture.width, screen.Texture.height, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, picture.width, picture.height), 0, 0);
            RenderTexture.active = active;
            Directory.CreateDirectory("TestResults");
            File.WriteAllBytes("TestResults/" + name, picture.EncodeToPNG());
            Object.Destroy(picture);
        }

        static WatchScene[] Scenes => Object.FindObjectsByType<WatchScene>();
        static string Said(WatchScene scene) => string.Join("|", scene.GetComponentsInChildren<TMP_Text>().Where(text => text.transform.parent.name == "LaneDark").Select(text => text.text));

        [UnityTest]
        public IEnumerator TwoCabinetsShowTheirPlaysToTheEndAndLetGoOfThem()
        {
            SceneManager.SetActiveScene(SceneManager.CreateScene("Watch"));
            // 2P is back at 9 s. Where a frame takes seconds that is seen some frames late, and the play is to be going on then.
            Lengthen(15);
            int streams = AudioBus.LiveNativeStreams;
            trial = WatchTrial.Open(song);
            var idle = trial.Card(3, CabinetState.Idle, 0).Screen;
            var alone = trial.Play(1, new RemoteTrialOptions { seed = 3 }, null);
            var two = trial.Play(2, new RemoteTrialOptions { seed = 1 }, new RemoteTrialOptions { seed = 4, stallAt = 3, stallSeconds = 6 });
            int strikes = 0;
            two.Screen.Struck += (seat, strike) =>
            {
                if (seat == 1) { strikes++; return; }
                // 1P never waits, so its strikes are shown at the view's time: a frame late at most, however long the frame.
                // 2P's are shown at the seat's own time, which stands still while its strikes are on their way.
                Assert.That(strike.Ms / 1000, Is.EqualTo(two.Screen.ViewTime).Within(0.3 + Time.unscaledDeltaTime));
            };
            yield return null;
            yield return null;
            Assert.That(alone.Screen.IsLive, Is.False, "The card stays until the play can be shown.");
            Capture(alone.Screen, "WatchCard.png");
            Capture(idle, "WatchIdle.png");

            // Compared as they begin: once 2P is cut off its cabinet's view waits for it, and a long frame may step over
            // all there is between the first notes and that.
            yield return Waits.Until(() => alone.Screen.IsLive && two.Screen.IsLive, "The plays did not begin.", 30);
            Assert.That(alone.Screen.ViewTime, Is.EqualTo(two.Screen.ViewTime).Within(0.05));
            yield return Waits.Until(() => alone.Screen.ViewTime > 2.2 && two.Screen.ViewTime > 2.2, "The views stopped before 2P was cut off.", 30);
            Assert.That(Scenes, Has.Length.EqualTo(2));
            Capture(alone.Screen, "WatchAlone.png");
            Capture(two.Screen, "WatchTwo.png");

            // Watched closely: the music goes with the view.
            trial.Watch(two);
            // 2P is said to be cut off from when the view goes on without it until it is back. Looked for from here on, before it
            // can be, and read in the frame it is seen in: where frames are long there are few in that time.
            string said = "";
            yield return Waits.Until(() => (said = Scenes.Where(scene => scene.Hearing == WatchHearing.Focus).Select(Said).FirstOrDefault() ?? "").Length > 0, "2P was not said to be cut off.", 30);
            Assert.That(said, Is.EqualTo(L10n.Get("Play", "remote.reconnecting")));
            yield return Waits.Until(() => two.Screen.ViewTime > 3.6, "The view did not go on without 2P.", 20);
            var closely = Scenes.Single(scene => scene.Hearing == WatchHearing.Focus);
            if (AudioEngine.EnsureInstance().Available)
            {
                yield return Waits.Until(() => closely.music.IsAudioPlaying(), "No music.", 10);
                // Not asked of one frame: the music takes up a change of the view's speed a moment after it (WatchMusic), and is
                // off by what a frame is long until then. It is to stay with the view for a second. The view's time is that of the
                // frame's beginning and the music plays on through the frame, so they may be apart by its length as well.
                double with = double.NaN, off = 0;
                yield return Waits.Until(() =>
                {
                    off = closely.music.IsAudioPlaying() ? closely.music.AudioPosition() - two.Screen.ViewTime : double.NaN;
                    if (!(System.Math.Abs(off) <= 0.3 + Time.unscaledDeltaTime)) with = double.NaN;
                    else if (double.IsNaN(with)) with = Time.realtimeSinceStartupAsDouble;
                    return Time.realtimeSinceStartupAsDouble - with >= 1;
                }, () => "The music does not stay with the view: it is " + off.ToString("0.000") + " s ahead of " + two.Screen.ViewTime.ToString("0.000") + " after a frame of " + Time.unscaledDeltaTime.ToString("0.000") + " s.", 10);
            }
            Capture(two.Screen, "WatchStalled.png");
            yield return Waits.Until(() => Said(closely).Length == 0, "2P did not come back.", 20);
            double back = two.Screen.ViewTime;
            yield return Waits.Until(() => two.Screen.ViewTime > back + 0.1,
                () => "The view stopped once 2P was back: it was at " + back.ToString("0.000") + " and is at " + two.Screen.ViewTime.ToString("0.000") + " after a frame of " + Time.unscaledDeltaTime.ToString("0.000") + " s.", 5);
            Capture(two.Screen, "WatchBack.png");

            trial.Watch(null);
            // For a picture of the ending. A frame longer than the ending steps over it, and the view has no time once it is over.
            double ending = SongEnd.Of(song.ParseBlock("Oni", "single")) + 1;
            yield return Waits.Until(() => !two.Screen.IsLive || two.Screen.ViewTime > ending, "The play did not end.", 30);
            Assert.That(two.Feed.Play.Ended, "The play was let go of before its end.");
            // Not asked as the view begins: on a slow machine it begins past the first notes, and what it began past is not struck.
            Assert.That(strikes, Is.GreaterThan(0), "No strike of 2P was passed on.");
            Capture(two.Screen, "WatchEnding.png");
            yield return Waits.Until(() => !two.Screen.IsLive && !alone.Screen.IsLive, "The endings did not end.", 30);
            yield return null;
            Capture(two.Screen, "WatchResult.png");
            Assert.That(Scenes, Is.Empty);
            Assert.That(double.IsNaN(two.Screen.ViewTime));

            two.Screen.Stop();
            alone.Screen.Stop();
            yield return null;
            yield return null;
            Assert.That(AudioBus.LiveNativeStreams, Is.EqualTo(streams), "Every sound of the plays is let go of.");
        }

        [UnityTest]
        public IEnumerator APlayThatIsWalkedAwayFromIsLetGoOfAtOnce()
        {
            SceneManager.SetActiveScene(SceneManager.CreateScene("Walk"));
            // Long enough for a slow machine to come to the music within the song.
            Lengthen(29);
            trial = WatchTrial.Open(song);
            // They come in the middle of the song.
            var table = trial.Play(1, new RemoteTrialOptions { seed = 3 }, new RemoteTrialOptions { seed = 5 }, leadSeconds: -4);
            yield return Waits.Until(() => table.Screen.IsLive, "The play was not shown.", 20);
            Assert.That(table.Screen.ViewTime, Is.GreaterThan(2.5));
            table.Screen.Stop();
            yield return null;
            Assert.That(Scenes, Is.Empty);
            Assert.That(table.Screen.IsLive, Is.False);
            // The same play again, a few steps on.
            table.Screen.Watch(table.Feed.Play, new Vector2Int(1280, 720), 30);
            yield return Waits.Until(() => table.Screen.IsLive, "The play was not shown again.", 20);

            if (!AudioEngine.EnsureInstance().Available) yield break;
            // Closely this time, with its music.
            int streams = AudioBus.LiveNativeStreams;
            trial.Watch(table);
            yield return Waits.Until(() => Scenes.Single().music.IsAudioPlaying(), "No music.", 10);
            table.Screen.Stop();
            yield return null;
            yield return null;
            Assert.That(AudioBus.LiveNativeStreams, Is.LessThanOrEqualTo(streams), "The song is let go of.");
        }
    }
}
