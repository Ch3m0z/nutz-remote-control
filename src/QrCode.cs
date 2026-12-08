// Generador de códigos QR mínimo (modo byte, corrección M, versiones 1-10).
// Basado en el algoritmo público de Project Nayuki (licencia MIT).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace NutzRemote
{
    sealed class QrCode
    {
        static readonly int[] EccPerBlock = { 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 }; // nivel M, v1..v10
        static readonly int[] NumBlocks = { 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };

        public readonly int Size;
        readonly int version;
        readonly bool[,] modules;    // [y, x]
        readonly bool[,] isFunction;

        public bool this[int x, int y] { get { return modules[y, x]; } }

        public static QrCode Encode(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            for (int v = 1; v <= 10; v++)
            {
                int cap = NumDataCodewords(v) * 8;
                int used = 4 + (v < 10 ? 8 : 16) + data.Length * 8;
                if (used <= cap) return new QrCode(v, data);
            }
            throw new ArgumentException("Texto demasiado largo para el QR");
        }

        QrCode(int ver, byte[] data)
        {
            version = ver;
            Size = ver * 4 + 17;
            modules = new bool[Size, Size];
            isFunction = new bool[Size, Size];

            // Bits de datos
            var bits = new List<bool>();
            AppendBits(bits, 4, 4);
            AppendBits(bits, data.Length, ver < 10 ? 8 : 16);
            foreach (byte b in data) AppendBits(bits, b, 8);
            int cap = NumDataCodewords(ver) * 8;
            AppendBits(bits, 0, Math.Min(4, cap - bits.Count));
            AppendBits(bits, 0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < cap; pad ^= 0xEC ^ 0x11) AppendBits(bits, pad, 8);
            var codewords = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) codewords[i >> 3] |= (byte)(1 << (7 - (i & 7)));

            DrawFunctionPatterns();
            DrawCodewords(AddEccAndInterleave(codewords));

            // Elegir la mejor máscara
            int best = 0, minPenalty = int.MaxValue;
            for (int m = 0; m < 8; m++)
            {
                ApplyMask(m); DrawFormatBits(m);
                int p = Penalty();
                if (p < minPenalty) { minPenalty = p; best = m; }
                ApplyMask(m); // deshacer (XOR)
            }
            ApplyMask(best); DrawFormatBits(best);
        }

        static void AppendBits(List<bool> bits, int val, int len)
        {
            for (int i = len - 1; i >= 0; i--) bits.Add(((val >> i) & 1) != 0);
        }

        static int NumRawDataModules(int ver)
        {
            int r = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int na = ver / 7 + 2;
                r -= (25 * na - 10) * na - 55;
                if (ver >= 7) r -= 36;
            }
            return r;
        }

        static int NumDataCodewords(int ver)
        {
            return NumRawDataModules(ver) / 8 - EccPerBlock[ver - 1] * NumBlocks[ver - 1];
        }

        void SetF(int x, int y, bool dark) { modules[y, x] = dark; isFunction[y, x] = true; }

        void DrawFunctionPatterns()
        {
            for (int i = 0; i < Size; i++) { SetF(6, i, i % 2 == 0); SetF(i, 6, i % 2 == 0); }
            DrawFinder(3, 3); DrawFinder(Size - 4, 3); DrawFinder(3, Size - 4);
            int[] pos = AlignmentPositions();
            int n = pos.Length;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    if (!(i == 0 && j == 0 || i == 0 && j == n - 1 || i == n - 1 && j == 0))
                        for (int dy = -2; dy <= 2; dy++)
                            for (int dx = -2; dx <= 2; dx++)
                                SetF(pos[i] + dx, pos[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            DrawFormatBits(0);
            if (version >= 7)
            {
                int rem = version;
                for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                int vbits = version << 12 | rem;
                for (int i = 0; i < 18; i++)
                {
                    bool bit = ((vbits >> i) & 1) != 0;
                    int a = Size - 11 + i % 3, b = i / 3;
                    SetF(a, b, bit); SetF(b, a, bit);
                }
            }
        }

        void DrawFinder(int x, int y)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy)), xx = x + dx, yy = y + dy;
                    if (xx >= 0 && xx < Size && yy >= 0 && yy < Size) SetF(xx, yy, d != 2 && d != 4);
                }
        }

        int[] AlignmentPositions()
        {
            if (version == 1) return new int[0];
            int na = version / 7 + 2;
            int step = (version * 8 + na * 3 + 5) / (na * 4 - 4) * 2;
            var r = new int[na];
            r[0] = 6;
            for (int i = na - 1, pos = Size - 7; i >= 1; i--, pos -= step) r[i] = pos;
            return r;
        }

        void DrawFormatBits(int mask)
        {
            int data = 0 << 3 | mask; // nivel M = 0
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = (data << 10 | rem) ^ 0x5412;
            for (int i = 0; i <= 5; i++) SetF(8, i, Bit(bits, i));
            SetF(8, 7, Bit(bits, 6)); SetF(8, 8, Bit(bits, 7)); SetF(7, 8, Bit(bits, 8));
            for (int i = 9; i < 15; i++) SetF(14 - i, 8, Bit(bits, i));
            for (int i = 0; i < 8; i++) SetF(Size - 1 - i, 8, Bit(bits, i));
            for (int i = 8; i < 15; i++) SetF(8, Size - 15 + i, Bit(bits, i));
            SetF(8, Size - 8, true);
        }

        static bool Bit(int x, int i) { return ((x >> i) & 1) != 0; }

        byte[] AddEccAndInterleave(byte[] data)
        {
            int nb = NumBlocks[version - 1], eccLen = EccPerBlock[version - 1];
            int raw = NumRawDataModules(version) / 8;
            int numShort = nb - raw % nb, shortLen = raw / nb;
            byte[] div = RsDivisor(eccLen);
            var blocks = new byte[nb][];
            for (int i = 0, k = 0; i < nb; i++)
            {
                int len = shortLen - eccLen + (i < numShort ? 0 : 1);
                var dat = new byte[len];
                Array.Copy(data, k, dat, 0, len);
                k += len;
                var block = new byte[shortLen + 1];
                Array.Copy(dat, block, len);
                byte[] ecc = RsRemainder(dat, div);
                Array.Copy(ecc, 0, block, block.Length - eccLen, eccLen);
                blocks[i] = block;
            }
            var result = new byte[raw];
            for (int i = 0, k = 0; i < blocks[0].Length; i++)
                for (int j = 0; j < nb; j++)
                    if (i != shortLen - eccLen || j >= numShort) result[k++] = blocks[j][i];
            return result;
        }

        static byte[] RsDivisor(int degree)
        {
            var r = new byte[degree];
            r[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    r[j] = (byte)GfMul(r[j], root);
                    if (j + 1 < degree) r[j] ^= r[j + 1];
                }
                root = GfMul(root, 2);
            }
            return r;
        }

        static byte[] RsRemainder(byte[] data, byte[] div)
        {
            var r = new byte[div.Length];
            foreach (byte b in data)
            {
                int f = b ^ r[0];
                Array.Copy(r, 1, r, 0, r.Length - 1);
                r[r.Length - 1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= (byte)GfMul(div[i], f);
            }
            return r;
        }

        static int GfMul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z & 0xFF;
        }

        void DrawCodewords(byte[] data)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < Size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? Size - 1 - vert : vert;
                        if (!isFunction[y, x] && i < data.Length * 8)
                        {
                            modules[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                            i++;
                        }
                    }
            }
        }

        void ApplyMask(int m)
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    if (isFunction[y, x]) continue;
                    bool inv;
                    switch (m)
                    {
                        case 0: inv = (x + y) % 2 == 0; break;
                        case 1: inv = y % 2 == 0; break;
                        case 2: inv = x % 3 == 0; break;
                        case 3: inv = (x + y) % 3 == 0; break;
                        case 4: inv = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: inv = x * y % 2 + x * y % 3 == 0; break;
                        case 6: inv = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: inv = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (inv) modules[y, x] = !modules[y, x];
                }
        }

        // Penalización simplificada (rachas, bloques 2x2 y balance)
        int Penalty()
        {
            int p = 0, dark = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < Size; a++)
                {
                    int run = 1;
                    for (int b = 1; b < Size; b++)
                    {
                        bool cur = pass == 0 ? modules[a, b] : modules[b, a];
                        bool prev = pass == 0 ? modules[a, b - 1] : modules[b - 1, a];
                        if (cur == prev) { run++; if (run == 5) p += 3; else if (run > 5) p++; }
                        else run = 1;
                    }
                }
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    if (modules[y, x]) dark++;
                    if (x < Size - 1 && y < Size - 1)
                    {
                        bool c = modules[y, x];
                        if (c == modules[y, x + 1] && c == modules[y + 1, x] && c == modules[y + 1, x + 1]) p += 3;
                    }
                }
            int total = Size * Size;
            int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            return p + Math.Max(0, k) * 10;
        }

        public Bitmap ToBitmap(int scale, int border, Color fg, Color bg)
        {
            int dim = (Size + border * 2) * scale;
            var bmp = new Bitmap(dim, dim);
            using (var g = Graphics.FromImage(bmp))
            using (var b = new SolidBrush(fg))
            {
                g.Clear(bg);
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                        if (modules[y, x]) g.FillRectangle(b, (x + border) * scale, (y + border) * scale, scale, scale);
            }
            return bmp;
        }
    }
}
