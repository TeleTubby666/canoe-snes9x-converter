// snes9x snapshot -> Canoe suspend state.
// 'b' is a state of the same game to start from (a real one, or one made by CanoeBase from the ROM): memory maps, ROM data and
// Canoe's constants come from there, everything that belongs to the moment comes from the snapshot.
using System;
using System.Collections.Generic;

namespace StateConv
{
    public static class S9xToCanoe
    {
        const int Line = 1364;

        public static CanoeState Convert(Snapshot s, CanoeState b, GameInfo game, List<string> warn)
        {
            var c = b.Clone(); byte[] S = c.S, f = s.Raw["FIL"]; if (f.Length < 0x6000) throw new ConvException(T.S9xBroken);
            Buffer.BlockCopy(Bin.Fit(s.Raw["RAM"], 0x20000), 0, S, CanoeState.Wram, 0x20000);
            byte[] sram = s.Raw.ContainsKey("SRA") ? s.Raw["SRA"] : new byte[0]; c.Sram = Bin.Fit(sram, c.Sram.Length);
            Cpu(s, c, f); Timing(s, c, f, warn); PpuInput g = Ppu(s, f); CanoePpu.Write(g, c.P); Buffer.BlockCopy(g.Vram, 0, c.V, 0, 0x10000); Dma(s, c); CanoeSound.Write(SoundState.Read(s), c);
            Bin.P16(S, 0x54de4, (int)s["PPU", "WRAM"]); S[0x54de6] = (byte)(s["PPU", "WRAM"] >> 16 & 1);
            FastRom(c, (f[0x420d] & 1) != 0);
            Chips.ToCanoe(s, c, game, warn);
            return c;
        }

        static void Cpu(Snapshot s, CanoeState c, byte[] f)
        {
            byte[] S = c.S; const string r = "REG"; S[0x3a] = (byte)s[r, "PB"]; S[0x5e] = (byte)s[r, "DB"]; Bin.P16(S, 0x38, (int)s[r, "PCw"]); Bin.P16(S, 0x62, (int)s[r, "A.W"]); Bin.P16(S, 0x5c, (int)s[r, "D.W"]);
            Bin.P16(S, 0x60, (int)s[r, "S.W"]); Bin.P16(S, 0x58, (int)s[r, "X.W"]); Bin.P16(S, 0x5a, (int)s[r, "Y.W"]); int p = (int)s[r, "P.W"]; S[0x3c] = (byte)p; Chips.SetCpuFlags(S, 0, p);
        }

