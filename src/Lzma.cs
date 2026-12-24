// LZMA / LZMA2 decoder and a small LZMA encoder (hash chains, greedy with repeat matches), enough for the console's rollback.7z.
using System;
using System.IO;

namespace StateConv
{
    // The adaptive bit models; both directions use the same ones.
    class LzmaModel
    {
        public const int Lc = 3, Lp = 0, Pb = 2;
        public int lc, lp, pb, State; public int[] Rep = new int[4];
        public ushort[] Match = new ushort[192], IsRep = new ushort[12], RepG0 = new ushort[12], RepG1 = new ushort[12], RepG2 = new ushort[12], Rep0Long = new ushort[192];
        public ushort[] Slot = new ushort[256], Special = new ushort[128], Align = new ushort[16], Lit; public Len MatchLen = new Len(), RepLen = new Len();
        public class Len { public ushort[] Choice = new ushort[2], Low = new ushort[128], Mid = new ushort[128], High = new ushort[256]; public void Reset() { Fill(Choice); Fill(Low); Fill(Mid); Fill(High); } }
        public static void Fill(ushort[] a) { for (int i = 0; i < a.Length; i++) a[i] = 1024; }
        public LzmaModel(int props) { SetProps(props); }
        public void SetProps(int p) { if (p >= 225) throw new InvalidDataException(); lc = p % 9; p /= 9; lp = p % 5; pb = p / 5; Lit = new ushort[0x300 << (lc + lp)]; Reset(); }
        public void Reset()
        {
            State = 0; Array.Clear(Rep, 0, 4); foreach (var a in new[] { Match, IsRep, RepG0, RepG1, RepG2, Rep0Long, Slot, Special, Align, Lit }) Fill(a); MatchLen.Reset(); RepLen.Reset();
        }
        public int LitBase(int pos, int prev) { return 0x300 * (((pos & (1 << lp) - 1) << lc) + (prev >> 8 - lc)); }
        public void AfterLit() { State = State < 4 ? 0 : State < 10 ? State - 3 : State - 6; }
    }

    public class LzmaDecoder
    {
        readonly byte[] src; int at; readonly int end; uint range, code; LzmaModel m;
        LzmaDecoder(byte[] s, int o, int n) { src = s; at = o; end = o + n; }

        byte Next() { if (at >= end) throw new InvalidDataException(); return src[at++]; }
        void Start() { if (Next() != 0) throw new InvalidDataException(); code = 0; range = 0xffffffff; for (int i = 0; i < 4; i++) code = code << 8 | Next(); }
        int Bit(ushort[] p, int i)
        {
            uint b = (range >> 11) * p[i]; int r;
            if (code < b) { range = b; p[i] += (ushort)(2048 - p[i] >> 5); r = 0; } else { range -= b; code -= b; p[i] -= (ushort)(p[i] >> 5); r = 1; }
            if (range < 1 << 24) { range <<= 8; code = code << 8 | Next(); }
            return r;
        }
        int Tree(ushort[] p, int o, int bits) { int k = 1; for (int i = 0; i < bits; i++) k = k << 1 | Bit(p, o + k); return k - (1 << bits); }
        int Reverse(ushort[] p, int o, int bits) { int k = 1, v = 0; for (int i = 0; i < bits; i++) { int b = Bit(p, o + k); k = k << 1 | b; v |= b << i; } return v; }
        int Length(LzmaModel.Len l, int ps) { return Bit(l.Choice, 0) == 0 ? Tree(l.Low, ps << 3, 3) : Bit(l.Choice, 1) == 0 ? 8 + Tree(l.Mid, ps << 3, 3) : 16 + Tree(l.High, 0, 8); }

