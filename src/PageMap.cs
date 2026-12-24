// Canoe's memory maps (which 4 KB page of the 65816 address space is what) as they are when a game starts.
// They follow from the size and the layout of the cartridge alone; checked against states of all layouts.
using System;

namespace StateConv
{
    public static class PageMap
    {
        public const byte None = 0, Io = 1, WramPage = 2, Rom = 3, SramPage = 4;
        const uint Reg2 = 1, Reg4 = 2, SramIo = 3, HiSram = 4, Open = 5, Cx4 = 6, Iram = 7, BwRam = 8, BwBits = 9, BwWindow = 10, FxRam6 = 11, FxRam7 = 12;

        class Builder
        {
            public readonly Page[] M; public readonly int Size; readonly bool write; public bool Reads { get { return !write; } }
            public Builder(Page[] m, int size, bool w) { M = m; Size = size; write = w; }
            public void Set(int bank, int from, int to, byte tag, uint value, uint step) { for (int p = from; p <= to; p++) M[(write ? 0x1000 : 0) + bank * 16 + p] = new Page(tag, value + (uint)(p - from) * step); }
            public void Io(int bank, int from, int to, uint handler) { Set(bank, from, to, PageMap.Io, handler, 0); }
            public void RomAt(int bank, int from, int to, int at, int step, bool sa1 = false)
            {
                if (write) { Set(bank, from, to, None, 0, 0); return; }
                for (int p = from; p <= to; p++, at += step) Set(bank, p, p, Rom, (uint)(sa1 && at == Size && Size == 0x300000 ? at : Mirror(at, Size)), 0);
            }
        }

        public static int Mirror(int at, int size) { return at < size ? at : at % size; }

        public static Page[] Make(GameInfo g)
        {
            var m = new Page[0x2000]; for (int i = 0; i < m.Length; i++) m[i] = new Page(0, 0);
            for (int w = 0; w < 2; w++)
            {
                var b = new Builder(m, g.Rom.Length, w == 1);
                for (int k = 0; k < 256; k++)
                {
                    if (g.Chip == "SA1") Sa1(b, k); else if (g.HiRom || g.ExHiRom) Hi(b, k, g); else Lo(b, k, g);
                }
                b.Set(0x7e, 0, 15, WramPage, 0, 0x1000); b.Set(0x7f, 0, 15, WramPage, 0x10000, 0x1000);
            }
            return m;
        }

        // the SA-1's own view
        public static void MakeSa1(GameInfo g, out Page[] read, out Page[] write)
        {
            read = new Page[0x1000]; write = new Page[0x1000];
            for (int w = 0; w < 2; w++)
            {
                var m = new Page[0x2000]; for (int i = 0; i < m.Length; i++) m[i] = new Page(0, 0); var b = new Builder(m, g.Rom.Length, w == 1);
                for (int k = 0; k < 256; k++) { Sa1(b, k); if ((k & 0x40) == 0) { b.Io(k, 0, 0, Iram); b.Set(k, 1, 1, None, 0, 0); } if (k >= 0x60 && k < 0x70) b.Io(k, 0, 15, BwBits); }
                Array.Copy(m, w * 0x1000, w == 0 ? read : write, 0, 0x1000);
            }
        }

        static void System(Builder b, int k) { b.Set(k, 0, 1, WramPage, 0, 0x1000); b.Io(k, 2, 3, Reg2); b.Io(k, 4, 5, Reg4); }

