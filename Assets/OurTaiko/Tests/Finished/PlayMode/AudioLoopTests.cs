using System;
using System.Collections;
using System.IO;
using ManagedBass;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Music with a lead-in names the part that repeats (LOOPSTART / LOOPLENGTH, Tools/audio-loop):
    /// a looping play goes round that part, never back through the lead-in.
    /// </summary>
    public sealed class AudioLoopTests
    {
        /// <summary>
        /// Where the tagged music lies: the game's own audio, the battle series' and its stories'. The
        /// series' music is in the game only with its content (EnsoBattleContent).
        /// </summary>
        const string Audio = "Assets/OurTaiko/DefaultSkin/Sounds/", Series = "Packages/org.ourtaiko.series.ensobattle/Runtime/Resources/EnsoBattle/",
            Stories = Series + "story/sound/";

        static readonly object[] Tagged =
        {
            new object[] { Audio + "entry/bgm.ogg", 177332, 826860 },
            new object[] { Audio + "song_select/bgm.ogg", 135888, 182480 },
            new object[] { Audio + "result/bgm.ogg", 197627, 1344000 },
            new object[] { Series + "result_sound/battle_bgm.bytes", 214556, 715107 },
            new object[] { Stories + "bgm.bytes", 121122, 705621 },
            new object[] { Stories + "bgm_info2.bytes", 88188, 705585 },
            new object[] { Stories + "bgm_info3.bytes", 111982, 445640 },
            new object[] { Stories + "bgm_info4.bytes", 43864, 705602 },
            new object[] { Stories + "bgm_info5.bytes", 83191, 488491 },
            new object[] { Stories + "bgm_prologue.bytes", 1307412, 705621 },
        };

        static AudioEngine Engine()
        {
            var engine = AudioEngine.EnsureInstance();
            Assert.That(engine.Available, Is.True, engine.Diagnostics);
            return engine;
        }

        /// <summary>
        /// The sample reads the file's loop points, and what BASS decodes at the part's end is what it
        /// decodes at its start: the jump lands on the same music.
        /// </summary>
        [TestCaseSource(nameof(Tagged))]
        public void TheNamedPartMeetsItself(string path, int start, int length)
        {
            if (path.StartsWith(Series, StringComparison.Ordinal)) EnsoBattleContent.Require();
            var engine = Engine();
            using (var sample = new NativeAudioSample(File.ReadAllBytes(path), engine, false))
            {
                Assert.That(sample.LoopStart, Is.EqualTo(start / 44100.0).Within(1e-6));
                Assert.That(sample.LoopEnd, Is.EqualTo((start + length) / 44100.0).Within(1e-6));
                Assert.That(sample.LoopEnd, Is.LessThanOrEqualTo(sample.Length));
            }
            int channel = Bass.CreateStream(path, 0, 0, BassFlags.Decode | BassFlags.Prescan | BassFlags.Float);
            Assert.That(channel, Is.Not.Zero, Bass.LastError.ToString());
            try
            {
                var info = Bass.ChannelGetInfo(channel);
                Assert.That(info.Frequency, Is.EqualTo(44100));
                long frame = sizeof(float) * info.Channels;
                // The files hold the part more than once, so there is music after its end to compare.
                var head = Read(channel, start * frame, info.Channels);
                var again = Read(channel, (start + (long)length) * frame, info.Channels);
                Assert.That(Correlation(head, again), Is.GreaterThan(0.9), path);
            }
            finally { Bass.StreamFree(channel); }
        }

        static float[] Read(int channel, long position, int channels)
        {
            Assert.That(Bass.ChannelSetPosition(channel, position), Is.True, Bass.LastError.ToString());
            var buffer = new float[22050 * channels];
            int read = Bass.ChannelGetData(channel, buffer, buffer.Length * sizeof(float));
            Assert.That(read, Is.EqualTo(buffer.Length * sizeof(float)), "Half a second after the position");
            return buffer;
        }

        /// <summary>How alike two equally long runs of samples are: 1 for the same wave at any volume.</summary>
        static double Correlation(float[] a, float[] b)
        {
            double ab = 0, aa = 0, bb = 0;
            for (int i = 0; i < a.Length; i++) { ab += a[i] * b[i]; aa += a[i] * a[i]; bb += b[i] * b[i]; }
            return ab / Math.Sqrt(aa * bb);
        }

        [UnityTest]
        public IEnumerator ALoopingPlayGoesRoundTheNamedPart()
        {
            using var sample = new NativeAudioSample(File.ReadAllBytes(Audio + "entry/bgm.ogg"), Engine(), false);
            // 0.15 s before the part's end; a position well before that can only be the jump back.
            double from = sample.LoopEnd - 0.15, started = Time.realtimeSinceStartupAsDouble;
            sample.Play(0.0001f, true, from);
            yield return Waits.Until(() => sample.Position < from - 0.05, "The looping play never went back from the end of its part.");
            Assert.That(sample.Playing, Is.True);
            AssertBackAt(sample, sample.LoopStart, started, "Past the end of the part: back at its start");
            // Started past the part (the file holds it several times): the file's end leads back into it.
            Assert.That(sample.Length - 0.15, Is.GreaterThan(sample.LoopEnd), "The file goes on after the part");
            started = Time.realtimeSinceStartupAsDouble;
            sample.Play(0.0001f, true, sample.Length - 0.15);
            yield return Waits.Until(() => sample.Position < sample.LoopEnd, "The looping play never went back from the end of the file.");
            Assert.That(sample.Playing, Is.True);
            AssertBackAt(sample, sample.LoopStart, started, "Past the end of the file: back at the part's start");
            // Not looping, the part's end is passed like any other place.
            sample.Play(0.0001f, false, sample.LoopEnd - 0.15);
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(sample.Position, Is.GreaterThan(sample.LoopEnd));
            sample.Stop();
        }

        /// <summary>
        /// A play that started 0.15 s before the place it went back from, at `started` on the real
        /// clock, went back to `to`: it is as far past `to` as the time since leaves it (within the
        /// quarter second the fixed wait allowed), and never before it.
        /// </summary>
        static void AssertBackAt(NativeAudioSample sample, double to, double started, string message)
        {
            double position = sample.Position, elapsed = Time.realtimeSinceStartupAsDouble - started;
            Assert.That(position, Is.GreaterThanOrEqualTo(to), message);
            Assert.That(position, Is.EqualTo(to + elapsed - 0.15).Within(0.25), message);
        }

        /// <summary>
        /// ManagedBass keeps a callback it is handed, and to drop it with the channel sets a sync of its
        /// own on the first one: a method IL2CPP cannot hand to native code (it is not marked for it), so
        /// on iOS and Android the play threw there. The sample's loop syncs are its own static method and
        /// are set past that bookkeeping; this is what can be seen of it where the code is not IL2CPP's.
        /// </summary>
        [Test]
        public void TheLoopSyncsAreNotHandedToManagedBassToKeep()
        {
            var kept = (System.Collections.ICollection)typeof(ChannelReferences)
                .GetField("Procedures", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
            int before = kept.Count;
            using var sample = new NativeAudioSample(File.ReadAllBytes(Audio + "entry/bgm.ogg"), Engine(), false);
            sample.Play(0.0001f, true, sample.LoopStart);
            Assert.That(sample.Playing, Is.True);
            Assert.That(kept.Count, Is.EqualTo(before));
            sample.Stop();
        }

        [UnityTest]
        public IEnumerator MusicThatNamesNoPartGoesRoundWhole()
        {
            using var sample = new NativeAudioSample(File.ReadAllBytes(Audio + "dan_select/bgm.ogg"), Engine(), false);
            Assert.That(sample.LoopStart, Is.Zero);
            Assert.That(sample.LoopEnd, Is.EqualTo(sample.Length));
            double from = sample.Length - 0.15, started = Time.realtimeSinceStartupAsDouble;
            sample.Play(0.0001f, true, from);
            yield return Waits.Until(() => sample.Position < from - 0.05, "The looping play never went back from the end of the file.");
            Assert.That(sample.Playing, Is.True);
            AssertBackAt(sample, 0, started, "Past the end of the file: back at its start");
            sample.Stop();
        }
    }
}
