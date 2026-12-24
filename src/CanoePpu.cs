// Registers -> Canoe's PPU object. Canoe decodes every PPU register when it is written and saves the decoded values:
// window segments, layer lists, renderer numbers, palette and tile pointers, sprite records. All of them are pure functions
// of the registers; the rules below were checked against Canoe with random register sets.
using System;

namespace StateConv
{
    public class PpuInput
    {
        public byte[] R = new byte[0x40];                          // $2100-$213F, last value written (write-twice registers: use the fields below)
        public int[] H = new int[4], V = new int[4], M7 = new int[6];   // scroll as written, 16 bit; M7: A B C D X Y as 16 bit
        public int M7H, M7V;                                       // 13 bit
        public int FixedColour, VmAddress, Prefetch, CgAddress, OamAddress, OamReload, OamLatch; public bool CgFlip;   // OamAddress: byte address 0-543
        public byte[] Cgram = new byte[512], Oam = new byte[544], Vram = new byte[0x10000];
    }

    public static class CanoePpu
    {
        // window segments: pairs of (start, end) as index into the sorted borders; -1 = left edge, 4 = right edge
        static readonly int[][] Shapes =
        {
            new int[0], new[] { -1, 4 }, new[] { 1, 4 }, new[] { -1, 1 }, new[] { 2, 4 }, new[] { -1, 2 }, new[] { -1, 1, 2, 4 }, new[] { 1, 2 }, new[] { -1, 2, 3, 4 }, new[] { 2, 3 },
            new[] { -1, 0, 1, 4 }, new[] { 0, 1 }, new[] { 0, 4 }, new[] { -1, 0 }, new[] { -1, 0, 1, 2, 3, 4 }, new[] { 1, 2, 3, 4 }, new[] { 0, 1, 2, 4 }, new[] { 0, 1, 2, 3 }, new[] { -1, 1, 2, 3 },
            new[] { -1, 0, 1, 2 }, new[] { -1, 0, 3, 4 }, new[] { 3, 4 }, new[] { -1, 0, 2, 4 }, new[] { 0, 3 }, new[] { -1, 3 }, new[] { 0, 2 }, new[] { -1, 1, 3, 4 }, new[] { 1, 3 }
        };
        static readonly int[] Order = { 0, 1, 11, 25, 23, 9, 7, 27, 3, 5, 24, 13, 12, 2, 4, 21, 17, 10, 20, 26, 8, 6, 22, 16, 15, 18, 19, 14 };   // fewest segments first, when several describe the same dots

        static readonly int[][] Bits = { new[] { 2, 2, 2, 2 }, new[] { 4, 4, 2, 0 }, new[] { 4, 4, 0, 0 }, new[] { 8, 4, 0, 0 }, new[] { 8, 2, 0, 0 }, new[] { 4, 2, 0, 0 }, new[] { 4, 0, 0, 0 }, new[] { 0, 0, 0, 0 } };   // bits per pixel
        static readonly int[] Count = { 4, 3, 2, 2, 2, 2, 1, 1 };   // backgrounds per mode
        const int SubScreen = 0x44f50, MainScreen = 0x44fd0;

