using System;
using System.Collections.Generic;

namespace OurTaiko
{
    /// <summary>
    /// A QR code (ISO/IEC 18004 Model 2) of a short piece of bytes, such as the address a phone
    /// opens to authorize a sign-in: byte mode, error correction level M, the smallest of
    /// versions 1 to 9 that holds it (up to 180 bytes). Modules[y, x] is true where the code is dark;
    /// the quiet zone around it is the drawer's to leave (four modules).
    /// </summary>
    public sealed class QrCode
    {
        public const int MaximumBytes = 180;

        public readonly int Version, Size, Mask;
        public readonly bool[,] Modules;

        /// <summary>Level M's error correction codewords per block and its number of blocks, by version.</summary>
        static readonly int[] EccPerBlock = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22 };
        static readonly int[] BlockCount = { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5 };

        readonly bool[,] function;

        public static QrCode Encode(string text) => Encode(System.Text.Encoding.UTF8.GetBytes(text ?? ""));

        /// <summary>The code of these bytes; throws ArgumentException for more than version 9 holds.</summary>
        public static QrCode Encode(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            for (int version = 1; version <= 9; version++)
                // Mode (4 bits) and count (8 bits) come before the bytes.
                if (bytes.Length * 8 + 12 <= DataCodewords(version) * 8) return new QrCode(version, bytes);
            throw new ArgumentException("Too long for a QR code of version 9 at level M: " + bytes.Length + " bytes");
        }

