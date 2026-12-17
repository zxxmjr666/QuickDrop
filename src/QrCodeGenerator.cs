using System;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace QuickDrop
{
    /// <summary>
    /// Self-contained ISO/IEC 18004 QR Code (Byte mode, ECC Level L, Versions 1..6) encoder for LAN URLs.
    /// Zero external dependencies.
    /// </summary>
    public static class QrCodeGenerator
    {
        // Total data codewords and ECC codewords per block (Single block for Level L in Versions 1..5, 2 blocks for V6)
        private static readonly int[] DataCodewordsL = { 0, 19, 34, 55, 80, 108, 136 };
        private static readonly int[] EccPerBlockL   = { 0,  7, 10, 15, 20,  26,  18 };
        private static readonly int[] NumBlocksL     = { 0,  1,  1,  1,  1,   1,   2 };
        private static readonly int[][] AlignCenters = {
            null,
            new int[0],
            new[] { 6, 18 },
            new[] { 6, 22 },
            new[] { 6, 26 },
            new[] { 6, 30 },
            new[] { 6, 34 }
        };

        public static DrawingImage CreateQrDrawing(string text)
        {
            bool[,] modules = Encode(text ?? "");
            int size = modules.GetLength(0);
            int quiet = 3;
            int total = size + quiet * 2;

            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(
                Brushes.White,
                null,
                new RectangleGeometry(new Rect(0, 0, total, total))));

            var blackGeo = new StreamGeometry();
            using (var ctx = blackGeo.Open())
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        if (modules[y, x])
                        {
                            double rx = x + quiet;
                            double ry = y + quiet;
                            ctx.BeginFigure(new Point(rx, ry), true, true);
                            ctx.LineTo(new Point(rx + 1, ry), false, false);
                            ctx.LineTo(new Point(rx + 1, ry + 1), false, false);
                            ctx.LineTo(new Point(rx, ry + 1), false, false);
                        }
                    }
                }
            }
            blackGeo.Freeze();
            group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(17, 24, 39)), null, blackGeo));
            group.Freeze();
            var img = new DrawingImage(group);
            img.Freeze();
            return img;
        }

        public static bool[,] Encode(string text)
        {
            byte[] payload = Encoding.UTF8.GetBytes(text);
            int ver = 1;
            while (ver <= 6 && payload.Length + 2 > DataCodewordsL[ver])
                ver++;
            if (ver > 6)
            {
                // Truncate safely if unexpectedly long
                ver = 6;
                Array.Resize(ref payload, DataCodewordsL[6] - 3);
            }

            int dataCap = DataCodewordsL[ver];
            byte[] dataBits = new byte[dataCap * 8];
            int bitPos = 0;

            AppendBits(dataBits, ref bitPos, 0x4, 4); // Byte mode = 0100
            AppendBits(dataBits, ref bitPos, payload.Length, 8); // 8-bit char count for V1..9
            foreach (byte b in payload)
                AppendBits(dataBits, ref bitPos, b, 8);

            // Terminator up to 4 bits
            int rem = dataBits.Length - bitPos;
            AppendBits(dataBits, ref bitPos, 0, Math.Min(4, rem));
            while (bitPos % 8 != 0)
                AppendBits(dataBits, ref bitPos, 0, 1);

            byte[] dataBytes = new byte[dataCap];
            for (int i = 0; i < bitPos / 8; i++)
            {
                int val = 0;
                for (int j = 0; j < 8; j++)
                    val = (val << 1) | dataBits[i * 8 + j];
                dataBytes[i] = (byte)val;
            }
            byte[] padBytes = { 0xEC, 0x11 };
            for (int i = bitPos / 8, p = 0; i < dataCap; i++, p++)
                dataBytes[i] = padBytes[p % 2];

            // Split blocks, compute Reed-Solomon ECC, and interleave
            int numBlocks = NumBlocksL[ver];
            int eccLen = EccPerBlockL[ver];
            int blockDataLen = dataCap / numBlocks;
            byte[][] dataBlocks = new byte[numBlocks][];
            byte[][] eccBlocks = new byte[numBlocks][];

            for (int b = 0; b < numBlocks; b++)
            {
                dataBlocks[b] = new byte[blockDataLen];
                Array.Copy(dataBytes, b * blockDataLen, dataBlocks[b], 0, blockDataLen);
                eccBlocks[b] = ComputeReedSolomon(dataBlocks[b], eccLen);
            }

            int totalCodewords = dataCap + numBlocks * eccLen;
            byte[] allCodewords = new byte[totalCodewords];
            int cwIdx = 0;
            for (int i = 0; i < blockDataLen; i++)
                for (int b = 0; b < numBlocks; b++)
                    allCodewords[cwIdx++] = dataBlocks[b][i];
            for (int i = 0; i < eccLen; i++)
                for (int b = 0; b < numBlocks; b++)
                    allCodewords[cwIdx++] = eccBlocks[b][i];

            int dim = 17 + 4 * ver;
            bool[,] modules = new bool[dim, dim];
            bool[,] isFunc = new bool[dim, dim];

            // Finder patterns + separators
            PlaceFinder(modules, isFunc, 0, 0, dim);
            PlaceFinder(modules, isFunc, dim - 7, 0, dim);
            PlaceFinder(modules, isFunc, 0, dim - 7, dim);

            // Timing patterns
            for (int i = 8; i < dim - 8; i++)
            {
                SetFunc(modules, isFunc, i, 6, i % 2 == 0);
                SetFunc(modules, isFunc, 6, i, i % 2 == 0);
            }

            // Alignment patterns
            int[] centers = AlignCenters[ver];
            for (int i = 0; i < centers.Length; i++)
            {
                for (int j = 0; j < centers.Length; j++)
                {
                    if ((i == 0 && j == 0) ||
                        (i == 0 && j == centers.Length - 1) ||
                        (i == centers.Length - 1 && j == 0))
                        continue;
                    PlaceAlignment(modules, isFunc, centers[i], centers[j]);
                }
            }

            // Reserve format info & dark module
            for (int i = 0; i <= 8; i++)
            {
                if (i != 6)
                {
                    isFunc[8, i] = true;
                    isFunc[i, 8] = true;
                }
            }
            for (int i = 0; i < 8; i++)
            {
                isFunc[8, dim - 1 - i] = true;
                isFunc[dim - 1 - i, 8] = true;
            }
            SetFunc(modules, isFunc, 8, dim - 8, true); // Dark module

            // Place data bits zig-zag upward/downward
            int totalBits = allCodewords.Length * 8;
            int bitCursor = 0;
            bool upward = true;
            for (int right = dim - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < dim; vert++)
                {
                    int y = upward ? (dim - 1 - vert) : vert;
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        if (!isFunc[y, x])
                        {
                            bool bit = false;
                            if (bitCursor < totalBits)
                            {
                                bit = ((allCodewords[bitCursor >> 3] >> (7 - (bitCursor & 7))) & 1) != 0;
                                bitCursor++;
                            }
                            modules[y, x] = bit;
                        }
                    }
                }
                upward = !upward;
            }

            // Apply Mask 0: (y + x) % 2 == 0
            for (int y = 0; y < dim; y++)
            {
                for (int x = 0; x < dim; x++)
                {
                    if (!isFunc[y, x] && ((y + x) % 2 == 0))
                        modules[y, x] = !modules[y, x];
                }
            }

            // Format bits for ECC Level L (01) + Mask 0 (000) => data = 01000 (8)
            // Precomputed BCH(15,5) XOR 0x5412 for Level L Mask 0 = 0x77C4
            int formatBits = 0x77C4;
            // First copy (around top-left finder): i=0 is LSB, i=14 is MSB
            for (int i = 0; i <= 5; i++) modules[i, 8] = GetLsbBit(formatBits, i);
            modules[7, 8] = GetLsbBit(formatBits, 6);
            modules[8, 8] = GetLsbBit(formatBits, 7);
            modules[8, 7] = GetLsbBit(formatBits, 8);
            for (int i = 9; i < 15; i++) modules[8, 14 - i] = GetLsbBit(formatBits, i);

            // Second copy (top-right horizontal + bottom-left vertical)
            for (int i = 0; i < 8; i++) modules[8, dim - 1 - i] = GetLsbBit(formatBits, i);
            for (int i = 8; i < 15; i++) modules[dim - 15 + i, 8] = GetLsbBit(formatBits, i);

            return modules;
        }

        private static bool GetLsbBit(int val, int bitIndex)
        {
            return ((val >> bitIndex) & 1) != 0;
        }

        private static void AppendBits(byte[] buf, ref int pos, int val, int len)
        {
            for (int i = len - 1; i >= 0; i--)
                buf[pos++] = (byte)((val >> i) & 1);
        }

        private static void SetFunc(bool[,] mod, bool[,] fn, int x, int y, bool dark)
        {
            mod[y, x] = dark;
            fn[y, x] = true;
        }

        private static void PlaceFinder(bool[,] mod, bool[,] fn, int left, int top, int dim)
        {
            for (int dy = -1; dy <= 7; dy++)
            {
                for (int dx = -1; dx <= 7; dx++)
                {
                    int x = left + dx, y = top + dy;
                    if (x < 0 || x >= dim || y < 0 || y >= dim) continue;
                    bool dark = (dx >= 0 && dx <= 6 && dy >= 0 && dy <= 6) &&
                                (dx == 0 || dx == 6 || dy == 0 || dy == 6 || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4));
                    SetFunc(mod, fn, x, y, dark);
                }
            }
        }

        private static void PlaceAlignment(bool[,] mod, bool[,] fn, int cx, int cy)
        {
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    SetFunc(mod, fn, cx + dx, cy + dy, dist != 1);
                }
            }
        }

        private static byte[] ComputeReedSolomon(byte[] data, int degree)
        {
            byte[] gen = new byte[degree];
            gen[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    gen[j] = GfMul(gen[j], (byte)root);
                    if (j + 1 < degree) gen[j] ^= gen[j + 1];
                }
                root = GfMul((byte)root, 0x02);
            }

            byte[] rem = new byte[degree];
            foreach (byte b in data)
            {
                byte factor = (byte)(b ^ rem[0]);
                Array.Copy(rem, 1, rem, 0, degree - 1);
                rem[degree - 1] = 0;
                for (int j = 0; j < degree; j++)
                    rem[j] ^= GfMul(gen[j], factor);
            }
            return rem;
        }

        private static byte GfMul(byte x, byte y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }
    }
}