        public static void Write(PpuInput g, byte[] P)
        {
            byte[] r = g.R; int mode = r[5] & 7; bool prio3 = (r[5] & 15) == 9; Array.Clear(P, 12, 4); Array.Clear(P, 0x44f58, 0x100); Array.Clear(P, 0x45058, 24);
            // ---- VRAM and CGRAM ports ----
            P[0] = (byte)(r[0x15] >> 7); P[1] = (byte)(r[0x15] >> 2 & 3); int step = new[] { 2, 64, 256, 256 }[r[0x15] & 3];
            Bin.P16(P, 4, P[0] == 0 ? step : 0); Bin.P16(P, 6, P[0] != 0 ? step : 0); Bin.P16(P, 2, g.VmAddress << 1); Bin.P16(P, 8, g.Prefetch);
            Bin.P16(P, 0x225f50, g.CgAddress << 1 | (g.CgFlip ? 1 : 0));
            Tiles(g.Vram, P);
            Sprites(g, P);
            // ---- backgrounds ----
            P[0x225f30] = r[5]; P[0x225f31] = (byte)(prio3 ? 8 : 0); P[0x225f32] = (byte)mode; P[0x225f33] = (byte)(mode == 5 || mode == 6 ? 2 : 1);
            Bin.P32(P, 0x225f2c, mode == 5 || mode == 6 ? 0xfffffe00u : 0x100u); P[0x225f34] = r[6]; P[0x225f35] = (byte)((r[6] >> 4) + 1);
            for (int n = 0; n < 4; n++) Background(g, P, n, mode, prio3);
            for (int i = 0; i < 6; i++) Bin.P16(P, 0x225f38 + 2 * i, g.M7[i]);
            Bin.P16(P, 0x225f44, g.M7[4] << 19 >> 19); Bin.P16(P, 0x225f46, g.M7[5] << 19 >> 19); Bin.P32(P, 0x225f48, (uint)((short)g.M7[0] * (sbyte)(g.M7[1] >> 8)));
            P[0x225f4d] = (byte)(r[0x1a] >> 1 & 1); P[0x225f4e] = (byte)(r[0x1a] & 1); P[0x225f4f] = (byte)(r[0x1a] >> 6);
            TileBlocks(r, P, mode); P[0x225f4c] = 1; Bin.P16(P, 0x45294, 0xffff); Bin.P32(P, 0x225f28, 0x3bc00);
            // ---- windows, screens, colour math ----
            for (int i = 0; i < 3; i++) P[0x226578 + i] = P[0x22657c + i] = r[0x23 + i];
            for (int i = 0; i < 2; i++) P[0x226580 + i] = P[0x226582 + i] = r[0x2a + i];
            for (int i = 0; i < 4; i++) P[0x226584 + i] = r[0x26 + i];
            Screens(g, P, mode);
            P[0x226593] = (byte)(r[0x30] & 1);
            Bin.P16(P, 0x44f4e, (r[0x33] & 4) != 0 ? 239 : 224); P[0x22659d] = (byte)(r[0x33] >> 6 & 1); P[0x45290] = (byte)(r[0] >> 7); P[0x45291] = (byte)(r[0] & 15);
        }

        static void Background(PpuInput g, byte[] P, int n, int mode, bool prio3)
        {
            byte[] r = g.R; int b = CanoeState.Bg + n * CanoeState.BgSize, name = r[0x0b + n / 2] >> (n & 1) * 4 & 7, sc = r[7 + n];
            Bin.P16(P, b + 4, g.H[n]); Bin.P16(P, b + 6, g.V[n]);             int mask = n == 0 && mode == 7 ? 0x1fff : (r[5] >> (4 + n) & 1) != 0 && (n < 3 || mode == 0) ? 0x3ff : 0x1ff; Bin.P16(P, b + 12, mask); Bin.P16(P, b + 14, mask);
            if (mask == 0x1fff) { Bin.P16(P, b + 8, g.M7H << 19 >> 19); Bin.P16(P, b + 10, g.M7V + 1 << 19 >> 19); } else { Bin.P16(P, b + 8, g.H[n] & mask); Bin.P16(P, b + 10, g.V[n] + 1 & mask); }
            Bin.P16(P, b + 16, (sc & 0xfc) << 9); P[b + 0x13] = (byte)(name << 2); Bin.P16(P, b + 0x14, name << 8);
            Bin.P16(P, b + 0x16, n == 0 ? mode < 2 ? 0x1e16 : 0x1e0e : n == 1 ? mode < 2 ? 0x1a12 : mode == 7 ? (r[0x2c] & 1) != 0 ? 0x120f : 0x1206 : 0x1202 : n == 2 ? prio3 ? 0x2e06 : 0x0e06 : 0x0a02);
            P[b + 0x18] = (byte)(n == 0 ? new[] { 1, 2, 2, 3, 3, 2, 2, 3 }[mode] : n == 1 ? mode >= 1 && mode <= 3 ? 2 : 1 : 1);
            uint tiles = (uint)(name * 0x2000 & 0xffff);
            Bin.P32(P, b + 0x1c, 0x30000 + tiles); Bin.P32(P, b + 0x20, 0x20000 + tiles); Bin.P32(P, b + 0x24, 0x10000 + tiles); int bits = Bits[mode][n]; Bin.P32(P, b + 0x34, (bits == 8 ? 0x30000u : bits == 4 ? 0x20000u : 0x10000u) + tiles);
            Bin.P32(P, b + 0x28, tiles >> 4); Bin.P32(P, b + 0x2c, tiles >> 5); Bin.P32(P, b + 0x30, tiles >> 6);
            uint map = (uint)(sc & 0xfc) << 9 & 0xffff, x = (sc & 1) != 0 ? 0x800u : 0, y = (sc & 2) != 0 ? (sc & 1) != 0 ? 0x1000u : 0x800u : 0;
            Bin.P32(P, b + 0x40, map); Bin.P32(P, b + 0x44, map + x & 0xffff); Bin.P32(P, b + 0x48, map + y & 0xffff); Bin.P32(P, b + 0x4c, map + x + y & 0xffff); Bin.P32(P, b + 0x58, x != 0 ? 0xc0u : 0);
        }

