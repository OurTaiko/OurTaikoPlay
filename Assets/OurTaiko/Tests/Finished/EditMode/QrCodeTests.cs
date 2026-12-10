using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// QrCode's codes are read back here the way a reader does, from the standard's own tables
    /// rather than the encoder's: the format beside the finder, the mask taken off, the codewords
    /// along their path, each block's error correction checked, and the bytes they carry. (The
    /// same codes were also read by macOS's own detector when the encoder was written.)
    /// </summary>
    public sealed class QrCodeTests
    {
        /// <summary>
        /// Level M, versions 1 to 9: codewords in all; the two below are correction codewords per
        /// block, and blocks.
        /// </summary>
        static readonly int[] Total = { 0, 26, 44, 70, 100, 134, 172, 196, 242, 292 };
        static readonly int[] Correction = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22 };
        static readonly int[] Blocks = { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5 };
        static readonly int[][] Alignment =
        {
            null, new int[0], new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 }, new[] { 6, 34 },
            new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 },
        };

        [TestCase("A", 1)]
        [TestCase("https://sso.ourtaiko.org/game/authorize/?code=ABCDEFGH", 4)]
        [TestCase("太鼓の達人 ドン！", 2)]
        public void ATextIsReadBackFromItsCode(string text, int version)
        {
            var code = QrCode.Encode(text);
            Assert.That(code.Version, Is.EqualTo(version), "the smallest version that holds it");
            Assert.That(code.Size, Is.EqualTo(version * 4 + 17));
            Assert.That(Read(code), Is.EqualTo(Encoding.UTF8.GetBytes(text)));
        }

        [Test]
        public void EveryVersionUpToNineIsReadBack()
        {
            var random = new System.Random(7);
            for (int version = 1; version <= 9; version++)
            {
                // The longest a version holds: its data codewords less the mode and the count.
                var bytes = new byte[QrCode.DataCodewords(version) - 2];
                random.NextBytes(bytes);
                var code = QrCode.Encode(bytes);
                Assert.That(code.Version, Is.EqualTo(version));
                Assert.That(Read(code), Is.EqualTo(bytes), "version " + version);
            }
            Assert.That(QrCode.DataCodewords(9) - 2, Is.EqualTo(QrCode.MaximumBytes));
            Assert.Throws<ArgumentException>(() => QrCode.Encode(new byte[QrCode.MaximumBytes + 1]));
        }

        [Test]
        public void TheFindersAndTimingAreWhereAReaderLooks()
        {
            var code = QrCode.Encode("https://sso.ourtaiko.org/game/authorize/?code=ABCDEFGH");
            int n = code.Size;
            foreach (var (x, y) in new[] { (0, 0), (n - 7, 0), (0, n - 7) })
                for (int dy = 0; dy < 7; dy++)
                    for (int dx = 0; dx < 7; dx++)
                    {
                        bool ring = dx == 0 || dx == 6 || dy == 0 || dy == 6, core = dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4;
                        Assert.That(code.Modules[y + dy, x + dx], Is.EqualTo(ring || core), $"finder at {x},{y}: {dx},{dy}");
                    }
            for (int i = 8; i < n - 8; i++)
            {
                Assert.That(code.Modules[6, i], Is.EqualTo(i % 2 == 0));
                Assert.That(code.Modules[i, 6], Is.EqualTo(i % 2 == 0));
            }
            Assert.That(code.Modules[n - 8, 8], Is.True, "the dark module");
        }

        /// <summary>
        /// The bytes a code carries, read as the class comment says; asserts the format's check bits,
        /// level M, the mask and each block's error correction on the way.
        /// </summary>
        static byte[] Read(QrCode code)
        {
            int n = code.Size, version = (n - 17) / 4;
            bool At(int x, int y) => code.Modules[y, x];

            // The format, most significant bit first along the first copy.
            var places = new List<(int X, int Y)>();
            for (int i = 0; i <= 5; i++) places.Add((8, i));
            places.Add((8, 7)); places.Add((8, 8)); places.Add((7, 8));
            for (int i = 9; i < 15; i++) places.Add((14 - i, 8));
            int format = 0;
            for (int i = 0; i < 15; i++) if (At(places[i].X, places[i].Y)) format |= 1 << i;
            format ^= 0x5412;
            int data = format >> 10, remainder = data;
            for (int i = 0; i < 10; i++) remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);
            Assert.That(format & 0x3FF, Is.EqualTo(remainder & 0x3FF), "the format's check bits");
            Assert.That(data >> 3, Is.EqualTo(0), "level M");
            int mask = data & 7;
            Assert.That(mask, Is.EqualTo(code.Mask));
            // The second copy says the same.
            for (int i = 0; i < 8; i++) Assert.That(At(n - 1 - i, 8), Is.EqualTo(At(places[i].X, places[i].Y)));
            for (int i = 8; i < 15; i++) Assert.That(At(8, n - 15 + i), Is.EqualTo(At(places[i].X, places[i].Y)));

            var function = new bool[n, n];
            void Mark(int x, int y, int width, int height)
            {
                for (int yy = y; yy < y + height; yy++)
                    for (int xx = x; xx < x + width; xx++)
                        if (xx >= 0 && xx < n && yy >= 0 && yy < n) function[yy, xx] = true;
            }
            Mark(0, 0, 9, 9); Mark(n - 8, 0, 8, 9); Mark(0, n - 8, 9, 8);
            Mark(6, 0, 1, n); Mark(0, 6, n, 1);
            var centres = Alignment[version];
            for (int i = 0; i < centres.Length; i++)
                for (int j = 0; j < centres.Length; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == centres.Length - 1) || (i == centres.Length - 1 && j == 0)) continue;
                    Mark(centres[i] - 2, centres[j] - 2, 5, 5);
                }
            if (version >= 7) { Mark(n - 11, 0, 3, 6); Mark(0, n - 11, 6, 3); }

            var bits = new List<bool>();
            for (int right = n - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int step = 0; step < n; step++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? n - 1 - step : step;
                        if (!function[y, x]) bits.Add(At(x, y) ^ QrCode.Masked(mask, x, y));
                    }
            }
            var raw = new byte[Total[version]];
            Assert.That(bits.Count, Is.GreaterThanOrEqualTo(raw.Length * 8));
            for (int i = 0; i < raw.Length * 8; i++) if (bits[i]) raw[i >> 3] |= (byte)(1 << (7 - (i & 7)));

            // The blocks apart again: data column by column (the later blocks a codeword longer),
            // then the correction.
            int blocks = Blocks[version], ecc = Correction[version];
            int shortData = Total[version] / blocks - ecc, longBlocks = Total[version] % blocks;
            var parts = Enumerable.Range(0, blocks).Select(i => new List<byte>()).ToArray();
            int at = 0;
            for (int column = 0; column <= shortData; column++)
                for (int i = 0; i < blocks; i++)
                    if (column < shortData || i >= blocks - longBlocks) parts[i].Add(raw[at++]);
            var dataLengths = parts.Select(p => p.Count).ToArray();
            for (int column = 0; column < ecc; column++)
                for (int i = 0; i < blocks; i++) parts[i].Add(raw[at++]);
            Assert.That(at, Is.EqualTo(raw.Length));
            foreach (var part in parts)
                for (int i = 0; i < ecc; i++)
                    Assert.That(Evaluate(part, Power(i)), Is.EqualTo(0), "a block's error correction");

            var stream = new List<bool>();
            for (int i = 0; i < blocks; i++)
                foreach (byte b in parts[i].Take(dataLengths[i]))
                    for (int bit = 7; bit >= 0; bit--) stream.Add(((b >> bit) & 1) != 0);
            int Take(int start, int count)
            {
                int value = 0;
                for (int i = 0; i < count; i++) value = (value << 1) | (stream[start + i] ? 1 : 0);
                return value;
            }
            Assert.That(Take(0, 4), Is.EqualTo(4), "byte mode");
            int length = Take(4, 8);
            return Enumerable.Range(0, length).Select(i => (byte)Take(12 + i * 8, 8)).ToArray();
        }

        /// <summary>The product in GF(2^8) over x^8 + x^4 + x^3 + x^2 + 1.</summary>
        static int Times(int a, int b)
        {
            int product = 0;
            for (; b != 0; b >>= 1)
            {
                if ((b & 1) != 0) product ^= a;
                a <<= 1;
                if ((a & 0x100) != 0) a ^= 0x11D;
            }
            return product;
        }

        static int Power(int exponent)
        {
            int value = 1;
            for (int i = 0; i < exponent; i++) value = Times(value, 2);
            return value;
        }

        /// <summary>A block as a polynomial, its first codeword the highest term, at x.</summary>
        static int Evaluate(IEnumerable<byte> block, int x)
        {
            int value = 0;
            foreach (byte b in block) value = Times(value, x) ^ b;
            return value;
        }
    }
}