        void Run(byte[] o, int pos, int to, int from)   // dictionary = everything from `from`
        {
            while (pos < to)
            {
                int ps = pos - from & (1 << m.pb) - 1, st = m.State;
                if (Bit(m.Match, st << 4 | ps) == 0)
                {
                    int b = m.LitBase(pos - from, pos > from ? o[pos - 1] : 0), k = 1;
                    if (st >= 7) { int mb = o[pos - m.Rep[0] - 1]; while (k < 0x100) { int x = mb >> 7 & 1; mb <<= 1; int y = Bit(m.Lit, b + (1 + x << 8) + k); k = k << 1 | y; if (x != y) break; } }
                    while (k < 0x100) k = k << 1 | Bit(m.Lit, b + k);
                    o[pos++] = (byte)k; m.AfterLit(); continue;
                }
                int len;
                if (Bit(m.IsRep, st) == 0)
                {
                    m.Rep[3] = m.Rep[2]; m.Rep[2] = m.Rep[1]; m.Rep[1] = m.Rep[0]; len = Length(m.MatchLen, ps); m.State = st < 7 ? 7 : 10;
                    int slot = Tree(m.Slot, Math.Min(len, 3) << 6, 6); uint d = (uint)slot;
                    if (slot >= 4)
                    {
                        int n = (slot >> 1) - 1; d = (uint)(2 | slot & 1) << n;
                        if (slot < 14) d += (uint)Reverse(m.Special, (int)d - slot, n);
                        else { uint v = 0; for (int i = n - 4; i > 0; i--) { range >>= 1; v <<= 1; if (code >= range) { code -= range; v |= 1; } if (range < 1 << 24) { range <<= 8; code = code << 8 | Next(); } } d += (v << 4) + (uint)Reverse(m.Align, 0, 4); }
                    }
                    if (d == 0xffffffff) throw new InvalidDataException();
                    m.Rep[0] = (int)d;
                }
                else
                {
                    if (Bit(m.RepG0, st) == 0) { if (Bit(m.Rep0Long, st << 4 | ps) == 0) { m.State = st < 7 ? 9 : 11; if (m.Rep[0] >= pos - from) throw new InvalidDataException(); o[pos] = o[pos - m.Rep[0] - 1]; pos++; continue; } }
                    else { int d; if (Bit(m.RepG1, st) == 0) d = m.Rep[1]; else { if (Bit(m.RepG2, st) == 0) d = m.Rep[2]; else { d = m.Rep[3]; m.Rep[3] = m.Rep[2]; } m.Rep[2] = m.Rep[1]; } m.Rep[1] = m.Rep[0]; m.Rep[0] = d; }
                    len = Length(m.RepLen, ps); m.State = st < 7 ? 8 : 11;
                }
                len += 2; if (m.Rep[0] < 0 || m.Rep[0] >= pos - from || pos + len > to) throw new InvalidDataException();
                for (int s = pos - m.Rep[0] - 1; len > 0; len--) o[pos++] = o[s++];
            }
        }

        public static byte[] Lzma(byte[] s, int at, int n, byte[] props, int size) { var d = new LzmaDecoder(s, at, n); var o = new byte[size]; d.m = new LzmaModel(props[0]); d.Start(); d.Run(o, 0, size, 0); return o; }

        public static byte[] Lzma2(byte[] s, int at, int n, int size)
        {
            var d = new LzmaDecoder(s, at, n); var o = new byte[size]; int pos = 0, from = 0;
            for (;;)
            {
                int c = d.Next(); if (c == 0) break;
                int u = (c & 0x1f) << 16; u = (c < 0x80 ? 0 : u) + (d.Next() << 8); u += d.Next() + 1; if (pos + u > size) throw new InvalidDataException();
                if (c == 1 || c >= 0xe0) from = pos;
                if (c < 0x80) { if (c > 2 || d.at + u > d.end) throw new InvalidDataException(); Buffer.BlockCopy(s, d.at, o, pos, u); d.at += u; pos += u; continue; }
                int p = d.Next() << 8; p += d.Next() + 1; if (c >= 0xc0) { int pr = d.Next(); if (d.m == null) d.m = new LzmaModel(pr); else d.m.SetProps(pr); }
                if (d.m == null) throw new InvalidDataException(); if (c >= 0xa0) d.m.Reset();
                int e = d.at + p; d.Start(); d.Run(o, pos, pos + u, from); d.at = e; pos += u;
            }
            if (pos != size) throw new InvalidDataException(); return o;
        }
    }

