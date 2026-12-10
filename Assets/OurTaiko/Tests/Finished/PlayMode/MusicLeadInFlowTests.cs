using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A play's music starts with the countdown, behind silence, so the song clock is on the audio
    /// before the first sound (PlayScene.LeadInMusic).
    /// </summary>
    public sealed class MusicLeadInFlowTests
    {
        [UnityTest]
        public IEnumerator TheMusicPlaysItsSilenceThroughTheCountdownAndTheClockIsOnItAtZero()
        {
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Lead In\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n0,\n0,\n1000,\n0,\n#END");
            song.music = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                yield return TestPlay.Open(song);
                float deadline = Time.realtimeSinceStartup + 20;
                PlayScene play = null;
                while (play == null || play.SongTime <= -1.9 || SceneSwitcher.Instance.IsSwitching)
                {
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                    if (SceneManager.GetActiveScene().name == SceneSwitcher.GameScene) play = Object.FindAnyObjectByType<PlayScene>();
                }
                Assume.That(AudioEngine.Instance.Backend, Is.EqualTo(AudioBackend.BassSimple));
                // In the countdown: the music is already playing, its position before the track's start.
                Assert.That(play.SongTime, Is.LessThan(-0.5));
                Assert.That(play.music.IsAudioPlaying(), Is.True, "The music starts with the countdown.");
                Assert.That(play.music.AudioPosition(), Is.LessThan(0));
                Assert.That(play.music.AudioPosition(), Is.EqualTo(play.SongTime).Within(0.1));
                double worst = 0;
                while (play.SongTime < 0.5)
                {
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                    Assert.That(play.IsPaused, Is.False);
                    // From a little before the music: the clock stands on the audio (a position step is a device period).
                    if (play.SongTime > -0.3) worst = System.Math.Max(worst, System.Math.Abs(play.music.AudioPosition() - play.SongTime));
                }
                Assert.That(play.music.IsAudioPlaying(), Is.True);
                Assert.That(worst, Is.LessThan(0.03), "Within a device buffer of the audio as the music comes in.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
                SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            }
        }
    }
}
