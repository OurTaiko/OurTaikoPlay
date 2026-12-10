using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A short song for the automatic offset (AutoOffset): a chart of 16 bars at 150 BPM on Oni and
    /// Easy, and audio with a hit (a click and a low thump) at every note of a chart. Made with one
    /// OFFSET and read with another, the two are that far apart.
    /// </summary>
    public static class ClickTrack
    {
        public const double Seconds = 30;
        static readonly string[] OniBars = { "1020100210201002,", "1000200010102000,", "1012001020010120,", "2010102010002010," };
        const string EasyBar = "1000100010001000,";

        public static string Tja(double offset)
        {
            string oni = string.Join("\n", Enumerable.Range(0, 16).Select(i => OniBars[i % OniBars.Length]));
            string easy = string.Join("\n", Enumerable.Repeat(EasyBar, 16));
            return $"TITLE:Click Track\nBPM:150\nWAVE:click.wav\nOFFSET:{offset.ToString(CultureInfo.InvariantCulture)}\n\n"
                + $"COURSE:Oni\nLEVEL:8\n#START\n{oni}\n#END\n\nCOURSE:Easy\nLEVEL:2\n#START\n{easy}\n#END\n";
        }

        /// <summary>The notes of Tja(offset), in seconds: a bar is 1.6 s, a sixteenth 0.1 s.</summary>
        public static List<double> Notes(double offset)
        {
            var times = new SortedSet<double>();
            for (int bar = 0; bar < 16; bar++)
                for (int i = 0; i < 16; i++)
                    if (OniBars[bar % OniBars.Length][i] != '0' || EasyBar[i] != '0')
                        times.Add(-offset + bar * 1.6 + i * 0.1);
            return times.ToList();
        }

        /// <summary>Mono samples at `rate`, a hit at each time over a faint noise bed.</summary>
        public static float[] Hits(int rate, IEnumerable<double> times, int seed = 1)
        {
            var random = new Random(seed);
            var pcm = new float[(int)(Seconds * rate)];
            for (int i = 0; i < pcm.Length; i++) pcm[i] = (float)(0.02 * (random.NextDouble() * 2 - 1));
            foreach (double time in times)
            {
                int start = (int)Math.Round(time * rate);
                for (int i = 0; i < rate / 5 && start + i < pcm.Length; i++)
                {
                    if (start + i < 0) continue;
                    double t = (double)i / rate;
                    pcm[start + i] += (float)(0.8 * (random.NextDouble() * 2 - 1) * Math.Exp(-t / 0.0003)
                        + 0.8 * Math.Sin(2 * Math.PI * 90 * t) * Math.Exp(-t / 0.06));
                }
            }
            return pcm;
        }

        /// <summary>The samples as a 16-bit stereo WAV file, both channels the same.</summary>
        public static byte[] Wav(float[] mono, int rate)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            int data = mono.Length * 4;
            writer.Write("RIFF".ToCharArray()); writer.Write(36 + data); writer.Write("WAVE".ToCharArray());
            writer.Write("fmt ".ToCharArray()); writer.Write(16); writer.Write((short)1); writer.Write((short)2);
            writer.Write(rate); writer.Write(rate * 4); writer.Write((short)4); writer.Write((short)16);
            writer.Write("data".ToCharArray()); writer.Write(data);
            foreach (float sample in mono)
            {
                short value = (short)Math.Round(Math.Clamp(sample, -1f, 1f) * short.MaxValue);
                writer.Write(value); writer.Write(value);
            }
            writer.Flush();
            return stream.ToArray();
        }
    }
}
