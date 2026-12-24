// Nintendo's Virtual Console ROMs (all built-in games of the Mini, and .sfrom files with PCM data) have their sound samples taken out: every BRR block is
// "PCMF", the sample number in the PCM section of the .sfrom (24 bit), and the old block's filter, loop and end bits. Canoe plays the PCM data;
// real sound hardware, and so snes9x, would play noise. Here the blocks in sound memory become real BRR again: from the PCM data (which is
// the decoded sample, so the result is exact), or from the original ROM, where the block is found by its row of filter/loop/end bits.
using System;
using System.Collections.Generic;

namespace StateConv
{
    public static class VcSamples
    {
        class Run { public int At, Blocks, Rom = -1; }
        static bool Tag(byte[] m, int p) { return p + 9 <= m.Length && m[p] == 'P' && m[p + 1] == 'C' && m[p + 2] == 'M' && m[p + 3] == 'F'; }

        public static void Restore(byte[] ram, GameInfo g, List<string> warn)
        {
            var runs = new List<Run>(); int all = 0, left = 0;
            for (int p = 0; p + 9 <= ram.Length; p++) if (Tag(ram, p)) { var r = new Run { At = p }; do { r.Blocks++; p += 9; } while (Tag(ram, p) && (ram[p - 2] & 1) == 0); p--; runs.Add(r); all += r.Blocks; }
            if (all == 0) return;
            if (g != null && g.Pcm != null) foreach (var r in runs) { if (!FromPcm(ram, r, g.Pcm)) left += r.Blocks; }
            else if (g != null)
            {
                Locate(ram, runs, g.Rom);
                foreach (var r in runs) if (r.Rom >= 0) Buffer.BlockCopy(g.Rom, r.Rom, ram, r.At, 9 * r.Blocks); else left += r.Blocks;
            }
            else left = all;
            if (left == all) warn.Add(T.VcNoSamples); else if (left > all / 50) warn.Add(T.F(T.VcSomeSamples, 100 * left / all));
        }

        static bool FromPcm(byte[] ram, Run r, short[] pcm)
        {
            int p1 = 0, p2 = 0;
            for (int k = 0; k < r.Blocks; k++)
            {
                int at = r.At + 9 * k, from = ram[at + 4] | ram[at + 5] << 8 | ram[at + 6] << 16, low = ram[at + 7] & 15; if (from + 16 > pcm.Length) return false;
                byte[] b = Encode(pcm, from, low, p1, p2); Buffer.BlockCopy(b, 0, ram, at, 9); var o = new short[16]; Brr.Decode(b, 0, 0, 0, 16, ref p1, ref p2, o, 0);
            }
            return true;
        }

        // the filter is known; of the 13 shifts one gives the samples back exactly
        static byte[] Encode(short[] pcm, int from, int low, int p1, int p2)
        {
            byte[] best = null; long bestErr = long.MaxValue; var o = new short[1];
            for (int shift = 0; shift <= 12 && bestErr > 0; shift++)
            {
                var b = new byte[9]; b[0] = (byte)(shift << 4 | low); int a1 = p1, a2 = p2; long err = 0;
                for (int i = 0; i < 16 && err < bestErr; i++)
                {
                    // the prediction with nibble 0, then the nibble next to the difference
                    int hi = 1 + i / 2, sl = (i & 1) == 0 ? 4 : 0, t1 = a1, t2 = a2; Brr.Decode(b, 0, 0, i, 1, ref t1, ref t2, o, 0); int step = 1 << shift, d = (int)Math.Round((short)(pcm[from + i] - o[0]) / (double)step), bn = 0; long be = long.MaxValue;
                    for (int n = Math.Max(-8, Math.Min(7, d - 1)); n <= Math.Max(-8, Math.Min(7, d + 1)); n++) { b[hi] = (byte)(b[hi] & ~(15 << sl) | (n & 15) << sl); t1 = a1; t2 = a2; Brr.Decode(b, 0, 0, i, 1, ref t1, ref t2, o, 0); long e = o[0] - pcm[from + i]; if (e * e < be) { be = e * e; bn = n; } }
                    b[hi] = (byte)(b[hi] & ~(15 << sl) | (bn & 15) << sl); Brr.Decode(b, 0, 0, i, 1, ref a1, ref a2, o, 0); err += be;
                }
                if (err < bestErr) { bestErr = err; best = b; }
            }
            return best;
        }

        // Long samples have only one place in the ROM. Samples uploaded together keep their distance, which places the short ones.
        static void Locate(byte[] ram, List<Run> runs, byte[] rom)
        {
            var order = new List<Run>(runs); order.Sort((a, b) => b.Blocks - a.Blocks); var delta = new List<int>();
            for (int round = 0; round < 2; round++) foreach (var r in order)
            {
                if (r.Rom >= 0) continue; foreach (int d in delta) if (Fits(ram, r, rom, r.At + d, r.Blocks / 16)) { r.Rom = r.At + d; break; }
                if (r.Rom >= 0 || r.Blocks < 16 || round > 0) continue; int found = -1, n = 0, first = ram[r.At + 7] & 15, second = ram[r.At + 16] & 15;
                for (int p = 0; p + 9 * r.Blocks <= rom.Length && n < 2; p++) if ((rom[p] & 15) == first && (rom[p + 9] & 15) == second && Fits(ram, r, rom, p, 0) && (n == 0 || !Equal(rom, p, found, 9 * r.Blocks))) { found = p; n++; }
                if (n == 1) { r.Rom = found; if (!delta.Contains(found - r.At)) delta.Add(found - r.At); }
            }
        }
        static bool Fits(byte[] ram, Run r, byte[] rom, int p, int wrong) { if (p < 0 || p + 9 * r.Blocks > rom.Length) return false; for (int k = 0; k < r.Blocks; k++) if (((rom[p + 9 * k] ^ ram[r.At + 9 * k + 7]) & 15) != 0 && --wrong < 0) return false; return true; }
        static bool Equal(byte[] m, int a, int b, int n) { for (int i = 0; i < n; i++) if (m[a + i] != m[b + i]) return false; return true; }
    }
}