        // which 8K blocks of VRAM hold tiles: BG1-4 and sprites, 4 bytes = 8 blocks each, value = bits per pixel; the sum of all is at Pc
        static void TileBlocks(byte[] r, byte[] P, int mode)
        {
            for (int n = 0; n < 4; n++) for (int k = 0; k < Bits[mode][n]; k++) Block(P, 0x45058 + 4 * n, (r[0x0b + n / 2] >> (n & 1) * 4 & 7) + k, Bits[mode][n]);
            int table = (r[1] & 7) * 2; Block(P, 0x45068, table, 4); Block(P, 0x45068, table + (r[1] >> 3 & 3) + 1, 4);
            for (int i = 0; i < 20; i++) P[12 + (i & 3)] |= P[0x45058 + i];
        }

        static void Block(byte[] P, int at, int block, int bits) { P[at + (block & 7) / 2] |= (byte)(bits << (block & 1) * 4); }

        static bool[] Region(byte[] r, int layer)
        {
            int w = r[0x23 + layer / 2] >> (layer & 1) * 4, logic = (r[0x2a] | r[0x2b] << 8) >> 2 * layer & 3; var o = new bool[256];
            for (int x = 0; x < 256; x++)
            {
                bool a = (x >= r[0x26] && x <= r[0x27]) != ((w & 1) != 0), b = (x >= r[0x28] && x <= r[0x29]) != ((w & 4) != 0);
                o[x] = (w & 2) == 0 ? (w & 8) != 0 && b : (w & 8) == 0 ? a : logic == 0 ? a | b : logic == 1 ? a & b : logic == 2 ? a != b : a == b;
            }
            return o;
        }

        static int[] Borders(byte[] r, byte[] P)
        {
            int l1 = r[0x26], r1 = r[0x27] + 1, l2 = r[0x28], r2 = r[0x29] + 1; int[] b; bool two = l1 < r1 && l2 < r2;
            if (l1 >= r1) b = l2 >= r2 ? new[] { l2, r2, 1, 1 } : new[] { l2, r2, 1, 1 };
            else if (l2 >= r2) b = new[] { l1, r1, l1, r1 };
            else { b = new[] { l1, r1, l2, r2 }; Array.Sort(b); }
            for (int i = 0; i < 4; i++) P[0x226588 + i] = (byte)b[i];
            // key of the arrangement of the two windows, base of Canoe's shape table
            int e1 = r[0x27], e2 = r[0x29], k; bool swap = two && (l1 > l2 || l1 == l2 && e1 > e2); P[0x22658e] = (byte)(swap || l1 >= r1 ? 2 : 0);
            if (!two) { int lo = l1 >= r1 ? l2 : l1, hi = l1 >= r1 ? e2 : e1; k = l1 >= r1 && l2 >= r2 ? 756 : (hi == 255 ? 0x2df : 0x2b5) - (lo != 0 ? 21 : 0); }
            else
            {
                int lo = swap ? l2 : l1, hi = swap ? e2 : e1, lo2 = swap ? l1 : l2, hi2 = swap ? e1 : e2;
                if (hi < lo2) k = (hi2 == 255 ? 0x1ce : 0x17a) - (lo != 0 ? 42 : 0) + (lo2 == hi + 1 ? 21 : 0);
                else if (hi > hi2) k = (hi == 255 ? 0x276 : 0x222) - (lo != 0 ? 42 : 0) + (lo == lo2 ? 21 : 0);
                else k = (hi2 == 255 ? 252 : 84) - (lo != 0 ? 84 : 0) + (hi == hi2 ? 42 : 0) + (lo == lo2 ? 21 : 0);
            }
            Bin.P16(P, 0x22658c, k); return b;
        }