    public class LzmaEncoder
    {
        const int MaxLen = 273, Chain = 48; readonly byte[] src; readonly int dict; readonly int[] head = new int[1 << 16], prev; int hashed;
        readonly LzmaModel m = new LzmaModel(Props); public const int Props = (LzmaModel.Pb * 5 + LzmaModel.Lp) * 9 + LzmaModel.Lc;
        MemoryStream o; ulong low; uint range; byte cache; long cacheSize;
        LzmaEncoder(byte[] s, int dict) { src = s; this.dict = dict; prev = new int[s.Length]; for (int i = 0; i < head.Length; i++) head[i] = -1; }

        void Start() { o = new MemoryStream(); low = 0; range = 0xffffffff; cache = 0; cacheSize = 1; }
        void Shift()
        {
            if (low < 0xff000000 || low > 0xffffffff) { byte c = cache; do { o.WriteByte((byte)(c + (byte)(low >> 32))); c = 0xff; } while (--cacheSize > 0); cache = (byte)(low >> 24); }
            cacheSize++; low = (low & 0x00ffffff) << 8;
        }
        void Flush() { for (int i = 0; i < 5; i++) Shift(); }
        void Bit(ushort[] p, int i, int b)
        {
            uint x = (range >> 11) * p[i]; if (b == 0) { range = x; p[i] += (ushort)(2048 - p[i] >> 5); } else { low += x; range -= x; p[i] -= (ushort)(p[i] >> 5); }
            if (range < 1 << 24) { range <<= 8; Shift(); }
        }
        void Tree(ushort[] p, int at, int bits, int v) { int k = 1; for (int i = bits - 1; i >= 0; i--) { int b = v >> i & 1; Bit(p, at + k, b); k = k << 1 | b; } }
        void Reverse(ushort[] p, int at, int bits, int v) { int k = 1; for (int i = 0; i < bits; i++) { int b = v >> i & 1; Bit(p, at + k, b); k = k << 1 | b; } }
        void Length(LzmaModel.Len l, int n, int ps)
        {
            if (n < 8) { Bit(l.Choice, 0, 0); Tree(l.Low, ps << 3, 3, n); } else { Bit(l.Choice, 0, 1); if (n < 16) { Bit(l.Choice, 1, 0); Tree(l.Mid, ps << 3, 3, n - 8); } else { Bit(l.Choice, 1, 1); Tree(l.High, 0, 8, n - 16); } }
        }

        int Hash(int p) { return (int)(((uint)(src[p] | src[p + 1] << 8 | src[p + 2] << 16) * 0x9e3779b1u) >> 16); }
        void Insert(int to) { for (; hashed < to; hashed++) if (hashed + 3 <= src.Length) { int h = Hash(hashed); prev[hashed] = head[h]; head[h] = hashed; } }
        int Run(int a, int b, int max) { int n = 0; while (n < max && src[a + n] == src[b + n]) n++; return n; }

