// Does a savestate belong to a ROM? A snes9x state does not name its game, but work RAM, video RAM and above all the sound memory
// are full of bytes copied straight from the ROM. Share of 8-byte samples found in the ROM, over 450 states: own ROM 0.14 and more (one game, Doraemon, 0), foreign ROM
// nearly always below 0.05 (games of one series or with the same sound driver reach more).
using System.Collections.Generic;

namespace StateConv
{
    public static class RomCheck
    {
        const int Step = 61, Few = 40; const double Limit = 0.1;

        public static double Share(byte[] rom, out int samples, params byte[][] mem)
        {
            var want = new Dictionary<ulong, int>(); samples = 0;
            foreach (byte[] m in mem) for (int p = 0; p + 8 <= m.Length; p += Step) { if (Kinds(m, p) < 7) continue; ulong v = 0; for (int i = 7; i >= 0; i--) v = v << 8 | m[p + i]; int n; want.TryGetValue(v, out n); want[v] = n + 1; samples++; }
            var maybe = new bool[1 << 16]; foreach (ulong v in want.Keys) maybe[(int)(v & 0xffff)] = true;   // cheap test on the first two bytes
            int found = 0; ulong w = 0; for (int i = 0; i < rom.Length; i++) { w = w >> 8 | (ulong)rom[i] << 56; int n; if (i >= 7 && maybe[(int)(w & 0xffff)] && want.TryGetValue(w, out n)) { found += n; want.Remove(w); } }
            return samples == 0 ? 0 : (double)found / samples;
        }

        static int Kinds(byte[] m, int p) { int n = 0; for (int i = 0; i < 8; i++) { int k = 0; while (k < i && m[p + k] != m[p + i]) k++; if (k == i) n++; } return n; }

        public static bool Foreign(byte[] rom, params byte[][] mem) { int n; double s = Share(rom, out n, mem); return n >= Few && s < Limit; }
        public static byte[][] Memory(Snapshot s) { var l = new List<byte[]>(); foreach (string k in new[] { "RAM", "VRA", "SND" }) { byte[] b; if (s.Raw.TryGetValue(k, out b)) l.Add(b); } return l.ToArray(); }
    }
}