        static int Shape(bool[] m, int[] b, bool two)
        {
            foreach (int i in Order)
            {
                int[] s = Shapes[i]; bool ok = true; var o = new bool[256];
                for (int k = 0; ok && k < s.Length; k += 2)
                {
                    if (s[k] >= 0 && b[s[k]] == 0 || s[k + 1] < 4 && b[s[k + 1]] == 256 || !two && (s[k] > 1 || s[k + 1] > 1 && s[k + 1] < 4)) { ok = false; break; }
                    for (int x = s[k] < 0 ? 0 : b[s[k]]; x < (s[k + 1] == 4 ? 256 : b[s[k + 1]]); x++) o[x] = true;
                }
                for (int x = 0; ok && x < 256; x++) ok = o[x] == m[x];
                if (ok) return i;
            }
            return 1;
        }

        static void Record(byte[] P, int at, int shape, int[] b)
        {
            int[] s = Shapes[shape]; P[at] = (byte)shape; P[at + 1] = (byte)(s.Length / 2);
            for (int k = 0; k < 3; k++)
            {
                P[at + 2 + 2 * k] = (byte)(2 * k >= s.Length ? 0 : s[2 * k] < 0 ? 0 : b[s[2 * k]]);
                P[at + 3 + 2 * k] = (byte)(2 * k >= s.Length ? 0xff : s[2 * k + 1] == 4 ? 255 : b[s[2 * k + 1]] - 1);
            }
        }