        // encodes from pos until `to` or until the output has reached `limit` bytes; returns the position reached
        int Encode(int pos, int to, int limit)
        {
            while (pos < to && o.Length + cacheSize < limit)
            {
                int ps = pos & (1 << LzmaModel.Pb) - 1, st = m.State, max = Math.Min(MaxLen, to - pos), rl = 0, ri = 0, ml = 0, md = 0;
                for (int i = 0; i < 4; i++) if (m.Rep[i] < pos) { int n = Run(pos - m.Rep[i] - 1, pos, max); if (n > rl) { rl = n; ri = i; } }
                Insert(pos);
                if (rl < 32 && max >= 3)
                {
                    int c = head[Hash(pos)];
                    for (int k = 0; k < Chain && c >= 0 && pos - c <= dict; k++, c = prev[c]) if (ml == 0 || src[c + ml] == src[pos + ml]) { int n = Run(c, pos, max); if (n > ml) { ml = n; md = pos - c - 1; if (n == max) break; } }
                    if (ml == 3 && md > 0x800 || ml < 3) ml = 0;
                }
                if (rl >= 2 && rl + 1 >= ml)
                {
                    Bit(m.Match, st << 4 | ps, 1); Bit(m.IsRep, st, 1); int d = m.Rep[ri];
                    if (ri == 0) { Bit(m.RepG0, st, 0); Bit(m.Rep0Long, st << 4 | ps, 1); }
                    else { Bit(m.RepG0, st, 1); if (ri == 1) Bit(m.RepG1, st, 0); else { Bit(m.RepG1, st, 1); Bit(m.RepG2, st, ri - 2); } for (int i = ri; i > 0; i--) m.Rep[i] = m.Rep[i - 1]; m.Rep[0] = d; }
                    Length(m.RepLen, rl - 2, ps); m.State = st < 7 ? 8 : 11; pos += rl;
                }
                else if (ml > 0)
                {
                    Bit(m.Match, st << 4 | ps, 1); Bit(m.IsRep, st, 0); Length(m.MatchLen, ml - 2, ps); m.State = st < 7 ? 7 : 10;
                    int slot = md, n = 0; if (md >= 4) { n = 0; while (md >> n + 2 != 0) n++; slot = n + 1 << 1 | md >> n & 1; }
                    Tree(m.Slot, Math.Min(ml - 2, 3) << 6, 6, slot);
                    if (slot >= 4)
                    {
                        int b = (2 | slot & 1) << n, r = md - b;
                        if (slot < 14) Reverse(m.Special, b - slot, n, r);
                        else { for (int i = n - 1; i >= 4; i--) { range >>= 1; if ((r >> i & 1) != 0) low += range; if (range < 1 << 24) { range <<= 8; Shift(); } } Reverse(m.Align, 0, 4, r & 15); }
                    }
                    m.Rep[3] = m.Rep[2]; m.Rep[2] = m.Rep[1]; m.Rep[1] = m.Rep[0]; m.Rep[0] = md; pos += ml;
                }
                else
                {
                    Bit(m.Match, st << 4 | ps, 0); int b = m.LitBase(pos, pos > 0 ? src[pos - 1] : 0), k = 1, v = src[pos], i = 7;
                    if (st >= 7) { int mb = src[pos - m.Rep[0] - 1]; for (; i >= 0; i--) { int x = mb >> i & 1, y = v >> i & 1; Bit(m.Lit, b + (1 + x << 8) + k, y); k = k << 1 | y; if (x != y) { i--; break; } } }
                    for (; i >= 0; i--) { int y = v >> i & 1; Bit(m.Lit, b + k, y); k = k << 1 | y; }
                    m.AfterLit(); pos++;
                }
            }
            return pos;
        }

        public static byte[] Lzma(byte[] s) { var e = new LzmaEncoder(s, Math.Max(s.Length, 4096)); e.Start(); e.Encode(0, s.Length, int.MaxValue); e.Flush(); return e.o.ToArray(); }

        public static byte[] Lzma2(byte[] s, int dict)
        {
            var e = new LzmaEncoder(s, dict); var r = new MemoryStream();
            for (int p = 0; p < s.Length;)
            {
                e.Start(); int q = e.Encode(p, Math.Min(s.Length, p + 0x200000), 65000), n = q - p - 1; e.Flush(); byte[] c = e.o.ToArray(); int k = c.Length - 1;
                r.WriteByte((byte)((p == 0 ? 0xe0 : 0x80) | n >> 16)); r.WriteByte((byte)(n >> 8)); r.WriteByte((byte)n); r.WriteByte((byte)(k >> 8)); r.WriteByte((byte)k); if (p == 0) r.WriteByte(Props);
                r.Write(c, 0, c.Length); p = q;
            }
            r.WriteByte(0); return r.ToArray();
        }
    }
}
