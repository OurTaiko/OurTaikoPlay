using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class SoundSettingsFlowTests
    {
        /// <summary>
        /// Whatever a test did or failed in the middle of: no overlay left open over the next test,
        /// the default settings, and the output they ask for.
        /// </summary>
        [UnityTearDown]
        public IEnumerator RestoreDefaults()
        {
            if (SettingsOverlay.Instance != null) Object.Destroy(SettingsOverlay.Instance.gameObject);
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            yield return WaitFor(AudioEngine.EnsureInstance().ApplyPendingSettingsAsync());
        }

        static IEnumerator WaitFor(System.Threading.Tasks.Task task)
        {
            float deadline = Time.realtimeSinceStartup + 15;
            while (!task.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(task.IsCompleted, Is.True, "Audio operation timed out");
            if (task.IsFaulted) throw task.Exception.GetBaseException();
        }

        [UnityTest]
        public IEnumerator SoundSettingsExitSwitchesBackendsAndSkipsUnchangedOutput()
        {
            var settings = SettingManager.EnsureInstance();
            settings.UseUnsaved(new GameSettings());
            var engine = AudioEngine.EnsureInstance();
            yield return WaitFor(engine.ApplyPendingSettingsAsync());
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            // Automatic -> BASS -> Automatic reopens the device each time, then leave with volume-only changes.
            foreach (var backend in new[] { AudioBackend.BassSimple, AudioBackend.Automatic, AudioBackend.Automatic })
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
                yield return null;
                var overlay = SettingsOverlay.Open();
                yield return null;
                int before = engine.Generation;
                bool changed = settings.Settings.audio.backend != backend;
                overlay.Navigator.Settings.audio.backend = backend;
                overlay.Navigator.Settings.audio.volume.master = .5f;
                settings.Set(overlay.Navigator.Settings);
                Assert.That(engine.Generation, Is.EqualTo(before), "Editing must not reopen the device");
                overlay.Back(); overlay.Back(); // the second is ignored once closed
                Assert.That(SettingsOverlay.IsOpen, Is.False);
                Assert.That(engine.Generation, Is.EqualTo(before), "Apply only after the fade closes");
                float deadline = Time.realtimeSinceStartup + 15;
                yield return null;
                while (SceneSwitcher.Instance.IsInputBlocked && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneSwitcher.EntryScene));
                Assert.That(engine.Backend, Is.EqualTo(backend == AudioBackend.Automatic && SoundSettings.Platform == SoundPlatform.Windows ? AudioBackend.BassWASAPI : AudioBackend.BassSimple));
                Assert.That(engine.Silent, Is.False, engine.Diagnostics);
                Assert.That(engine.Generation, Is.EqualTo(before + (changed ? 1 : 0)));
                Assert.That(engine.HasPendingDeviceChanges, Is.False);
                // Entry and later scenes can decode and play through the newly initialized output.
                var go = new GameObject("Reload playback");
                var output = go.AddComponent<AudioSource>(); output.volume = .2f;
                output.clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
                output.PlayAudio(); yield return Waits.Until(() => output.IsAudioPlaying(), "The new output did not start playing.");
                Assert.That(output.IsAudioPlaying(), Is.True);
                Assert.That(output.GetComponent<AudioBus>().MainOutputVolume, Is.EqualTo(.1f).Within(.001));
                Object.Destroy(go); yield return null;
            }
        }

        [UnityTest]
        public IEnumerator SoundSettingsReloadWaitsForBackgroundPreparation()
        {
            var settings = SettingManager.EnsureInstance(); settings.UseUnsaved(new GameSettings());
            var engine = AudioEngine.EnsureInstance();
            yield return WaitFor(engine.ApplyPendingSettingsAsync());
            var bytes = File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            var deviceLock = typeof(AudioEngine).GetField("DeviceLock", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
            using var entered = new System.Threading.ManualResetEventSlim();
            using var release = new System.Threading.ManualResetEventSlim();
            int generation = engine.Generation;
            NativeAudioSample sample = null;
            var worker = System.Threading.Tasks.Task.Run(() =>
            {
                lock (deviceLock)
                {
                    sample = new NativeAudioSample(bytes, engine, false, false, generation);
                    entered.Set();
                    if (!release.Wait(10000)) throw new System.TimeoutException("Test did not release preparation");
                }
            });
            try
            {
                float deadline = Time.realtimeSinceStartup + 5;
                while (!entered.IsSet && !worker.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(entered.IsSet, Is.True);
                var next = settings.Settings.Clone(); next.audio.backend = AudioBackend.BassSimple; settings.Set(next);
                var applying = engine.ApplyPendingSettingsAsync();
                yield return null; yield return null;
                Assert.That(applying.IsCompleted, Is.False);
                Assert.That(sample.IsDisposed, Is.False, "The output must remain alive until preparation finishes");
                release.Set();
                yield return WaitFor(worker);
                yield return WaitFor(applying);
                Assert.That(sample.IsDisposed, Is.True);
                Assert.That(NativeAudioSample.LiveStreams, Is.Zero);
                Assert.That(engine.Backend, Is.EqualTo(AudioBackend.BassSimple));
            }
            finally { release.Set(); }
        }

        [UnityTest]
        public IEnumerator SoundSettingsReloadInvalidatesPreparedSamplesAndRollsBackFailure()
        {
            var settings = SettingManager.EnsureInstance();
            settings.UseUnsaved(new GameSettings());
            var engine = AudioEngine.EnsureInstance();
            yield return WaitFor(engine.ApplyPendingSettingsAsync());
            var bytes = File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            var sample = new NativeAudioSample(bytes, engine, false);
            song.SetPreparedAudio(sample);
            int oldGeneration = engine.Generation;
            var changed = settings.Settings.Clone(); changed.audio.backend = AudioBackend.BassSimple;
            settings.Set(changed);
            yield return WaitFor(engine.ApplyPendingSettingsAsync());
            Assert.That(sample.IsDisposed, Is.True);
            Assert.That(song.HasPreparedAudio, Is.False);
            Assert.That(song.TakePreparedAudio(), Is.Null);
            Assert.That(NativeAudioSample.LiveStreams, Is.Zero);
            sample.Dispose(); // late cancelled task completion is harmless
            changed.audio.backend = AudioBackend.Automatic; settings.Set(changed);
            yield return WaitFor(engine.ApplyPendingSettingsAsync());
            Assert.Throws<System.OperationCanceledException>(() => new NativeAudioSample(bytes, engine, false, false, oldGeneration));
            Object.Destroy(song);

            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var overlay = SettingsOverlay.Open();
            yield return null;
            // Invalid driver on Windows, unsupported backend on other platforms.
            overlay.Navigator.Settings.audio.backend = AudioBackend.BassASIO;
            overlay.Navigator.Settings.audio.asioDevice = int.MaxValue;
            overlay.Navigator.Settings.audio.volume.master = .6f;
            overlay.Back();
            Assert.That(SettingsOverlay.IsOpen, Is.False);
            // The device is restored, Entry reloads for its music and the overlay reopens on Sound with the reason.
            float deadline = Time.realtimeSinceStartup + 20;
            while ((!SettingsOverlay.IsOpen || SceneSwitcher.Instance.IsSwitching) && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(SettingsOverlay.IsOpen, Is.True);
            Assert.That(overlay.Navigator.Page.Id, Is.EqualTo("sound"));
            Assert.That(overlay.Status, Does.Contain("Could not apply audio settings"));
            Assert.That(engine.Available, Is.True);
            Assert.That(settings.Settings.audio.backend, Is.EqualTo(AudioBackend.Automatic));
            Assert.That(settings.Settings.audio.volume.master, Is.EqualTo(.6f));
            yield return null;
            Assert.That(Object.FindAnyObjectByType<EntryScene>().bgm.IsAudioPlaying(), Is.True);
            overlay.Back(); overlay.Back();
        }
    }
}
