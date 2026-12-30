using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Remote;
using OurTaiko.World;
using OurTaiko.World.Trial;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The screen of a hall's cabinet against a made-up play (WatchTrial): its lanes are shown, its music is heard once it is
    /// watched closely, and nothing of it stays when it is left.
    /// </summary>
    public sealed class CabinetScreenFlowTests
    {
        /// <summary>Long enough for a slow machine to come to the music within the song.</summary>
        static readonly string Tja = "TITLE:Watched\nSUBTITLE:--from the hall\nBPM:240\nOFFSET:0\nCOURSE:Oni\nLEVEL:7\nBALLOON:5\n#START\n0,\n1020,\n3111,\n5000000850000008,\n#GOGOSTART\n1212,\n7000000000080000,\n"
            + "#GOGOEND\n1121,\n1212,\n1121,\n1212,\n1000,\n" + string.Concat(Enumerable.Repeat("1121,\n", 29)) + "#END\n";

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

        static WatchScene[] Scenes => Object.FindObjectsByType<WatchScene>();

        [UnityTest]
        public IEnumerator APlayThatIsWalkedAwayFromIsLetGoOfAtOnce()
        {
            SceneManager.SetActiveScene(SceneManager.CreateScene("Walk"));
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