        static void Screens(PpuInput g, byte[] P, int mode)
        {
            byte[] r = g.R; int[] b = Borders(r, P); bool two = r[0x26] <= r[0x27] && r[0x28] <= r[0x29]; int cgw = r[0x30], math = r[0x31], fixedColour = g.FixedColour & 0x7fff;
            var win = new bool[6][]; for (int k = 0; k < 6; k++) { win[k] = Region(r, k); var v = new bool[256]; for (int x = 0; x < 256; x++) v[x] = !win[k][x]; P[0x45050 + k] = (byte)Shape(v, b, two); }
            int[] seen = new int[2]; bool ext = mode == 7 && (r[0x33] & 0x40) != 0;
            for (int scr = 0; scr < 2; scr++)
            {
                int sel = scr == 1 ? cgw >> 6 : cgw >> 4 & 3, on = scr == 1 ? r[0x2e] : r[0x2f];   // region: main 0 all, 1 inside, 2 outside, 3 none
                for (int k = 0; k < 6; k++)
                {
                    var m = new bool[256]; bool any = false;
                    for (int x = 0; x < 256; x++) { m[x] = !(k < 5 && (on >> k & 1) != 0 && win[k][x]) && (sel == 0 || sel == 1 && win[5][x] || sel == 2 && !win[5][x]); any |= m[x]; }
                    Record(P, (scr == 1 ? 0x4501e : 0x44f9e) + 8 * k, Shape(m, b, two), b); if (any) seen[scr] |= 1 << k;
                }
            }
            int exists = new[] { 0x1f, 0x17, 0x13, 0x13, 0x13, 0x13, 0x13, 0x13 }[mode], subMask = seen[0] & exists, sub = r[0x2d] & subMask;
            P[0x44f59] = r[0x2d]; P[0x44f5a] = (byte)sub; P[0x44f5b] = (byte)subMask; P[0x44f5c] = r[0x2f]; P[0x44f5e] = (byte)(cgw >> 4 & 3);
            P[0x44fda] = r[0x2c]; P[0x44fd9] = 0; P[0x44fdb] = (byte)((~seen[1] & 0x1f) << 1 | ~seen[1] >> 5 & 1); P[0x44fdc] = r[0x2e]; P[0x44fde] = (byte)(cgw >> 6);
            P[0x226592] = (byte)(cgw >> 1 & 1); P[0x226596] = (byte)math; P[0x226598] = (byte)(math >> 6); P[0x22659a] = (byte)(math & 0x3f); P[0x22659b] = (byte)(math >> 5 & 1);
            P[0x226591] = (byte)(sub != 0 ? 1 : 0); int eff = (P[0x226591] | P[0x226592] ^ 3) & P[0x226598]; P[0x226597] = (byte)eff; P[0x226599] = (byte)(eff & 1);
            bool used = (seen[0] & 0x20) != 0 && (math & 0x3f) != 0; int subUsed = used && (cgw & 2) != 0 ? sub : 0;   // sub screen really mixed in
            P[0x22658f] = (byte)(used ? 1 : 0); P[0x226590] = (byte)subUsed; bool active = subUsed != 0 || used && ((eff & 1) != 0 || fixedColour != 0); P[0x22659c] = (byte)(active ? 1 : 0);
// The renderer, chosen like Canoe does: 1 the general one, 2 hires, 4 and 5 the fast ones without and with sub screen. A wrong choice shows only later: the
            // fast ones leave line buffer pointers behind that they need again themselves (Donkey Kong Country 3 (Europe) crashed half a second after a start with the general one).
            P[0x2265a4] = (byte)(mode == 5 || mode == 6 ? 2 : mode == 2 || mode == 4 || mode == 7 || r[6] >= 0x10 ? 1 : subUsed != 0 ? 5 : 4);
            // palettes: Canoe keeps the colours as written, a second copy and one with bit 15 set, and marks layers with colour math by an offset to the first one
            for (int i = 0; i < 256; i++) { int col = Bin.U16(g.Cgram, 2 * i) & 0x7fff; Bin.P16(P, CanoeState.Cgram + 2 * i, col); Bin.P16(P, 0x226154 + 2 * i, col); Bin.P16(P, 0x226356 + 2 * i, col | 0x8000); }
            Bin.P16(P, 0x226152, fixedColour); Bin.P16(P, 0x226354, fixedColour); Bin.P16(P, 0x226556, fixedColour | 0x8000);
            int plain = active && (math & 0x20) != 0 ? 0 : 0x8000; Bin.P16(P, 0x226558, plain); Bin.P16(P, 0x22655a, plain | Bin.U16(g.Cgram, 0) & 0x7fff);
            for (int k = 0; k < 4; k++)
            {
                uint pal = mode == 0 ? 0x202u + 0x40u * (uint)k : 0x202u; bool m = active && (math >> k & 1) != 0; Bin.P32(P, SubScreen + 0x38 + 4 * k, pal); Bin.P32(P, MainScreen + 0x38 + 4 * k, m ? pal - 0x202 : pal);
                Bin.P32(P, CanoeState.Bg + k * CanoeState.BgSize + 0x38, m ? 0xfffffdfeu : 0);
            }
            bool objMath = active && (math & 0x10) != 0; Bin.P32(P, 0x45018, objMath ? 0x80u : 0);
            for (int i = 0; i < 128; i++) { uint pal = (uint)(g.Oam[4 * i + 3] >> 1 & 7); Bin.P32(P, 0x43f48 + 4 * i, 0x302 + 0x20 * pal); Bin.P32(P, 0x44148 + 4 * i, pal >= 4 && objMath ? 0x100 + 0x20 * pal : 0x302 + 0x20 * pal); }
            // layers
            var flags = new int[5]; int[][] type = { new[] { 0, 0, 0, 0 }, new[] { 2, 2, 0, 0 }, new[] { 0x22, 0x22, 0, 0 }, new[] { 4, 2, 0, 0 }, new[] { 0x24, 0x20, 0, 0 }, new[] { 3, 1, 0, 0 }, new[] { 0x23, 0x20, 0, 0 }, new[] { 6, ext ? 7 : 0x20, 0, 0 } };
            for (int k = 0; k < 4; k++) flags[k] = type[mode][k] | (k < Count[mode] && mode < 5 && (r[5] >> (4 + k) & 1) != 0 ? 1 : 0) | (r[6] >= 0x10 && (r[6] >> k & 1) != 0 ? 0x10 : 0);
            flags[4] = mode == 5 || mode == 6 ? 9 : 8;
            if (subUsed != 0) Layers(P, SubScreen, sub, seen[0], mode, ext, (int[])flags.Clone()); else for (int k = 0; k < 5; k++) P[SubScreen + 0x14 + k] = (byte)flags[k];
            Layers(P, MainScreen, r[0x2c], seen[1], mode, ext, flags); if (subUsed == 0) P[SubScreen + 0x4d] = P[MainScreen + 0x4d];   // a layer that is drawn
        }