        static void Lo(Builder b, int k, GameInfo g)
        {
            // Canoe knows this cartridge's own layout
            if (g.Title.StartsWith("DERBY STALLION 96") && k >= 0xa0) { if (k >= 0xc0) { b.RomAt(k, 0, 15, (k & 15) << 16 | (k < 0xe0 ? 0x200000 : 0), 0x1000); if (!b.Reads) { if (k < 0xf0 || k >= 0xfe) b.Set(k, 6, 7, SramPage, 0, 0x1000); else b.Io(k, 0, 7, SramIo); } return; } System(b, k); b.Set(k, 6, 7, SramPage, 0, 0x1000); b.RomAt(k, 8, 15, (k & 0x1f) * 0x8000, 0x1000); return; }
            int n = k & 0x3f; bool dsp = g.Chip.StartsWith("DSP");
            if ((k & 0x40) == 0)
            {
                System(b, k); b.RomAt(k, 8, 15, n * 0x8000, 0x1000);
                if (g.Chip == "SFX") b.Io(k, 6, 7, FxRam6); else if (g.Chip == "SDD1") b.Io(k, 6, 7, HiSram); else if (g.Chip == "CX4") b.Io(k, 6, 7, Cx4); else if (dsp) { b.Io(k, 6, 7, Open); if (n >= 0x30 && k < 0x80) b.Io(k, 8, 15, Open); } else b.Set(k, 6, 7, SramPage, 0, 0x1000);
                return;
            }
            if (g.Chip == "SDD1") { if (k >= 0xc0) b.RomAt(k, 0, 15, n << 16, 0x1000); else { b.Set(k, 0, 15, None, 0, 0); if (k >= 0x70 && k < 0x74) b.Io(k, 0, 15, SramIo); } return; }
            if (g.Chip == "SFX" && k < 0x70) { for (int p = 0; p < 16; p++) b.Set(k, p, p, b.Reads ? Rom : None, b.Reads ? (uint)(n << 16 | p << 12) : 0, 0); return; }
            if (g.Chip == "SFX" && k < 0x72) { b.Io(k, 0, 15, FxRam7); return; }
            if (g.Chip == "SFX") for (int p = 8; p < 16; p++) b.Set(k, p, p, b.Reads ? Rom : None, b.Reads && k < 0x80 ? (uint)(k << 16 | p << 12) - 0x400000 : b.Reads ? (uint)Mirror((k & 0x7f) * 0x8000 + (p - 8) * 0x1000, b.Size) : 0, 0);
            else b.RomAt(k, 8, 15, (k & 0x7f) * 0x8000, 0x1000);
            if (n >= 0x30 && n < 0x3e) b.Io(k, 0, 7, SramIo);
            else { b.RomAt(k, 0, 7, n * 0x4000, 0x800); if (!dsp) b.Set(k, 6, 7, SramPage, 0, 0x1000); if (g.Chip == "ST010" && n >= 0x20) b.Io(k, 0, 3, b.Reads ? Open : BwBits); }
        }

        static void Hi(Builder b, int k, GameInfo g)
        {
            int n = k & 0x3f, at = n << 16; if (g.ExHiRom && k < 0x80) at = 0x400000 + at % (b.Size - 0x400000);
            if ((k & 0x40) != 0) { b.RomAt(k, 0, 15, at, 0x1000); return; }
            System(b, k); b.RomAt(k, 8, 15, g.Chip == "DSP1" && b.Size > 0x80000 ? n * 0x8000 : at + 0x8000, 0x1000);   // (Battle Racers)
            if (n >= 0x30) b.Io(k, 6, 7, HiSram); else if (g.Chip == "DSP1") b.Io(k, 6, 7, Open); else b.Set(k, 6, 7, None, 0, 0);
        }

        static void Sa1(Builder b, int k)
        {
            int n = k & 0x3f;
            if ((k & 0x40) != 0) { if (k >= 0xc0) b.RomAt(k, 0, 15, n << 16, 0x1000, true); else { b.Set(k, 0, 15, None, 0, 0); if (k < 0x44) b.Io(k, 0, 15, BwRam); } return; }
            System(b, k); b.Io(k, 3, 3, Iram); b.Io(k, 6, 7, BwWindow); b.RomAt(k, 8, 15, (n + (k >= 0x80 ? 0x40 : 0)) * 0x8000, 0x1000, true);
        }
    }
}