        // Canoe's line events, times in 1/256 master clocks: end of the visible part, start of H-blank, end of the line, H-IRQ
        static void Timing(Snapshot s, CanoeState c, byte[] f, List<string> warn)
        {
            byte[] S = c.S; int cycles = (int)s["CPU", "Cycles"], line = (int)s["CPU", "V_Counter"], lines = c.Pal ? 312 : 262, en = f[0x4200], h = f[0x4207] | (f[0x4208] & 1) << 8, v = f[0x4209] | (f[0x420a] & 1) << 8;
            while (cycles >= Line) { cycles -= Line; line++; } if (cycles < 0) cycles = 0; if (line >= lines) line = 0;
            int time = cycles << 8; Bin.P32(S, 0x40, (uint)time); Bin.P32(S, 0x44, (uint)time); Bin.P16(S, 0x7a, line);
            S[0x72] = (byte)(f[0x4016] & 1); S[0x73] = (byte)en; S[0x74] = S[0x82] = f[0x4201]; S[0x83] = (byte)(en >> 7); S[0x84] = (byte)(en >> 5 & 1); S[0x85] = (byte)(en >> 4 & 1); S[0x86] = (byte)(en & 1);
            S[0x7f] = f[0x420c]; S[0x80] = 0; S[0x8e] = f[0x4202]; S[0x8f] = f[0x4203]; S[0x88] = f[0x4204]; S[0x89] = f[0x4205]; S[0x8a] = f[0x4206]; S[0x8c] = f[0x4214]; S[0x8d] = f[0x4215]; S[0x90] = f[0x4216]; S[0x91] = f[0x4217];
            Bin.P16(S, 0x92, h); Bin.P16(S, 0x94, v); int at = h * 0x400 + (3 * h >> 2) - 0x5800 + (h < 22 ? 0x55500 : 0); Bin.P32(S, 0x98, (uint)at); Bin.P32(S, 0x9c, (uint)(h >= 22 && h <= 340 ? v : v == 0 ? lines - 1 : v - 1)); S[0xa0] = (byte)((f[0x4210] & 0x80) != 0 ? 1 : 0);
            int[] ev = { 0x1c000, 0x3a800, 0x55500 }; int irq = (en & 0x10) != 0 ? at : 0, next = irq == 0 ? 0 : irq < ev[0] ? 0 : irq < ev[1] ? 1 : 2; Bin.P32(S, 0, 1); Bin.P32(S, 4, 2); Bin.P32(S, 8, 0); Bin.P32(S, 12, (uint)next); Bin.P32(S, 16, 0);
            for (int i = 0; i < 3; i++) Bin.P32(S, 0x14 + 4 * i, (uint)ev[i]); Bin.P32(S, 0x20, (uint)irq); Bin.P32(S, 0x24, 0); Bin.P16(S, 0x28, irq == 0 ? 0 : (next + 2) % 3); int first = time < ev[0] ? 0 : time < ev[1] ? 1 : 2, due = ev[first]; if (irq > time && irq < due) { first = 3; due = irq; } Bin.P16(S, 0x2c, first); Bin.P32(S, 0x30, (uint)due);
            bool nmi = s["CPU", "NMIPending"] != 0, tirq = s["CPU", "IRQLine"] != 0 || s["CPU", "IRQPending"] != 0 && s.Version < 7, ext = s["CPU", "IRQExternal"] != 0;
            // latched H/V counter with the low/high toggles of $213C/$213D: a state between the two reads (Super Chinese World 3) must go on with the high byte
            Bin.P16(S, 0x61058, (int)s["PPU", "HBeamPosLatched"]); Bin.P16(S, 0x6105a, (int)s["PPU", "VBeamPosLatched"]); S[0x6105c] = (byte)(s["PPU", "HBeamFlip"] != 0 ? 1 : 0); S[0x6105d] = (byte)(s["PPU", "VBeamFlip"] != 0 ? 1 : 0);
            S[0x6105e] = (byte)(s["PPU", "HVBeamCounterLatched"] != 0 ? 1 : 0); c.P[0x44f4d] = (byte)s["PPU", "OpenBus2"];
            // a timer IRQ that Canoe would have raised already, but snes9x is just about to
            if (!tirq && (en & 0x30) != 0)
            {
                int hp = (en & 0x10) != 0 ? h : 0, s9 = 4 * hp + (hp == 0 ? 10 : 14), mine = hp < 22 ? 0 : at / 256;
                if (((en & 0x20) == 0 || v == line) && cycles >= mine && cycles < s9) tirq = true;
            }
            S[0x61060] = (byte)((nmi ? 0x80 : 0) | (tirq || ext ? 0x40 : 0)); S[0x61064] = (byte)((nmi ? 0x80 : 0) | (tirq ? (en & 0x30) == 0x10 ? 0x40 : 0x20 : 0) | (ext ? 0x10 : 0)); S[0x61070] = (byte)(s["CPU", "WaitingForInterrupt"] != 0 ? 1 : 0); S[0x61071] = 0; Bin.P32(S, 0x61068, nmi ? 4u : 0u); Bin.P32(S, 0x6106c, 0); S[0x52] = 1;
        }

        static void FastRom(CanoeState c, bool fast)
        {
            for (int p = 0x800; p < 0x1000; p++) if (p >= 0xc00 || (p & 8) != 0) c.S[0x5cde8 + 2 * p + 1] = (byte)(fast ? 6 : 8);
        }

