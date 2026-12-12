using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Without an output device the game keeps BASS on its "No Sound" device: no Unity audio,
    /// but playback, positions and volume groups behave as with a real device.
    /// </summary>
    public sealed class AudioFallbackTests
    {
        GameObject root;
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            AudioEngine.SimulateDeviceFailure = true;
            if (AudioEngine.Instance != null) Object.Destroy(AudioEngine.Instance.gameObject);
            yield return null;
            AudioEngine.EnsureInstance();
        }
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (root != null) Object.Destroy(root);
            AudioEngine.SimulateDeviceFailure = false;
            if (AudioEngine.Instance != null) Object.Destroy(AudioEngine.Instance.gameObject);
            yield return null;
            AudioEngine.EnsureInstance();
        }
        [UnityTest]
        public IEnumerator MissingDeviceFallsBackToSilentBassWithRunningPositions()
        {
            var engine = AudioEngine.Instance;
            Assert.That(engine.Available, Is.True, engine.Diagnostics);
            Assert.That(engine.Silent, Is.True, engine.Diagnostics);
            Assert.That(engine.Backend, Is.EqualTo(AudioBackend.BassSimple));
            Assert.That(engine.Failure, Does.Contain("simulated failure"));

            root = new GameObject("Silent output test");
            var source = root.AddComponent<AudioSource>(); source.playOnAwake = false; source.volume = .4f;
            source.clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            source.SetAudioGroup(AudioGroup.Bgm);
            source.SeekAudio(0.2);
            double start = GameTimeline.AudioNow + 0.1;
            source.PlayAudioScheduled(start);
            // The position runs from the seek with the clock the start was scheduled on, however long this waits.
            yield return Waits.Until(() => source.IsAudioPlaying() && source.AudioPosition() >= 0.35, "The silent output's position never ran on from the seek.");
            Assert.That(source.isPlaying, Is.False, "Unity's mixer must stay unused.");
            Assert.That(source.IsAudioPlaying(), Is.True);
            double position = source.AudioPosition(), expected = 0.2 + (GameTimeline.AudioNow - start);
            Assert.That(position, Is.EqualTo(expected).Within(0.15));

            var s = SettingManager.EnsureInstance().Settings.Clone();
            s.audio.volume.master = .5f; s.audio.volume.bgm = .5f;
            SettingManager.EnsureInstance().UseUnsaved(s);
            var bus = source.GetComponent<AudioBus>();
            Assert.That(bus.MainOutputVolume, Is.GreaterThan(0));
            float quarter = bus.MainOutputVolume;
            s.audio.volume.master = 1; s.audio.volume.bgm = 1; SettingManager.EnsureInstance().UseUnsaved(s);
            Assert.That(bus.MainOutputVolume, Is.EqualTo(quarter * 4).Within(.0001));

            source.StopAudio();
            source.PlayAudioScheduled(GameTimeline.AudioNow + 0.1);
            source.StopAudio();
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(source.IsAudioPlaying(), Is.False);
        }
    }
}
