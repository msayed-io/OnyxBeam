using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace OnyxBeam
{
    /// مُولِّد QR (وضع البايت، تصحيح أخطاء M، الإصدارات 1..10). منقول حرفيا من مرجع بايثون المُختبَر.
    internal static class QrCode
    {
        static readonly int[] EcPer = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
        static readonly int[][] Groups =
        {
            null,
            new int[] { 1, 16, 0, 0 }, new int[] { 1, 28, 0, 0 }, new int[] { 1, 44, 0, 0 },
            new int[] { 2, 32, 0, 0 }, new int[] { 2, 43, 0, 0 }, new int[] { 4, 27, 0, 0 },
            new int[] { 4, 31, 0, 0 }, new int[] { 2, 38, 2, 39 }, new int[] { 3, 36, 2, 37 },
            new int[] { 4, 43, 1, 44 }
        };
        static readonly int[][] Align =
        {
            null,
            new int[0], new int[] { 6, 18 }, new int[] { 6, 22 }, new int[] { 6, 26 }, new int[] { 6, 30 },
            new int[] { 6, 34 }, new int[] { 6, 22, 38 }, new int[] { 6, 24, 42 }, new int[] { 6, 26, 46 },
            new int[] { 6, 28, 50 }
        };
        static readonly int[] Exp = new int[512];
        static readonly int[] Log = new int[256];

        static QrCode()
        {
            int x = 1;
            for (int i = 0; i < 255; i++)
            {
                Exp[i] = x;
                Log[x] = i;
                x <<= 1;
                if ((x & 0x100) != 0) x ^= 0x11d;
            }
            for (int i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
        }

        static int GMul(int a, int b)
        {
            if (a == 0 || b == 0) return 0;
            return Exp[Log[a] + Log[b]];
        }

        static int[] RsGen(int n)
        {
            int[] g = new int[] { 1 };
            for (int i = 0; i < n; i++)
            {
                int[] ng = new int[g.Length + 1];
                for (int j = 0; j < g.Length; j++)
                {
                    ng[j] ^= g[j];
                    ng[j + 1] ^= GMul(g[j], Exp[i]);
                }
                g = ng;
            }
            return g;
        }

        static int[] RsEc(int[] data, int n)
        {
            int[] g = RsGen(n);
            int[] res = new int[n];
            for (int k = 0; k < data.Length; k++)
            {
                int f = data[k] ^ res[0];
                for (int i = 0; i < n - 1; i++) res[i] = res[i + 1];
                res[n - 1] = 0;
                for (int i = 0; i < n; i++) res[i] ^= GMul(g[i + 1], f);
            }
            return res;
        }

        static int DataCw(int v)
        {
            int[] g = Groups[v];
            return g[0] * g[1] + g[2] * g[3];
        }

        static int PickVersion(int n)
        {
            for (int v = 1; v <= 10; v++)
            {
                int cap = DataCw(v) * 8 - 4 - (v < 10 ? 8 : 16);
                if (n * 8 <= cap) return v;
            }
            throw new ArgumentException("النص أطول من سعة الـ QR");
        }

        static void Put(List<int> bits, int val, int n)
        {
            for (int i = n - 1; i >= 0; i--) bits.Add((val >> i) & 1);
        }

        static int[] BuildCodewords(byte[] data, int v)
        {
            List<int> bits = new List<int>();
            Put(bits, 4, 4);
            Put(bits, data.Length, v < 10 ? 8 : 16);
            for (int i = 0; i < data.Length; i++) Put(bits, data[i], 8);
            int cap = DataCw(v) * 8;
            int t = Math.Min(4, cap - bits.Count);
            Put(bits, 0, t);
            while (bits.Count % 8 != 0) bits.Add(0);
            List<int> cw = new List<int>();
            for (int i = 0; i < bits.Count; i += 8)
            {
                int b = 0;
                for (int k = 0; k < 8; k++) b |= bits[i + k] << (7 - k);
                cw.Add(b);
            }
            int pad = 0;
            while (cw.Count < DataCw(v))
            {
                cw.Add(pad % 2 == 0 ? 0xEC : 0x11);
                pad++;
            }
            int ecn = EcPer[v];
            int[] g = Groups[v];
            List<int[]> blocks = new List<int[]>();
            List<int[]> ecs = new List<int[]>();
            int pos = 0;
            for (int gi = 0; gi < 2; gi++)
            {
                int cnt = g[gi * 2];
                int dl = g[gi * 2 + 1];
                for (int c = 0; c < cnt; c++)
                {
                    int[] blk = new int[dl];
                    for (int k = 0; k < dl; k++) blk[k] = cw[pos + k];
                    pos += dl;
                    blocks.Add(blk);
                    ecs.Add(RsEc(blk, ecn));
                }
            }
            List<int> outp = new List<int>();
            int mx = 0;
            for (int i = 0; i < blocks.Count; i++) if (blocks[i].Length > mx) mx = blocks[i].Length;
            for (int i = 0; i < mx; i++)
                for (int b = 0; b < blocks.Count; b++)
                    if (i < blocks[b].Length) outp.Add(blocks[b][i]);
            for (int i = 0; i < ecn; i++)
                for (int b = 0; b < ecs.Count; b++) outp.Add(ecs[b][i]);
            return outp.ToArray();
        }

        // ---------------- بناء المصفوفة ----------------
        sealed class Builder
        {
            public int Size;
            public int[,] Mod;
            public bool[,] Fn;

            public void SetF(int x, int y, bool d)
            {
                if (x >= 0 && x < Size && y >= 0 && y < Size)
                {
                    Mod[y, x] = d ? 1 : 0;
                    Fn[y, x] = true;
                }
            }

            static bool Bit(int bits, int i) { return ((bits >> i) & 1) == 1; }

            void P(int[,] t, int x, int y, bool d, bool mark)
            {
                t[y, x] = d ? 1 : 0;
                if (mark) Fn[y, x] = true;
            }

            public void Fmt(int[,] t, int mask, bool mark)
            {
                int rem = mask;
                for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
                int bits = ((mask << 10) | rem) ^ 0x5412;
                for (int i = 0; i < 6; i++) P(t, 8, i, Bit(bits, i), mark);
                P(t, 8, 7, Bit(bits, 6), mark);
                P(t, 8, 8, Bit(bits, 7), mark);
                P(t, 7, 8, Bit(bits, 8), mark);
                for (int i = 9; i < 15; i++) P(t, 14 - i, 8, Bit(bits, i), mark);
                for (int i = 0; i < 8; i++) P(t, Size - 1 - i, 8, Bit(bits, i), mark);
                for (int i = 8; i < 15; i++) P(t, 8, Size - 15 + i, Bit(bits, i), mark);
                P(t, 8, Size - 8, true, mark);
            }
        }

        static bool MaskF(int m, int x, int y)
        {
            switch (m)
            {
                case 0: return (x + y) % 2 == 0;
                case 1: return y % 2 == 0;
                case 2: return x % 3 == 0;
                case 3: return (x + y) % 3 == 0;
                case 4: return (x / 3 + y / 2) % 2 == 0;
                case 5: return (x * y) % 2 + (x * y) % 3 == 0;
                case 6: return ((x * y) % 2 + (x * y) % 3) % 2 == 0;
                default: return ((x + y) % 2 + (x * y) % 3) % 2 == 0;
            }
        }

        static int Penalty(int[,] m, int size)
        {
            int p = 0;
            string[] pats = { "10111010000", "00001011101" };
            for (int dir = 0; dir < 2; dir++)
            {
                for (int a = 0; a < size; a++)
                {
                    StringBuilder sb = new StringBuilder(size);
                    int run = 1;
                    for (int k = 0; k < size; k++)
                    {
                        int c = dir == 0 ? m[a, k] : m[k, a];
                        sb.Append(c == 1 ? '1' : '0');
                        if (k > 0)
                        {
                            int pc = dir == 0 ? m[a, k - 1] : m[k - 1, a];
                            if (c == pc) run++;
                            else
                            {
                                if (run >= 5) p += 3 + run - 5;
                                run = 1;
                            }
                        }
                    }
                    if (run >= 5) p += 3 + run - 5;
                    string s = sb.ToString();
                    for (int pi = 0; pi < pats.Length; pi++)
                    {
                        int st = 0;
                        while (true)
                        {
                            int k2 = s.IndexOf(pats[pi], st, StringComparison.Ordinal);
                            if (k2 < 0) break;
                            p += 40;
                            st = k2 + 1;
                        }
                    }
                }
            }
            for (int y = 0; y < size - 1; y++)
                for (int x = 0; x < size - 1; x++)
                {
                    int c = m[y, x];
                    if (c == m[y, x + 1] && c == m[y + 1, x] && c == m[y + 1, x + 1]) p += 3;
                }
            int dark = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++) dark += m[y, x];
            int tot = size * size;
            int k4 = (Math.Abs(dark * 20 - tot * 10) + tot - 1) / tot - 1;
            p += k4 * 10;
            return p;
        }

        /// يعيد مصفوفة [صف، عمود] حيث true = وحدة سوداء.
        public static bool[,] Encode(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            int v = PickVersion(data.Length);
            Builder b = new Builder();
            int size = 17 + 4 * v;
            b.Size = size;
            b.Mod = new int[size, size];
            b.Fn = new bool[size, size];
            for (int i = 0; i < size; i++)
            {
                b.SetF(6, i, i % 2 == 0);
                b.SetF(i, 6, i % 2 == 0);
            }
            int[][] cs = { new int[] { 3, 3 }, new int[] { size - 4, 3 }, new int[] { 3, size - 4 } };
            for (int ci = 0; ci < 3; ci++)
                for (int dy = -4; dy <= 4; dy++)
                    for (int dx = -4; dx <= 4; dx++)
                    {
                        int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        b.SetF(cs[ci][0] + dx, cs[ci][1] + dy, d != 2 && d != 4);
                    }
            int[] ap = Align[v];
            int n = ap.Length;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == n - 1) || (i == n - 1 && j == 0)) continue;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            b.SetF(ap[i] + dx, ap[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
            b.Fmt(b.Mod, 0, true);
            if (v >= 7)
            {
                int rem = v;
                for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                int bits = (v << 12) | rem;
                for (int i = 0; i < 18; i++)
                {
                    bool bt = ((bits >> i) & 1) == 1;
                    int a = size - 11 + i % 3;
                    int c = i / 3;
                    b.SetF(a, c, bt);
                    b.SetF(c, a, bt);
                }
            }
            int[] cw = BuildCodewords(data, v);
            int bi = 0;
            int total = cw.Length * 8;
            int right = size - 1;
            while (right >= 1)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool up = ((right + 1) & 2) == 0;
                        int y = up ? size - 1 - vert : vert;
                        if (!b.Fn[y, x] && bi < total)
                        {
                            b.Mod[y, x] = (cw[bi >> 3] >> (7 - (bi & 7))) & 1;
                            bi++;
                        }
                    }
                }
                right -= 2;
            }
            int bestPen = int.MaxValue;
            int[,] best = null;
            for (int m = 0; m < 8; m++)
            {
                int[,] mm = new int[size, size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        mm[y, x] = b.Mod[y, x] ^ ((!b.Fn[y, x] && MaskF(m, x, y)) ? 1 : 0);
                b.Fmt(mm, m, false);
                int pen = Penalty(mm, size);
                if (pen < bestPen)
                {
                    bestPen = pen;
                    best = mm;
                }
            }
            bool[,] res = new bool[size, size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++) res[y, x] = best[y, x] == 1;
            return res;
        }

        public static string Fingerprint(bool[,] m)
        {
            int n = m.GetLength(0);
            StringBuilder sb = new StringBuilder(n * n);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++) sb.Append(m[y, x] ? '1' : '0');
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                return Crypto.ToHex(sha.ComputeHash(Encoding.ASCII.GetBytes(sb.ToString())));
            }
        }

        /// صورة QR بحجم صحيح لكل وحدة (حواف حادة) مع هامش أبيض 4 وحدات.
        public static Bitmap Render(bool[,] m, int targetPx)
        {
            int n = m.GetLength(0);
            int quiet = 4;
            int scale = Math.Max(2, targetPx / (n + 2 * quiet));
            int px = (n + 2 * quiet) * scale;
            Bitmap bmp = new Bitmap(px, px, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using (SolidBrush br = new SolidBrush(Color.Black))
                {
                    for (int y = 0; y < n; y++)
                        for (int x = 0; x < n; x++)
                            if (m[y, x]) g.FillRectangle(br, (x + quiet) * scale, (y + quiet) * scale, scale, scale);
                }
            }
            return bmp;
        }
    }
}