        static PpuInput Ppu(Snapshot s, byte[] f)
        {
            const string p = "PPU"; var g = new PpuInput(); byte[] r = g.R; Buffer.BlockCopy(f, 0x2100, r, 0, 0x34); Func<string, int> v = x => (int)s[p, x];
            // $2100-$2133 are in the register image, but snes9x's own variables are what it draws with
            r[0] = (byte)((v("ForcedBlanking") != 0 ? 0x80 : 0) | v("Brightness") & 15);
            r[1] = (byte)(v("OBJSizeSelect") << 5 | (v("OBJNameSelect") >> 13 & 3) << 3 | v("OBJNameBase") >> 14 & 3); r[3] = (byte)(v("OAMPriorityRotation") != 0 ? 0x80 : 0);
            r[5] = (byte)(v("BGMode") & 7 | (v("BG3Priority") != 0 ? 8 : 0)); r[0x0b] = r[0x0c] = 0; int inc = v("VMA.Increment");
            for (int n = 0; n < 4; n++)
            {
                string b = "BG[" + n + "]."; if (v(b + "BGSize") != 0) r[5] |= (byte)(0x10 << n); r[7 + n] = (byte)(v(b + "SCBase") >> 8 & 0xfc | v(b + "SCSize") & 3); r[0x0b + n / 2] |= (byte)((v(b + "NameBase") >> 12 & 15) << (n & 1) * 4);
                g.H[n] = v(b + "HOffset"); g.V[n] = v(b + "VOffset");
            }
            r[0x15] = (byte)((v("VMA.High") != 0 ? 0x80 : 0) | (v("VMA.FullGraphicCount") == 0 ? 0 : v("VMA.Shift") - 4 & 3) << 2 | (inc >= 128 ? 2 : inc >= 32 ? 1 : 0)); g.VmAddress = v("VMA.Address"); g.Prefetch = v("VRAMReadBuffer");
            string[] m = { "MatrixA", "MatrixB", "MatrixC", "MatrixD", "CentreX", "CentreY" }; for (int i = 0; i < 6; i++) g.M7[i] = v(m[i]) & 0xffff; g.M7H = v("M7HOFS"); g.M7V = v("M7VOFS");
            r[0x1a] = (byte)((v("Mode7HFlip") != 0 ? 1 : 0) | (v("Mode7VFlip") != 0 ? 2 : 0) | (v("Mode7Repeat") & 3) << 6);
            r[0x26] = (byte)v("Window1Left"); r[0x27] = (byte)v("Window1Right"); r[0x28] = (byte)v("Window2Left"); r[0x29] = (byte)v("Window2Right");
            g.FixedColour = v("FixedColourRed") & 31 | (v("FixedColourGreen") & 31) << 5 | (v("FixedColourBlue") & 31) << 10; g.CgAddress = v("CGADD") & 255; g.CgFlip = v("CGFLIP") != 0;
            g.OamAddress = (v("OAMAddr") & 0x1ff) << 1 | v("OAMFlip") & 1; g.OamReload = v("SavedOAMAddr") & 0x1ff; g.OamLatch = v("OAMWriteRegister") & 0xff;
            long[] cg = s.Array(p, "CGDATA"), oam = s.Array(p, "OAMData"); if (cg == null || oam == null) throw new ConvException(T.S9xBroken);
            for (int i = 0; i < 256; i++) Bin.P16(g.Cgram, 2 * i, (int)cg[i] & 0x7fff); for (int i = 0; i < 544; i++) g.Oam[i] = (byte)oam[i];
            g.Vram = Bin.Fit(s.Raw["VRA"], 0x10000); return g;
        }

        // the registers $43xx come from snes9x's own variables, its register image is not kept up to date there
        static void Dma(Snapshot s, CanoeState c)
        {
            byte[] S = c.S;
            for (int n = 0; n < 8; n++)
            {
                int o = CanoeState.Dma + n * CanoeState.DmaSize; string d = "dma[" + n + "]."; Func<string, int> v = x => (int)s["DMA", d + x]; Func<string, int, int> bit = (x, b) => v(x) != 0 ? 1 << b : 0;
                int ctl = bit("ReverseTransfer", 7) | bit("HDMAIndirectAddressing", 6) | bit("UnusedBit43x0", 5) | bit("AAddressDecrement", 4) | bit("AAddressFixed", 3) | v("TransferMode") & 7, count = v("DMACount_Or_HDMAIndirectAddress");
                Bin.P32(S, o, 1); Bin.P16(S, o + 4, v("AAddress")); S[o + 6] = (byte)v("ABank"); Bin.P16(S, o + 8, count); S[o + 10] = (byte)v("IndirectBank"); Bin.P16(S, o + 12, v("Address"));
                Bin.P32(S, o + 0x10, (uint)((ctl & 8) != 0 ? 0 : (ctl & 0x10) != 0 ? -1 : 1)); S[o + 0x14] = (byte)v("BAddress"); S[o + 0x1c] = (byte)ctl; S[o + 0x1a] = (byte)(ctl & 0x80); S[o + 0x1b] = (byte)(ctl & 7); S[o + 0x28] = (byte)(ctl & 0x40);
                Bin.P16(S, o + 0x18, count); Bin.P32(S, o + 0x20, 0xffffffff); S[o + 0x1d] = S[o + 0x24] = S[o + 0x2b] = 0; S[o + 0x29] = (byte)(v("Repeat") != 0 ? 0x80 : 0); S[o + 0x2a] = (byte)(v("LineCount") & 0x7f);
            }
        }
    }
}