        QrCode(int version, byte[] bytes)
        {
            Version = version;
            Size = version * 4 + 17;
            Modules = new bool[Size, Size];
            function = new bool[Size, Size];
            DrawFunctionPatterns();
            DrawCodewords(Interleave(DataOf(bytes)));
            int best = 0, least = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(mask);
                DrawFormat(mask);
                int penalty = Penalty();
                if (penalty < least) { least = penalty; best = mask; }
                // The mask is its own undoing.
                ApplyMask(mask);
            }
            Mask = best;
            ApplyMask(best);
            DrawFormat(best);
        }

        /// <summary>
        /// A version's codewords, data and error correction together: the modules its function patterns
        /// leave, in bytes.
        /// </summary>
        static int RawCodewords(int version)
        {
            int modules = (16 * version + 128) * version + 64;
            if (version >= 2)
            {
                int align = version / 7 + 2;
                modules -= (25 * align - 10) * align - 55;
                if (version >= 7) modules -= 36;
            }
            return modules / 8;
        }

        public static int DataCodewords(int version) => RawCodewords(version) - EccPerBlock[version] * BlockCount[version];

        /// <summary>The data codewords: mode, count, the bytes, a terminator, then the two pad bytes in turn.</summary>
        byte[] DataOf(byte[] bytes)
        {
            var bits = new List<bool>();
            void Append(int value, int count)
            {
                for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
            }
            Append(4, 4);
            Append(bytes.Length, 8);
            foreach (byte b in bytes) Append(b, 8);
            int capacity = DataCodewords(Version) * 8;
            Append(0, Math.Min(4, capacity - bits.Count));
            Append(0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) Append(pad, 8);
            var data = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++)
                if (bits[i]) data[i >> 3] |= (byte)(1 << (7 - (i & 7)));
            return data;
        }

        /// <summary>
        /// Splits the data into the version's blocks (the later ones a codeword longer), gives each
        /// its error correction and takes the codewords column by column: data first, then
        /// correction.
        /// </summary>
        byte[] Interleave(byte[] data)
        {
            int blocks = BlockCount[Version], ecc = EccPerBlock[Version], raw = RawCodewords(Version);
            int shortBlocks = blocks - raw % blocks, shortData = raw / blocks - ecc;
            var divisor = Divisor(ecc);
            var parts = new byte[blocks][];
            var corrections = new byte[blocks][];
            for (int i = 0, at = 0; i < blocks; i++)
            {
                parts[i] = new byte[shortData + (i < shortBlocks ? 0 : 1)];
                Array.Copy(data, at, parts[i], 0, parts[i].Length);
                at += parts[i].Length;
                corrections[i] = Remainder(parts[i], divisor);
            }
            var result = new byte[raw];
            int next = 0;
            for (int column = 0; column <= shortData; column++)
                for (int i = 0; i < blocks; i++)
                    if (column < parts[i].Length) result[next++] = parts[i][column];
            for (int column = 0; column < ecc; column++)
                for (int i = 0; i < blocks; i++) result[next++] = corrections[i][column];
            return result;
        }

        /// <summary>
        /// The product of two field elements. Reed-Solomon over GF(2^8) with the polynomial
        /// x^8 + x^4 + x^3 + x^2 + 1.
        /// </summary>
        static byte Multiply(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        /// <summary>The Reed-Solomon generator polynomial for `degree` correction codewords, without its leading 1.</summary>
        static byte[] Divisor(int degree)
        {
            var result = new byte[degree];
            result[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    result[j] = Multiply(result[j], root);
                    if (j + 1 < degree) result[j] ^= result[j + 1];
                }
                root = Multiply(root, 2);
            }
            return result;
        }

        /// <summary>A block's error correction codewords: what its data leaves when divided by the divisor.</summary>
        static byte[] Remainder(byte[] data, byte[] divisor)
        {
            var result = new byte[divisor.Length];
            foreach (byte b in data)
            {
                int factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (int i = 0; i < result.Length; i++) result[i] ^= Multiply(divisor[i], factor);
            }
            return result;
        }

        /// <summary>A module of a function pattern: the codewords and the masks leave it alone.</summary>
        void Set(int x, int y, bool dark)
        {
            Modules[y, x] = dark;
            function[y, x] = true;
        }

        /// <summary>The timing patterns, the finders, the alignment patterns and the places of the format and the version.</summary>
        void DrawFunctionPatterns()
        {
            for (int i = 0; i < Size; i++)
            {
                Set(6, i, i % 2 == 0);
                Set(i, 6, i % 2 == 0);
            }
            DrawFinder(3, 3);
            DrawFinder(Size - 4, 3);
            DrawFinder(3, Size - 4);
            int[] positions = AlignmentPositions();
            for (int i = 0; i < positions.Length; i++)
                for (int j = 0; j < positions.Length; j++)
                {
                    // The three corners hold the finders.
                    bool corner = (i == 0 && j == 0) || (i == 0 && j == positions.Length - 1) || (i == positions.Length - 1 && j == 0);
                    if (corner) continue;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            Set(positions[i] + dx, positions[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
            // The places of the format and the version are kept; their bits come with the mask.
            DrawFormat(0);
            DrawVersion();
        }

        /// <summary>A finder with its light border, centred at (x, y).</summary>
        void DrawFinder(int x, int y)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int distance = Math.Max(Math.Abs(dx), Math.Abs(dy)), xx = x + dx, yy = y + dy;
                    if (xx >= 0 && xx < Size && yy >= 0 && yy < Size) Set(xx, yy, distance != 2 && distance != 4);
                }
        }

        /// <summary>The centres of the alignment patterns along either axis; none in version 1.</summary>
        int[] AlignmentPositions()
        {
            if (Version == 1) return new int[0];
            int count = Version / 7 + 2;
            int step = (Version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
            var result = new int[count];
            result[0] = 6;
            for (int i = count - 1, position = Size - 7; i >= 1; i--, position -= step) result[i] = position;
            return result;
        }

        /// <summary>The format: level M (00) and the mask, with their ten check bits, written twice.</summary>
        void DrawFormat(int mask)
        {
            int data = mask, remainder = data;
            for (int i = 0; i < 10; i++) remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);
            int bits = ((data << 10) | remainder) ^ 0x5412;
            bool Bit(int i) => ((bits >> i) & 1) != 0;
            for (int i = 0; i <= 5; i++) Set(8, i, Bit(i));
            Set(8, 7, Bit(6));
            Set(8, 8, Bit(7));
            Set(7, 8, Bit(8));
            for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
            for (int i = 0; i < 8; i++) Set(Size - 1 - i, 8, Bit(i));
            for (int i = 8; i < 15; i++) Set(8, Size - 15 + i, Bit(i));
            Set(8, Size - 8, true);
        }

        /// <summary>From version 7 the version is written beside two of the finders, with twelve check bits.</summary>
        void DrawVersion()
        {
            if (Version < 7) return;
            int remainder = Version;
            for (int i = 0; i < 12; i++) remainder = (remainder << 1) ^ ((remainder >> 11) * 0x1F25);
            int bits = (Version << 12) | remainder;
            for (int i = 0; i < 18; i++)
            {
                bool dark = ((bits >> i) & 1) != 0;
                int a = Size - 11 + i % 3, b = i / 3;
                Set(a, b, dark);
                Set(b, a, dark);
            }
        }

        /// <summary>
        /// The codewords' bits go up and down the columns in pairs from the right, past whatever is
        /// a function pattern; the column of the vertical timing pattern is skipped.
        /// </summary>
        void DrawCodewords(byte[] codewords)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vertical = 0; vertical < Size; vertical++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? Size - 1 - vertical : vertical;
                        if (function[y, x] || i >= codewords.Length * 8) continue;
                        Modules[y, x] = ((codewords[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
            }
        }

        /// <summary>Whether mask pattern 0 to 7 flips the module at (x, y).</summary>
        public static bool Masked(int mask, int x, int y) => mask switch
        {
            0 => (x + y) % 2 == 0,
            1 => y % 2 == 0,
            2 => x % 3 == 0,
            3 => (x + y) % 3 == 0,
            4 => (x / 3 + y / 2) % 2 == 0,
            5 => x * y % 2 + x * y % 3 == 0,
            6 => (x * y % 2 + x * y % 3) % 2 == 0,
            7 => ((x + y) % 2 + x * y % 3) % 2 == 0,
            _ => throw new ArgumentOutOfRangeException(nameof(mask)),
        };

        void ApplyMask(int mask)
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    if (!function[y, x] && Masked(mask, x, y)) Modules[y, x] = !Modules[y, x];
        }

        /// <summary>
        /// The standard's four penalties: runs of one colour, 2x2 blocks, finder look-alikes and
        /// an uneven share of dark modules. A reader takes any mask; this picks the easiest to read.
        /// </summary>
        int Penalty()
        {
            int result = 0;
            for (int line = 0; line < Size; line++)
                for (int direction = 0; direction < 2; direction++)
                {
                    int run = 0;
                    bool colour = false;
                    int history = 0;
                    for (int i = 0; i < Size; i++)
                    {
                        bool dark = direction == 0 ? Modules[line, i] : Modules[i, line];
                        if (i > 0 && dark == colour) run++;
                        else { if (run >= 5) result += run - 2; run = 1; colour = dark; }
                        // 1011101 with four light modules on either side.
                        history = ((history << 1) | (dark ? 1 : 0)) & 0x7FF;
                        if (i >= 10 && (history == 0x5D0 || history == 0x05D)) result += 40;
                    }
                    if (run >= 5) result += run - 2;
                }
            int darkCount = 0;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    bool dark = Modules[y, x];
                    if (dark) darkCount++;
                    if (x + 1 < Size && y + 1 < Size && dark == Modules[y, x + 1] && dark == Modules[y + 1, x] && dark == Modules[y + 1, x + 1])
                        result += 3;
                }
            int total = Size * Size;
            int steps = (Math.Abs(darkCount * 20 - total * 10) + total - 1) / total - 1;
            return result + Math.Max(0, steps) * 10;
        }
    }
}