        // renderer number by layer flags (bits: 0 16x16 tiles, 1-3 and 5 kind of layer, 4 mosaic)
        static readonly byte[] Renderer = { 8, 0x1a, 0x0e, 0x1f, 0x15, 0x24, 0x28, 0x29, 3, 4, 1, 1, 1, 1, 1, 1, 9, 0x1b, 0x0f, 0x20, 0x16, 0x25, 0x2b, 0x2a, 3, 4, 1, 1, 1, 1, 1, 1, 0x0a, 0x1c, 0x11, 0x21, 0x17, 0x26, 0x28, 0x29, 3, 4, 1, 1, 1, 1, 1, 1, 0x0b, 0x1d, 0x12, 0x22, 0x18, 0x27, 0x28, 0x29, 3, 4, 1, 1, 1, 1, 1, 1 };

        static void Layers(byte[] P, int scr, int on, int seen, int mode, bool ext, int[] flags)
        {
            var list = new int[4]; int n = 0; bool obj = on >> 4 != 0 && (seen & 0x10) != 0; on &= seen;
            if (ext) { if ((on & 3) != 0) list[n++] = 1; } else for (int k = 0; k < Count[mode]; k++) if ((on >> k & 1) != 0) list[n++] = k;
            if (obj && n < 2) flags[4] |= n == 0 ? 0xc0 : 0x40; else if (n > 0) flags[list[0]] |= 0x40;
            if (n > 0) flags[list[n - 1]] |= 0x80;
            P[scr + 0x4d] = (byte)(obj && n < 2 ? 4 : list[0]);
            for (int k = 0; k < n; k++) P[scr + 0x30 + list[k]] = LayerRenderer(flags[list[k]]);
            if (obj) P[scr + 0x34] = LayerRenderer(flags[4]);
            P[scr + 8] = (byte)n; P[scr + 0x4c] = (byte)(obj ? 1 : 0); for (int k = 0; k < n; k++) P[scr + 15 + k] = (byte)list[k]; for (int k = 0; k < 5; k++) P[scr + 0x14 + k] = (byte)flags[k];
        }

        static byte LayerRenderer(int f) { return (f & 0x7f) == 0x42 ? (byte)0x10 : Renderer[f & 0x3f]; }

        static readonly int[] SmallW = { 8, 8, 8, 16, 16, 32, 16, 16 }, SmallH = { 8, 8, 8, 16, 16, 32, 32, 32 }, BigW = { 16, 32, 64, 32, 64, 64, 32, 32 }, BigH = { 16, 32, 64, 32, 64, 64, 64, 32 };

