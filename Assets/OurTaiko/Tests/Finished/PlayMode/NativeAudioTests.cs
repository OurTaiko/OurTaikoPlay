using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class NativeAudioTests
    {
        GameObject root;
        AudioClip clip;
        AudioSource source;
        int streamsBefore;
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            streamsBefore = AudioBus.LiveNativeStreams;
            root = new GameObject("NativeAudioTest");
            source = root.AddComponent<AudioSource>();
            source.playOnAwake = false;
            clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            source.volume = 0.001f;
            clip.UnloadAudioData();
            source.clip = clip;
            source.PrepareAudio();
            source.PrepareAudioEffects(clip);
            if (AudioEngine.Instance.Available && AudioEngine.Instance.Backend == AudioBackend.BassSimple)
                Assert.That(AudioBus.LiveNativeStreams - streamsBefore, Is.EqualTo(2), "One playback stream per main sound and effect.");
            Assert.That(clip.loadState, Is.EqualTo(AudioDataLoadState.Unloaded), "Native decode must not load Unity PCM.");
            yield return null;
        }
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(root);
            yield return null;

            Assert.That(AudioBus.LiveNativeStreams, Is.EqualTo(streamsBefore), "Native streams must be released on scene/object destruction.");
        }
        /// <summary>
        /// The onsets AutoOffset reads come from the file as it was made: a 44.1 kHz stereo file goes
        /// through BASS's own downmix and resampling to OTOffset's rate without moving its hits, and only
        /// a decode asked for them carries them.
        /// </summary>
        [Test]
        public void TheDecodedTrackMeasuresAsItsFileWasMade()
        {
            var engine = AudioEngine.Instance;
            Assert.That(engine.Available, Is.True, engine.Diagnostics);
            // The audio follows OFFSET:-1.2; the chart says -1.18, its notes 20 ms before the music.
            byte[] wav = ClickTrack.Wav(ClickTrack.Hits(44100, ClickTrack.Notes(-1.2)), 44100);
            using (var plain = new NativeAudioSample(wav, engine, false))
                Assert.That(plain.Onsets, Is.Null);
            using var sample = new NativeAudioSample(wav, engine, false, onsets: true);
            Assert.That(sample.Onsets, Is.Not.Null);
            Assert.That(sample.Onsets.Duration, Is.EqualTo(sample.Length).Within(0.02));
            var result = AutoOffset.Measure(sample.Onsets, ClickTrack.Tja(-1.18));
            Assert.That(result.Confidence, Is.EqualTo(Offset.OffsetConfidence.High), result.ToString());
            Assert.That(AutoOffset.Correction(result), Is.EqualTo(20).Within(2), result.ToString());
        }

        /// <summary>
        /// A song (played by BassSimple through a mixer of its own) can start behind silence: the track
        /// position is counted up to through the silence and carries on without a step when the music comes.
        /// </summary>
        [UnityTest]
        public IEnumerator ASongLeadsInWithSilenceAndItsPositionRunsThroughIt()
        {
            var engine = AudioEngine.Instance;
            Assert.That(engine.Available, Is.True, engine.Diagnostics);
            byte[] bytes = System.IO.File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            using (var effect = new NativeAudioSample(bytes, engine, false))
            {
                Assert.That(effect.CanLeadIn, Is.False, "Only a song has the mixer.");
                Assert.Throws<System.InvalidOperationException>(() => effect.Play(0.0001f, false, 0, 1, 0.5));
            }
            using var song = new NativeAudioSample(bytes, engine, false, true);
            Assume.That(engine.Backend, Is.EqualTo(AudioBackend.BassSimple));
            Assert.That(song.CanLeadIn, Is.True);
            double start = GameTimeline.Realtime;
            song.Play(0.0001f, false, 1.0, 1, 0.5);
            Assert.That(song.Playing, Is.True);
            Assert.That(song.Position, Is.InRange(0.5, 0.56), "Half a second before the place it leads to.");
            // The position is held against the time that really passed, so a long frame is not taken for a step.
            double last = song.Position, lastAt = start, largestStep = 0;
            while (lastAt - start < 1.0)
            {
                yield return null;
                double now = song.Position, at = GameTimeline.Realtime;
                Assert.That(now, Is.GreaterThanOrEqualTo(last));
                largestStep = System.Math.Max(largestStep, now - last - (at - lastAt));
                last = now; lastAt = at;
            }
            Assert.That(last, Is.EqualTo(0.5 + (lastAt - start)).Within(0.1), "The track came after the silence and went on.");
            Assert.That(largestStep, Is.LessThan(0.08), "No step where the silence ends.");
            // Without silence it starts where it is told, and stopping rewinds it.
            double restarted = GameTimeline.Realtime;
            song.Play(0.0001f, false, 2.0);
            Assert.That(song.Position, Is.InRange(2.0, 2.05));
            yield return new WaitForSecondsRealtime(0.2f);
            double played = GameTimeline.Realtime - restarted;
            Assert.That(song.Position, Is.InRange(2.0 + played - 0.1, 2.0 + played + 0.15));
            song.Stop();
            Assert.That(song.Playing, Is.False);
            Assert.That(song.Position, Is.Zero);
            // It ends with the track.
            song.Play(0.0001f, false, song.Length - 0.2, 1, 0.1);
            // Playing goes false when the last of the track is handed over; the position gets to the end as that is heard.
            yield return Waits.Until(() => !song.Playing && song.Position >= song.Length - 0.01, "The song did not stop at the end of its track.", 5);
            Assert.That(song.Playing, Is.False);
            Assert.That(song.Position, Is.EqualTo(song.Length).Within(0.01));
        }

        /// <summary>
        /// What a song clock follows: nothing while nothing plays; on BassSimple the heard position, and a
        /// latency on from it when the player's clock is the one sent to the device.
        /// </summary>
        [UnityTest]
        public IEnumerator TheClockPositionIsTheHeardOneOrALatencyOnAndNothingWhileStopped()
        {
            var engine = AudioEngine.Instance;
            Assume.That(engine.Available && engine.Backend == AudioBackend.BassSimple, Is.True, engine.Diagnostics);
            var settings = SettingManager.EnsureInstance();
            double latency = engine.OutputLatency;
            try
            {
                engine.OutputLatency = 0.05;
                settings.UseUnsaved(new GameSettings());
                Assert.That(source.AudioClockPosition(1), Is.Null, "Not playing.");
                source.SeekAudio(1);
                source.PlayAudio();
                yield return new WaitForSecondsRealtime(0.2f);
                double heard = source.AudioClockPosition(1).Value;
                Assert.That(heard, Is.EqualTo(source.AudioPosition()).Within(0.02));
                var sent = new GameSettings(); sent.audio.clock = AudioClock.Sent;
                settings.UseUnsaved(sent);
                Assert.That(source.AudioClockPosition(1).Value - source.AudioPosition(), Is.EqualTo(0.05).Within(0.02));
                Assert.That(source.AudioClockPosition(0.5).Value - source.AudioPosition(), Is.EqualTo(0.025).Within(0.02), "At half speed the latency is half as much of the track.");
                source.StopAudio();
                Assert.That(source.AudioClockPosition(1), Is.Null);
            }
            finally
            {
                engine.OutputLatency = latency;
                settings.UseUnsaved(new GameSettings());
            }
        }

        [UnityTest]
        public IEnumerator NativeOutputSchedulesSeeksStopsAndReplaysWithoutUnityMixer()
        {
#if UNITY_EDITOR_OSX || UNITY_EDITOR_WIN || UNITY_EDITOR_LINUX
            Assert.That(AudioEngine.Instance.Available, Is.True, AudioEngine.Instance.Diagnostics);
#endif
            // Positions are held against the time that really passed since the scheduled start, not against how long the waits were meant to be.
            double startAt = GameTimeline.AudioNow + 0.3;
            source.PlayAudioScheduled(startAt);
            yield return new WaitForSecondsRealtime(0.1f);
            double early = source.AudioPosition();
            Assert.That(early, Is.LessThan(0.04 + System.Math.Max(0, GameTimeline.AudioNow - startAt)), "The countdown must not consume PCM.");
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(source.IsAudioPlaying(), Is.True);
            double since = GameTimeline.AudioNow - startAt;
            Assert.That(source.AudioPosition(), Is.InRange(since - 0.15, since + 0.2));
            if (AudioEngine.Instance.Available) Assert.That(source.isPlaying, Is.False, "Native audio must bypass Unity's mixer.");
            source.StopAudio();
            Assert.That(source.IsAudioPlaying(), Is.False);
            Assert.That(source.AudioPosition(), Is.Zero);
            source.SeekAudio(1);
            startAt = GameTimeline.AudioNow + 0.05;
            source.PlayAudioScheduled(startAt);
            yield return new WaitForSecondsRealtime(0.25f);
            since = GameTimeline.AudioNow - startAt;
            Assert.That(source.AudioPosition(), Is.InRange(1 + since - 0.12, 1 + since + 0.2));
            source.StopAudio();
            source.PlayAudioScheduled(GameTimeline.AudioNow + 0.15);
            source.StopAudio();
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(source.IsAudioPlaying(), Is.False, "Stopping a pending start must cancel it.");
        }
        [UnityTest]
        public IEnumerator RapidEffectsRestartSameSampleLoopAndDisableStopsEverything()
        {
            for (int i = 0; i < 12; i++) { source.PlayAudioOneShot(clip); yield return null; }
            Assert.That(source.IsAudioPlaying(), Is.True);
            if (AudioEngine.Instance.Available) Assert.That(source.GetComponent<AudioBus>().ActiveVoices, Is.EqualTo(1), "Like MajdataPlay, repeated hits restart the same sample.");
            source.StopAudio();
            source.loop = true;
            source.SeekAudio(source.AudioLength() - 0.1);
            source.PlayAudio();
            yield return new WaitForSecondsRealtime(0.4f);
            Assert.That(source.IsAudioPlaying(), Is.True);
            // The entry music names the part it repeats: the file's end leads back to that part's start.
            double loopStart = source.GetComponent<AudioBus>().LoopStart;
            Assert.That(source.AudioPosition(), Is.InRange(loopStart, loopStart + 1));
            root.SetActive(false);
            Assert.That(source.IsAudioPlaying(), Is.False);
        }
    }
}
