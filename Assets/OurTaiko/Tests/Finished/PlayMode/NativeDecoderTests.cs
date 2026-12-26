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
        /// <summary>A file of which no more than Here bytes have come, but for its tail.</summary>
        sealed class ComingFile : IEncodedAudio
        {
            readonly byte[] bytes;
            readonly object sync = new object();
            long here;
            bool isDisposed;
            public ComingFile(byte[] bytes, long here) { this.bytes = bytes; this.here = here; }
            public long Size => bytes.Length;
            public bool HasFailed => false;
            public void Come() { lock (sync) { here = Size; System.Threading.Monitor.PulseAll(sync); } }
            public int Read(long at, System.IntPtr buffer, int count)
            {
                count = (int)System.Math.Max(0, System.Math.Min(count, Size - at));
                lock (sync)
                {
                    while (!isDisposed && at + count > here && at < Size - 131072) System.Threading.Monitor.Wait(sync);
                    if (isDisposed) return 0;
                }
                System.Runtime.InteropServices.Marshal.Copy(bytes, (int)at, buffer, count);
                return count;
            }
            public void Dispose() { lock (sync) { isDisposed = true; System.Threading.Monitor.PulseAll(sync); } }
        }

        /// <summary>
        /// A song that is still being downloaded sounds as the whole file does, from the place it is played from; where
        /// the download is behind it is silent and stands still, and then goes on from there. Heard through a
        /// mixer the test reads, as the outputs of BassWASAPI and BassASIO are.
        /// </summary>
        [Test]
        public void ASongIsPlayedAsItIsDownloaded()
        {
            const double from = 7.25;
            var bytes = File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/song_select/bgm.ogg");
            var engine = AudioEngine.EnsureInstance();
            var type = typeof(AudioEngine);
            var old = (engine.Backend, engine.Mixer, engine.MixingMatrix);
            int before = NativeAudioSample.LiveStreams;
            int mixer = ManagedBass.Mix.BassMix.CreateMixerStream(44100, 2,
                ManagedBass.BassFlags.Decode | ManagedBass.BassFlags.Float | ManagedBass.BassFlags.MixerNonStop);
            type.GetProperty("Backend").SetValue(engine, AudioBackend.BassWASAPI);
            type.GetProperty("Mixer").SetValue(engine, mixer);
            type.GetProperty("MixingMatrix").SetValue(engine, AudioEngine.CreateMixingMatrix(2));
            float[] Hear(double seconds)
            {
                var heard = new float[(int)(seconds * 44100) * 2];
                ManagedBass.Bass.ChannelGetData(mixer, heard, heard.Length * 4);
                return heard;
            }
            try
            {
                float[] expected;
                using (var whole = new NativeAudioSample(bytes, engine, false)) { whole.Play(1, false, from); expected = Hear(0.3); }
                var file = new ComingFile(bytes, bytes.Length / 2);
                using (var sample = new NativeAudioSample(file, engine, AudioLevel.Unmeasured, engine.Generation))
                {
                    Assert.That(() => sample.Prepare(from), Is.True.After(5000, 10));
                    sample.Play(1, false, from);
                    var heard = Hear(0.3);
                    double apart = 0, loud = 0;
                    for (int i = 0; i < heard.Length; i++) { apart += System.Math.Abs(heard[i] - expected[i]); loud += System.Math.Abs(expected[i]); }
                    Assert.That(loud, Is.GreaterThan(1));
                    Assert.That(apart / loud, Is.LessThan(0.01));
                    Assert.That(sample.Position, Is.EqualTo(from + 0.3).Within(0.01));

                    for (int i = 0; i < 600 && !sample.IsWaiting; i++) { Hear(0.1); System.Threading.Thread.Sleep(5); }
                    Assert.That(sample.IsWaiting && sample.Playing, Is.True);
                    double at = sample.Position;
                    Hear(0.5);
                    Assert.That(sample.Position, Is.EqualTo(at));
                    Assert.That(sample.Prepare(sample.Length - 1), Is.False);
                    file.Come();
                    Assert.That(() => { Hear(0.1); return sample.Position; }, Is.GreaterThan(at + 1).After(5000, 20));

                    sample.Play(1, false, sample.Length - 0.5);
                    Assert.That(() => { Hear(0.1); return sample.Playing; }, Is.False.After(5000, 20), "It ends with the file.");
                }
            }
            finally
            {
                type.GetProperty("Backend").SetValue(engine, old.Backend);
                type.GetProperty("Mixer").SetValue(engine, old.Mixer);
                type.GetProperty("MixingMatrix").SetValue(engine, old.MixingMatrix);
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

            // The level a server gives for its song stands in for the measurement.
            var served = new AudioLevel(0.5f, -30);
            using var online = new NativeAudioSample(Wav(pcm, rate), AudioEngine.EnsureInstance(), level: served);
            Assert.That(online.Level, Is.EqualTo(served));
        }

        static byte[] Wav(short[] stereo, int rate)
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
    }
}