        static void Sprites(PpuInput g, byte[] P)
        {
            int sel = g.R[1], size = sel >> 5, table = (sel & 7) << 14 & 0xffff, second = table + ((sel >> 3 & 3) + 1 << 13) & 0xffff; byte[] o = g.Oam;
            Buffer.BlockCopy(o, 0, P, CanoeState.Oam, 544); P[0x41f64] = 0;
            Bin.P16(P, 0x41f66, g.OamAddress); Bin.P16(P, 0x41f68, g.OamAddress < 0x200 ? g.OamAddress : g.OamAddress & 0x21f); Bin.P16(P, 0x41f6a, g.OamReload << 1); Bin.P16(P, 0x41f6c, g.OamLatch);
            P[0x41f6e] = (byte)(sel & 0x1f); P[0x41f6f] = (byte)(sel & 0xe0); Bin.P32(P, 0x41f70, (uint)table); Bin.P32(P, 0x41f74, (uint)(second - table & 0xffff)); Bin.P32(P, 0x41f78, 0);
            Bin.P16(P, 0x41f7c, SmallW[size] | BigW[size] << 8); Bin.P16(P, 0x41f7e, SmallH[size] | BigH[size] << 8); Bin.P16(P, 0x41f82, 0x7fff); Bin.P16(P, 0x41f84, 0x7fff); P[0x41f80] = (byte)(g.R[3] >> 7);
            P[0x43f44] = 1;   // sprite lists per line are out of date: Canoe rebuilds them before the next frame
            for (int i = 0; i < 128; i++)
            {
                int b = 0x44348 + 0x18 * i, a = o[4 * i + 3], hi = o[512 + i / 4] >> (i & 3) * 2, x = o[4 * i] - ((hi & 1) << 8), y = o[4 * i + 1], t = o[4 * i + 2]; bool big = (hi & 2) != 0;
                int w = big ? BigW[size] : SmallW[size], h = big ? BigH[size] : SmallH[size], n = x >= 0 ? Math.Min(w / 8, (256 - x) / 8 + 1) : Math.Max(0, (x + w + 7) / 8);
                if (y >= 240 && y + h <= 256 || x + w <= 0) n = 0;
                Bin.P32(P, b, 0x20000 + (uint)((a & 1) != 0 ? second : table)); Bin.P16(P, b + 4, t << 5); Bin.P16(P, b + 6, t | (a & 1) << 8); Bin.P16(P, b + 8, x); Bin.P16(P, b + 10, x + w);
                P[b + 12] = (byte)y; P[b + 13] = (byte)(a >> 1 & 7); P[b + 14] = (byte)((a >> 4 & 3) * 8 + 9); P[b + 15] = (byte)(a >> 6 & 1); P[b + 16] = (byte)(a >> 7);
                P[b + 17] = (byte)((a & 0x40) != 0 ? w - 2 : 1); P[b + 18] = (byte)((a & 0x80) != 0 ? h - 1 : 0); P[b + 19] = (byte)(big ? 1 : 0); P[b + 20] = (byte)w; P[b + 21] = (byte)h; P[b + 22] = (byte)n; P[b + 23] = (byte)(w / 8);
            }
        }

        // number of bytes that are not zero in each 2, 4 and 8 bit tile
        static void Tiles(byte[] v, byte[] P)
        {
            for (int t = 0; t < 4096; t++) { int n = 0; for (int i = 0; i < 16; i++) if (v[16 * t + i] != 0) n++; P[0x84 + t] = (byte)n; }
            for (int t = 0; t < 2048; t++) P[0x1084 + t] = (byte)(P[0x84 + 2 * t] + P[0x85 + 2 * t]);
            for (int t = 0; t < 1024; t++) P[0x1884 + t] = (byte)(P[0x1084 + 2 * t] + P[0x1085 + 2 * t]);
            for (int k = 0; k < 6; k++) for (int i = 0; i < 16; i++) P[0x10 + 16 * k + i] = (byte)(k % 2 == 0 ? 0xff : 0);
        }
    }
}
