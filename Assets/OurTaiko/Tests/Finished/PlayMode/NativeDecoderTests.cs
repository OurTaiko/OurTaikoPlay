using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class NativeDecoderTests
    {
        [TestCase("ogg")]
        [TestCase("mp3")]
        [TestCase("m4a")]
        [TestCase("opus")]
        public void OriginalEncodedFilesDecodeSeekAndRelease(string format)
        {
            string path = "Assets/OurTaiko/Tests/Fixtures/Audio/tone." + format + ".bytes";
            var bytes = File.ReadAllBytes(path);
            int before = NativeAudioSample.LiveStreams;
            var engine = AudioEngine.EnsureInstance();
            Assert.That(engine.Available, Is.True, engine.Diagnostics);
            using (var sample = new NativeAudioSample(bytes, engine))
            {
                Assert.That(sample.Length, Is.InRange(1.9, 2.2), sample.Format);
                Assert.That(sample.EncodedBytes, Is.EqualTo(bytes.Length));
                Assert.That(sample.EncodedBytes, Is.LessThan(48000 * 2 * 2 * 4 / 2));
                Assert.That(sample.Gain, Is.GreaterThan(1));
                sample.Play(0.0001f, false, 1);
                Assert.That(sample.Position, Is.InRange(0.95, 1.1));
                sample.Stop();
            }
            Assert.That(NativeAudioSample.LiveStreams, Is.EqualTo(before));
        }
        [Test]
        public void MixedOutputResamplesPausesAndRoutesWithoutDeviceSpecificDrivers()
        {
            var engine = AudioEngine.EnsureInstance();
            var oldBackend = engine.Backend;
            int oldMixer = engine.Mixer;
            var oldMatrix = engine.MixingMatrix;
            int before = NativeAudioSample.LiveStreams;
            int mixer = ManagedBass.Mix.BassMix.CreateMixerStream(44100, 6,
                ManagedBass.BassFlags.Decode | ManagedBass.BassFlags.Float | ManagedBass.BassFlags.MixerNonStop);
            Assert.That(mixer, Is.Not.Zero);
            var type = typeof(AudioEngine);
            type.GetProperty("Backend").SetValue(engine, AudioBackend.BassWASAPI);
            type.GetProperty("Mixer").SetValue(engine, mixer);
            type.GetProperty("MixingMatrix").SetValue(engine, AudioEngine.CreateMixingMatrix(6));
            try
            {
                using var sample = new NativeAudioSample(File.ReadAllBytes("Assets/OurTaiko/Tests/Fixtures/Audio/tone.ogg.bytes"), engine, true, true);
                var output = new float[4410 * 6];
                ManagedBass.Bass.ChannelGetData(mixer, output, output.Length * 4);
                Assert.That(sample.Position, Is.LessThan(0.001), "Paused decode must not advance.");
                sample.Play(0.1f, true, 0, 1.25f);
                ManagedBass.Bass.ChannelGetData(mixer, output, output.Length * 4);
                Assert.That(System.Array.Exists(output, value => System.Math.Abs(value) > 0.001f), Is.True);
                Assert.That(sample.Position, Is.GreaterThan(0));
                sample.Stop();
                Assert.That(sample.Playing, Is.False);
            }
            finally
            {
                type.GetProperty("Backend").SetValue(engine, oldBackend);
                type.GetProperty("Mixer").SetValue(engine, oldMixer);
                type.GetProperty("MixingMatrix").SetValue(engine, oldMatrix);
                ManagedBass.Bass.StreamFree(mixer);
            }
            Assert.That(NativeAudioSample.LiveStreams, Is.EqualTo(before));
        }
        /// <summary>
        /// BASS packs a level as left | right &lt;&lt; 16 in an unsigned word: a full-scale right channel
        /// reads as a negative int, which must not end the peak scan early (a quiet opening then
        /// set the gain to dozens of times the song's volume).
        /// </summary>
        [Test]
        public void NormalizationScansPastFullScaleRightChannel()
        {
            const int rate = 44100, quiet = rate / 2;
            var pcm = new short[rate * 2 * 2];
            for (int i = 0; i < rate * 2; i++)
            {
                short wave = (short)(i % 100 < 50 ? 1 : -1);
                pcm[i * 2] = (short)(wave * (i < quiet ? 1000 : 16384));
                pcm[i * 2 + 1] = (short)(i < quiet ? wave * 1000 : wave < 0 ? short.MinValue : short.MaxValue);
            }
            int before = NativeAudioSample.LiveStreams;
            using (var sample = new NativeAudioSample(Wav(pcm, rate), AudioEngine.EnsureInstance()))
                Assert.That(sample.Gain, Is.InRange(0.99f, 1.01f));
            Assert.That(NativeAudioSample.LiveStreams, Is.EqualTo(before));
        }

        /// <summary>The decode measures the song's loudness; the bus decides whether the gain balances it.</summary>
        [TestCase(0.1f)]
        [TestCase(0.9f)]
        public void DecodeMeasuresLoudnessForBalancing(float amplitude)
        {
            const int rate = 48000;
            var pcm = new short[rate * 4 * 2];
            for (int i = 0; i < rate * 4; i++)
                pcm[i * 2] = pcm[i * 2 + 1] = (short)(amplitude * 32767 * System.Math.Sin(2 * System.Math.PI * 997 * i / rate));
            // BS.1770: a sine on both channels reads its own level in dBFS.
            double expected = 20 * System.Math.Log10(amplitude * 32767 / 32768.0);
            using var sample = new NativeAudioSample(Wav(pcm, rate), AudioEngine.EnsureInstance());
            Assert.That(sample.Level.Loudness, Is.EqualTo(expected).Within(0.1));
            Assert.That(sample.Level.Peak, Is.EqualTo(amplitude).Within(0.001));
            Assert.That(sample.Gain, Is.EqualTo(1 / sample.Level.Peak).Within(0.001), "Balancing is off until the bus turns it on");
            sample.BalanceLoudness = true;
            Assert.That(sample.Gain, Is.EqualTo(System.Math.Min(1 / sample.Level.Peak, System.Math.Pow(10, (AudioLevel.TargetLufs - expected) / 20))).Within(0.01));
        }

        internal static byte[] Wav(short[] stereo, int rate)
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            int bytes = stereo.Length * 2;
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(bytes);
            foreach (short s in stereo) w.Write(s);
            w.Flush();
            return stream.ToArray();
        }

        [Test]
        public void InvalidDataReleasesPartialStreams()
        {
            int before = NativeAudioSample.LiveStreams;
            Assert.Throws<System.InvalidOperationException>(() => new NativeAudioSample(new byte[1024], AudioEngine.EnsureInstance()));
            Assert.That(NativeAudioSample.LiveStreams, Is.EqualTo(before));
        }
    }
}
