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
        string stageFolder;

        [SetUp]
        public void SetUp()
        {
            saved = SettingManager.EnsureInstance().Settings.Clone();
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Tja);
            song.course = "Oni";
            song.audioPath = Path.Combine(Application.dataPath, "OurTaiko/Tests/Shared/Songs~/TEST PULSE.ogg");
            stageFolder = Path.Combine(Application.temporaryCachePath, "watch-stage-" + System.Guid.NewGuid().ToString("N"));
            StageLibrary.UseFolder(stageFolder);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (trial != null) Object.Destroy(trial.gameObject);
            yield return null;
            SettingManager.EnsureInstance().UseUnsaved(saved);
            Object.Destroy(song.chart); Object.Destroy(song);
            StageLibrary.Forget();
            if (Directory.Exists(stageFolder)) Directory.Delete(stageFolder, true);
        }

        /// <summary>A backdrop of the player's own, WATCHED, whose header and scene are files outside the game.</summary>
        void PutStage()
        {
            foreach (string part in new[] { StageCatalog.HeaderFolder, StageCatalog.SceneFolder })
            {
                Directory.CreateDirectory(Path.Combine(stageFolder, part));
                File.Copy(Path.Combine(Application.dataPath, "OurTaiko/Resources/Stage", part, "tutorial.otanim"), Path.Combine(stageFolder, part, "watched.otanim"));
            }
            File.WriteAllText(Path.Combine(stageFolder, StageLibrary.CatalogFile), @"{ ""version"": 1,
                ""presets"": { ""WATCHED"": { ""header"": ""watched"", ""scene"": ""watched"", ""clear"": ""-"" } },
                ""sets"": { ""header"": { ""watched"": { ""random"": false } }, ""scene"": { ""watched"": { ""random"": false } } } }");
        }

        /// <summary>The stage a watched play is drawn on; it is drawn with its files there, and on no other picture.</summary>
        static StageView StageOf(WatchScene scene)
        {
            var stage = scene.GetComponentInChildren<StageView>();
            Assert.That(stage, Is.Not.Null, "A watched play has the stage of a play (WatchSceneAsset keeps it).");
            Assert.That(stage.headers.Select(header => header.Layers.Count > 0 && header.Layers[0].asset.texture != null), Has.All.True, "Every header is drawn.");
            Assert.That(scene.GetComponentsInChildren<UnityEngine.UI.Image>(true).Select(image => image.sprite), Has.None.SameAs(RemoteArt.Load().background));
            return stage;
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
            int streams = AudioBus.LiveNativeStreams;
            PutStage();
            Object.Destroy(song.chart);
            song.chart = new TextAsset("SCENEPRESET:watched\n" + Tja);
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

            yield return Waits.Until(() => alone.Screen.ViewTime > 2.2 && two.Screen.ViewTime > 2.2, "The plays did not begin.", 30);
            Assert.That(Scenes, Has.Length.EqualTo(2));
            Assert.That(alone.Screen.ViewTime, Is.EqualTo(two.Screen.ViewTime).Within(0.05));
            Assert.That((two.Screen.Texture.width, two.Screen.Texture.height), Is.EqualTo((1280, 720)));
            // Each on the backdrop its players have: the chart's preset, whole for one and the headers for two.
            var stages = Scenes.Select(StageOf).OrderBy(stage => stage.headers.Length).ToArray();
            Assert.That(stages.Select(stage => (stage.mode, stage.headers.Length, stage.Choice.Preset, stage.Choice.Header, stage.Choice.Scene)),
                Is.EqualTo(new[] { (StageMode.Single, 1, "WATCHED", "watched", "watched"), (StageMode.Double, 2, "WATCHED", "watched", null) }));
            Assert.That(StageLibrary.LoadedOutsideFiles, Is.EqualTo(2));
            Capture(alone.Screen, "WatchAlone.png");
            Capture(two.Screen, "WatchTwo.png");

            // Watched closely: larger, and the music goes with the view.
            trial.Watch(two);
            // 2P is said to be cut off from when the view goes on without it until it is back. Looked for from here on, before it
            // can be, and read in the frame it is seen in: where frames are long there are few in that time.
            string said = "";
            yield return Waits.Until(() => (said = Scenes.Where(scene => scene.Hearing == WatchHearing.Focus).Select(Said).FirstOrDefault() ?? "").Length > 0, "2P was not said to be cut off.", 30);
            Assert.That(said, Is.EqualTo(L10n.Get("Play", "remote.reconnecting")));
            yield return Waits.Until(() => two.Screen.ViewTime > 3.6, "The view stopped.", 20);
            Assert.That(two.Screen.Texture.width, Is.EqualTo(1920));
            var closely = Scenes.Single(scene => scene.Hearing == WatchHearing.Focus);
            if (AudioEngine.EnsureInstance().Available)
            {
                yield return Waits.Until(() => closely.music.IsAudioPlaying(), "No music.", 10);
                // Not asked of one frame: the music takes up a change of the view's speed a moment after it (WatchMusic), and is
                // off by what a frame is long until then. It is to stay with the view for a second.
                double with = double.NaN, off = 0;
                yield return Waits.Until(() =>
                {
                    off = closely.music.IsAudioPlaying() ? closely.music.AudioPosition() - two.Screen.ViewTime : double.NaN;
                    if (!(System.Math.Abs(off) <= 0.3)) with = double.NaN;
                    else if (double.IsNaN(with)) with = Time.realtimeSinceStartupAsDouble;
                    return Time.realtimeSinceStartupAsDouble - with >= 1;
                }, () => "The music does not stay with the view: it is " + off.ToString("0.000") + " s ahead of " + two.Screen.ViewTime.ToString("0.000") + " after a frame of " + Time.unscaledDeltaTime.ToString("0.000") + " s.", 10);
            }
            Capture(two.Screen, "WatchStalled.png");
            yield return Waits.Until(() => Said(closely).Length == 0, "2P did not come back.", 20);
            double back = two.Screen.ViewTime;
            yield return Waits.Until(() => two.Screen.ViewTime > back + 0.1, "The view stopped.", 5);
            Capture(two.Screen, "WatchBack.png");

            trial.Watch(null);
            yield return Waits.Until(() => two.Screen.ViewTime > SongEnd.Of(song.ParseBlock("Oni", "single")) + 1, "The play did not end.", 30);
            // Not asked as the view begins: on a slow machine it begins past the first notes, and what it began past is not struck.
            Assert.That(strikes, Is.GreaterThan(0), "No strike of 2P was passed on.");
            Capture(two.Screen, "WatchEnding.png");
            yield return Waits.Until(() => !two.Screen.IsLive && !alone.Screen.IsLive, "The endings did not end.", 30);
            yield return null;
            Capture(two.Screen, "WatchResult.png");
            Assert.That(Scenes, Is.Empty);
            Assert.That(double.IsNaN(two.Screen.ViewTime));
            Assert.That(StageLibrary.LoadedOutsideFiles, Is.Zero, "The backdrop's files are let go of with the last of them.");

            two.Screen.Stop();
            alone.Screen.Stop();
            yield return null;
            yield return null;
            Assert.That(two.Screen.Texture.width, Is.EqualTo(CabinetScreen.CardSize.x));
            Assert.That(AudioBus.LiveNativeStreams, Is.EqualTo(streams), "Every sound of the plays is let go of.");
        }

        /// <summary>
        /// Two near ones are heard at once, each as loud as it is near; the one gone up to plays on, louder; and what is walked
        /// away from is let go of, however often. All that on an output that says it takes far longer than its positions
        /// tell: the music is not started over and over for it.
        /// </summary>
        [UnityTest]
        public IEnumerator PlaysAreHeardAsTheyAreNear()
        {
            var engine = AudioEngine.EnsureInstance();
            if (!engine.Available) Assert.Ignore("No audio library.");
            SceneManager.SetActiveScene(SceneManager.CreateScene("Near"));
            int streams = AudioBus.LiveNativeStreams;
            double latency = engine.OutputLatency;
            engine.OutputLatency = latency + 0.25;
            try
            {
                // Long enough for a slow machine to come to the end of the test within the song.
                Object.Destroy(song.chart);
                song.chart = new TextAsset(Tja.Replace("#END", string.Concat(Enumerable.Repeat("1121,\n", 25)) + "#END"));
                trial = WatchTrial.Open(song);
                var near = trial.Play(1, new RemoteTrialOptions { seed = 3 }, null, leadSeconds: 1);
                var far = trial.Play(2, new RemoteTrialOptions { seed = 5 }, null, leadSeconds: 1);
                near.Screen.Loudness = 0.5f;
                far.Screen.Loudness = 0.125f;
                trial.Watch(null);
                static bool Plays(WatchTrial.Table table) => table.Screen.Music?.Speed == 1;
                yield return Waits.Until(() => Plays(near) && Plays(far), "The two are not heard.", 20);
                var music = near.Screen.Music;
                var scene = Scenes.Single(one => one.music.GetComponent<AudioBus>().Level == 0.5f);
                var other = Scenes.Single(one => one != scene);
                float Loud(WatchScene one) => one.music.GetComponent<AudioBus>().MainOutputVolume;
                float before = Loud(scene);
                Assert.That(before, Is.GreaterThan(0).And.EqualTo(4 * Loud(other)).Within(1e-3));
                Assert.That(scene.faintDrum.GetComponent<AudioBus>().Level, Is.EqualTo(0.5f), "The drums are as near as the music.");
                double until = near.Screen.ViewTime + 2;
                yield return Waits.Until(() => near.Screen.ViewTime > until, "The view stopped.", 10);
                Assert.That(System.Math.Max(music.Corrections, far.Screen.Music.Corrections), Is.LessThanOrEqualTo(2), "Started over and over.");

                int corrections = music.Corrections;
                double at = scene.music.AudioPosition();
                trial.Watch(near);
                yield return null;
                Assert.That(near.Screen.Music, Is.SameAs(music), "It plays on.");
                Assert.That(scene.music.AudioPosition(), Is.GreaterThanOrEqualTo(at));
                Assert.That(Loud(scene), Is.EqualTo(2 * before).Within(1e-3));
                Assert.That(far.Screen.Music, Is.Null);
                Assert.That(other.music.IsAudioPlaying(), Is.False);
                trial.Watch(null);
                yield return null;
                Assert.That((near.Screen.Music, music.Corrections), Is.EqualTo((music, corrections)));
                Assert.That(Loud(scene), Is.EqualTo(before).Within(1e-3));

                for (int i = 0; i < 6; i++)
                {
                    // Off again also while a song is still being read.
                    foreach (var table in trial.Tables) table.Screen.Hearing = WatchHearing.Nothing;
                    yield return null;
                    foreach (var table in trial.Tables) table.Screen.Hearing = WatchHearing.Nearby;
                    if (i % 2 == 0) yield return Waits.Until(() => near.Screen.Music != null && far.Screen.Music != null, "They are not heard again.", 10);
                    else yield return null;
                }
                foreach (var table in trial.Tables) table.Screen.Stop();
                yield return Waits.Until(() => AudioBus.LiveNativeStreams == streams, () => "Not let go of: " + AudioBus.LiveNativeStreams + " streams, " + streams + " before.", 10);
            }
            finally { engine.OutputLatency = latency; }
        }

        [UnityTest]
        public IEnumerator APlayThatIsWalkedAwayFromIsLetGoOfAtOnce()
        {
            SceneManager.SetActiveScene(SceneManager.CreateScene("Walk"));
            trial = WatchTrial.Open(song);
            // They come in the middle of the song.
            var table = trial.Play(1, new RemoteTrialOptions { seed = 3 }, new RemoteTrialOptions { seed = 5 }, leadSeconds: -4);
            yield return Waits.Until(() => table.Screen.IsLive, "The play was not shown.", 20);
            Assert.That(table.Screen.ViewTime, Is.GreaterThan(2.5));
            Assert.That((StageOf(Scenes.Single()).Choice.Preset, StageOf(Scenes.Single()).Choice.Header), Is.EqualTo(((string)null, "common_0")),
                "A chart that names no backdrop is given one of those that are here.");
            table.Screen.Stop();
            yield return null;
            Assert.That(Scenes, Is.Empty);
            Assert.That(table.Screen.IsLive, Is.False);
            // The same play again, a few steps on.
            table.Screen.Watch(table.Feed.Play, new Vector2Int(1280, 720), 30);
            yield return Waits.Until(() => table.Screen.IsLive, "The play was not shown again.", 20);

            if (!AudioEngine.EnsureInstance().Available) yield break;
            // Closely this time, with the song's offset to be measured and a course of it that cannot be read: it is heard all the same.
            int streams = AudioBus.LiveNativeStreams;
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings { play = new PlaySettings { autoOffset = true } });
            Object.Destroy(song.chart);
            song.chart = new TextAsset(Tja + "COURSE:Hard\nLEVEL:5\n#START\n1?,\n#END\n");
            Assert.That(() => song.ParseBlock("Hard", "single"), Throws.Exception);
            trial.Watch(table);
            yield return Waits.Until(() => Scenes.Single().music.IsAudioPlaying(), "No music.", 10);
            table.Screen.Stop();
            yield return null;
            yield return null;
            Assert.That(AudioBus.LiveNativeStreams, Is.LessThanOrEqualTo(streams), "The song is let go of.");
        }
    }
}
