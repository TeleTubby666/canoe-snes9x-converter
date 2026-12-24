// Canoe suspend state -> snes9x snapshot.
// Canoe always saves at the start of V-blank (line 225 or 240), the same point where snes9x ends its frame.
using System;
using System.Collections.Generic;
using System.IO;

namespace StateConv
{
    public static class CanoeToS9x
    {
        const int OneDot = 4, IrqTrigger = 14;

        // version: 7 to 12, see Snapshot; game: header data of the ROM, null = unknown. Warnings are added to 'warn'.
        public static Snapshot Convert(CanoeState c, int version, GameInfo game, List<string> warn)
        {
            var s = new Snapshot { Version = version }; byte[] S = c.S, P = c.P;
            int line = c.VCounter, height = Bin.U16(P, 0x44f4e), cycles = Bin.S32(S, 0x40) >> 8;
            if (height != 224 && height != 239) height = 224;
            var ram = Bin.Sub(S, CanoeState.Aram, 0x10000); VcSamples.Restore(ram, game, warn); Buffer.BlockCopy(ram, 0, S, CanoeState.Aram, 0x10000);
            if (cycles < 0) cycles = 0; if (cycles > 1360) cycles = 1360;
            Timing(s, c, line, cycles, height); Cpu(s, c); Ppu(s, c, height, line); Dma(s, c);
            s.Raw["VRA"] = (byte[])c.V.Clone(); s.Raw["RAM"] = Bin.Sub(S, CanoeState.Wram, 0x20000);
            s.Raw["SRA"] = Bin.Fit(c.Sram, 0x20000); s.Raw["FIL"] = Registers(s, c); s.Raw["SND"] = Sound(c, cycles); if (version < 8) s.Raw["SND"] = OldSound(s.Raw["SND"], cycles);
            Chips.ToS9x(c, s, game, warn);
            var ctl = new Dictionary<string, long[]>(); s.Struct["CTL"] = ctl; s["CTL", "ver"] = version >= 10 ? 4 : 3;
            var inner = new long[60]; inner[26] = inner[37] = 1; s.SetArray("CTL", "internal", inner);
            s.SetArray("CTL", "port1_read_idx", new long[] { 16, 0 }); s.SetArray("CTL", "port2_read_idx", new long[] { 16, 0 });
            return s;
        }

        static void Cpu(Snapshot s, CanoeState c)
        {
            byte[] S = c.S; s["REG", "PB"] = S[0x3a]; s["REG", "DB"] = S[0x5e]; s["REG", "P.W"] = Chips.CpuFlags(S, 0); s["REG", "A.W"] = Bin.U16(S, 0x62); s["REG", "D.W"] = Bin.U16(S, 0x5c);
            s["REG", "S.W"] = Bin.U16(S, 0x60); s["REG", "X.W"] = Bin.U16(S, 0x58); s["REG", "Y.W"] = Bin.U16(S, 0x5a); s["REG", "PCw"] = Bin.U16(S, 0x38);
        }

        static void Timing(Snapshot s, CanoeState c, int line, int cycles, int height)
        {
            byte[] S = c.S; int fast = FastRom(c) ? 6 : 8, lines = c.Pal ? 312 : 262;
            s["CPU", "Cycles"] = s["CPU", "PrevCycles"] = cycles; s["CPU", "V_Counter"] = line; s["CPU", "Flags"] = 1 << 4;   // SCAN_KEYS_FLAG: end of a frame
            s["CPU", "MemSpeed"] = fast; s["CPU", "MemSpeedx2"] = fast * 2; s["CPU", "FastROMSpeed"] = fast;
            int[] pos = { 20, 512, 538, 1096, 1106, 1364 }, ev = { 4, 5, 6, 1, 2, 3 }; int k = 0; while (k < 5 && cycles >= pos[k]) k++;
            s["CPU", "WhichEvent"] = ev[k]; s["CPU", "NextEvent"] = pos[k];
            s["PPU", "HBeamPosLatched"] = Bin.U16(S, 0x61058); s["PPU", "VBeamPosLatched"] = Bin.U16(S, 0x6105a); s["PPU", "HBeamFlip"] = S[0x6105c] & 1; s["PPU", "VBeamFlip"] = S[0x6105d] & 1;
            s["PPU", "HVBeamCounterLatched"] = S[0x6105e] & 1; s["PPU", "OpenBus2"] = c.P[0x44f4d];
            s["CPU", "WaitingForInterrupt"] = S[0x61070] != 0 ? 1 : 0;
            // $61060: bit 7 = NMI, bit 6 = IRQ line; $61064: bit 7 = NMI source, bits 5/6 = V/H timer, bit 4 = cartridge chip
            bool nmi = (S[0x61060] & 0x80) != 0 && (S[0x61064] & 0x80) != 0, irq = (S[0x61060] & 0x40) != 0;
            s["CPU", "NMIPending"] = nmi ? 1 : 0; s["CPU", "IRQLine"] = irq && (S[0x61064] & 0x60) != 0 ? 1 : 0; s["CPU", "IRQExternal"] = irq && (S[0x61064] & 0x10) != 0 ? 1 : 0;
            string t = "TIM"; int htime = Bin.U16(S, 0x92) & 0x1ff, vtime = Bin.U16(S, 0x94) & 0x1ff; bool hen = (S[0x73] & 0x10) != 0, ven = (S[0x73] & 0x20) != 0;
            s[t, "H_Max_Master"] = s[t, "H_Max"] = 1364; s[t, "V_Max_Master"] = s[t, "V_Max"] = lines; s[t, "HBlankStart"] = 1096; s[t, "HBlankEnd"] = 4; s[t, "HDMAInit"] = 20;
            s[t, "HDMAStart"] = 1106; s[t, "NMITriggerPos"] = nmi ? Math.Max(12, cycles) : 0xffff; s[t, "WRAMRefreshPos"] = 538; s[t, "RenderPos"] = 512; s[t, "DMACPUSync"] = 18;
            s[t, "NMIDMADelay"] = 24; s[t, "IRQTriggerCycles"] = IrqTrigger;
            int hpos = htime * OneDot + IrqTrigger - (htime != 0 ? 0 : OneDot) + (htime > 322 ? 2 : 0) + (htime > 326 ? 2 : 0), next = 0x0fffffff;
            if (hen || ven)
            {
                if (ven && vtime >= lines) { }
                else if (!ven) { next = hpos; if (cycles > hpos - IrqTrigger) next += 1364; }
                else { int at = hen ? hpos : IrqTrigger - OneDot, d = vtime - line; if (d < 0 || d == 0 && at < cycles) d += lines; next = d * 1364 + at; }
            }
            s[t, "NextIRQTimer"] = next;
            s["PPU", "HTimerEnabled"] = hen ? 1 : 0; s["PPU", "VTimerEnabled"] = ven ? 1 : 0; s["PPU", "HTimerPosition"] = hpos; s["PPU", "VTimerPosition"] = vtime;
            s["PPU", "IRQHBeamPos"] = htime; s["PPU", "IRQVBeamPos"] = vtime;
        }

        static bool FastRom(CanoeState c) { return c.S[0x5cde8 + 2 * 0x808 + 1] == 6 || c.S[0x5cde8 + 2 * 0xc08 + 1] == 6; }   // speed of $80:8000 / $C0:8000

        // the PPU registers as last written, from Canoe's decoded state
        public static byte[] PpuRegs(CanoeState c)
        {
            byte[] P = c.P, r = new byte[0x40]; int fc = Bin.U16(P, 0x226152);
            r[0x00] = (byte)((P[0x45290] != 0 ? 0x80 : 0) | P[0x45291] & 15); r[0x01] = (byte)(P[0x41f6e] | P[0x41f6f]);
            r[0x02] = (byte)(Bin.U16(P, 0x41f6a) >> 1); r[0x03] = (byte)(Bin.U16(P, 0x41f6a) >> 9 & 1 | (P[0x41f80] != 0 ? 0x80 : 0));
            r[0x05] = P[0x225f30]; r[0x06] = P[0x225f34];
            for (int n = 0; n < 4; n++)
            {
                int b = CanoeState.Bg + n * CanoeState.BgSize; uint tl = Bin.U32(P, b + 0x40);
                r[7 + n] = (byte)(P[b + 0x11] >> 1 & 0xfc | (Bin.U32(P, b + 0x44) != tl ? 1 : 0) | (Bin.U32(P, b + 0x48) != tl ? 2 : 0));
                r[0x0b + n / 2] |= (byte)((P[b + 0x13] >> 2 & 7) << (n & 1) * 4);
            }
            int inc = Bin.U16(P, P[0] != 0 ? 6 : 4) / 2;   // P+4/+6 = step after a write to $2118/$2119
             r[0x15] = (byte)((P[0] != 0 ? 0x80 : 0) | (P[1] & 3) << 2 | (inc >= 128 ? 2 : inc >= 32 ? 1 : 0));
            r[0x16] = (byte)(Bin.U16(P, 2) >> 1); r[0x17] = (byte)(Bin.U16(P, 2) >> 9);
            r[0x1a] = (byte)(P[0x225f4e] & 1 | (P[0x225f4d] & 1) << 1 | (P[0x225f4f] & 3) << 6); r[0x21] = (byte)(Bin.U16(P, 0x225f50) >> 1);
            for (int i = 0; i < 3; i++) r[0x23 + i] = P[0x226578 + i];
            for (int i = 0; i < 4; i++) r[0x26 + i] = P[0x226584 + i];
            r[0x2a] = P[0x226580]; r[0x2b] = P[0x226581]; r[0x2c] = P[0x44fda]; r[0x2d] = P[0x44f59]; r[0x2e] = P[0x44fdc]; r[0x2f] = P[0x44f5c];
            r[0x30] = (byte)(P[0x226593] & 1 | (P[0x226592] & 1) << 1 | (P[0x44f5e] & 3) << 4 | (P[0x44fde] & 3) << 6); r[0x31] = P[0x226596];
            r[0x32] = (byte)(0x80 | fc >> 10 & 31); r[0x33] = (byte)((Bin.U16(P, 0x44f4e) > 224 ? 4 : 0) | (P[0x22659d] & 1) << 6);
            return r;
        }

        static void Ppu(Snapshot s, CanoeState c, int height, int line)
        {
            byte[] P = c.P, r = PpuRegs(c); const string p = "PPU";
            s[p, "VMA.High"] = r[0x15] >> 7; s[p, "VMA.Increment"] = new[] { 1, 32, 128, 128 }[r[0x15] & 3]; s[p, "VMA.Address"] = Bin.U16(P, 2) >> 1;
            int remap = r[0x15] >> 2 & 3; if (remap != 0) { int n = 16 << remap; s[p, "VMA.FullGraphicCount"] = n; s[p, "VMA.Mask1"] = n * 8 - 1; s[p, "VMA.Shift"] = 4 + remap; }
            s[p, "VRAMReadBuffer"] = Bin.U16(P, 8);
            s[p, "WRAM"] = Bin.U16(c.S, 0x54de4) | (c.S[0x54de6] & 1) << 16;
            for (int n = 0; n < 4; n++)
            {
                string b = "BG[" + n + "]."; int o = CanoeState.Bg + n * CanoeState.BgSize;
                s[p, b + "SCBase"] = (r[7 + n] & 0x7c) << 8; s[p, b + "SCSize"] = r[7 + n] & 3; s[p, b + "HOffset"] = Bin.U16(P, o + 4); s[p, b + "VOffset"] = Bin.U16(P, o + 6);
                s[p, b + "BGSize"] = r[5] >> (4 + n) & 1; s[p, b + "NameBase"] = (r[0x0b + n / 2] >> (n & 1) * 4 & 7) << 12;
            }
            s[p, "BGMode"] = r[5] & 7; s[p, "BG3Priority"] = (r[5] & 15) == 9 ? 1 : 0;
            s[p, "CGFLIP"] = P[0x225f50] & 1; s[p, "CGADD"] = r[0x21];
            var cg = new long[256]; for (int i = 0; i < 256; i++) cg[i] = Bin.U16(P, CanoeState.Cgram + 2 * i) & 0x7fff; s.SetArray(p, "CGDATA", cg);
            if ((P[0x225f50] & 1) != 0) s[p, "CGSavedByte"] = P[CanoeState.Cgram + (Bin.U16(P, 0x225f50) & 0x1fe)];
            for (int i = 0; i < 128; i++)
            {
                int o = CanoeState.Oam + 4 * i, a = P[o + 3], hi = P[CanoeState.Oam + 512 + i / 4] >> (i & 3) * 2; string b = "OBJ[" + i + "].";
                s[p, b + "HPos"] = P[o] | ((hi & 1) != 0 ? 0xff00 : 0); s[p, b + "VPos"] = P[o + 1]; s[p, b + "HFlip"] = a >> 6 & 1; s[p, b + "VFlip"] = a >> 7;
                s[p, b + "Name"] = P[o + 2] | (a & 1) << 8; s[p, b + "Priority"] = a >> 4 & 3; s[p, b + "Palette"] = a >> 1 & 7; s[p, b + "Size"] = hi >> 1 & 1;
            }
            var oam = new long[544]; for (int i = 0; i < 544; i++) oam[i] = P[CanoeState.Oam + i]; s.SetArray(p, "OAMData", oam);
            s[p, "OBJNameBase"] = (r[1] & 3) << 14; s[p, "OBJNameSelect"] = (r[1] >> 3 & 3) << 13; s[p, "OBJSizeSelect"] = r[1] >> 5;
            int addr = Bin.U16(P, 0x41f66); bool rot = P[0x41f80] != 0;
            s[p, "OAMAddr"] = addr >> 1; s[p, "OAMFlip"] = addr & 1; s[p, "SavedOAMAddr"] = Bin.U16(P, 0x41f6a) >> 1; s[p, "OAMPriorityRotation"] = rot ? 1 : 0;
            s[p, "OAMWriteRegister"] = Bin.U16(P, 0x41f6c); int first = rot ? (Bin.U16(P, 0x41f6a) >> 1 & 0xfe) >> 1 : 0; s[p, "FirstSprite"] = first; s[p, "LastSprite"] = first - 1 & 127;
            s[p, "GunVLatch"] = 1000;
            s[p, "Mode7HFlip"] = r[0x1a] & 1; s[p, "Mode7VFlip"] = r[0x1a] >> 1 & 1; s[p, "Mode7Repeat"] = r[0x1a] >> 6;
            string[] m = { "MatrixA", "MatrixB", "MatrixC", "MatrixD", "CentreX", "CentreY" }; for (int i = 0; i < 6; i++) s[p, m[i]] = Bin.U16(P, 0x225f38 + 2 * i);
            bool m7 = (r[5] & 7) == 7; s[p, "M7HOFS"] = (m7 ? Bin.U16(P, 0x45078) : Bin.U16(P, 0x45074)) << 19 >> 19; s[p, "M7VOFS"] = (m7 ? Bin.U16(P, 0x4507a) - 1 : Bin.U16(P, 0x45076)) << 19 >> 19;   // Canoe keeps the line above
            s[p, "Mosaic"] = (r[6] >> 4) + 1; s.SetArray(p, "BGMosaic", new long[] { r[6] & 1, r[6] & 2, r[6] & 4, r[6] & 8 });
            s[p, "Window1Left"] = r[0x26]; s[p, "Window1Right"] = r[0x27]; s[p, "Window2Left"] = r[0x28]; s[p, "Window2Right"] = r[0x29]; s[p, "RecomputeClipWindows"] = 1;
            for (int i = 0; i < 6; i++)
            {
                int w = r[0x23 + i / 2] >> (i & 1) * 4;
                s[p, "ClipWindow1Enable[" + i + "]"] = w >> 1 & 1; s[p, "ClipWindow2Enable[" + i + "]"] = w >> 3 & 1; s[p, "ClipWindow1Inside[" + i + "]"] = ~w & 1; s[p, "ClipWindow2Inside[" + i + "]"] = ~w >> 2 & 1;
                s[p, "ClipWindowOverlapLogic[" + i + "]"] = (i < 4 ? r[0x2a] >> i * 2 : r[0x2b] >> (i - 4) * 2) & 3;
            }
            int fc = Bin.U16(P, 0x226152); s[p, "FixedColourRed"] = fc & 31; s[p, "FixedColourGreen"] = fc >> 5 & 31; s[p, "FixedColourBlue"] = fc >> 10 & 31;
            s[p, "ForcedBlanking"] = r[0] >> 7; s[p, "Brightness"] = r[0] & 15; s[p, "ScreenHeight"] = height; s[p, "Need16x8Mulitply"] = 1;
            if (line <= height) s[p, "HDMA"] = c.S[0x7f];
        }

        static void Dma(Snapshot s, CanoeState c)
        {
            for (int n = 0; n < 8; n++)
            {
                int o = CanoeState.Dma + n * CanoeState.DmaSize; byte[] S = c.S; int ctl = S[o + 0x1c]; string d = "dma[" + n + "].", k = "DMA";
                s[k, d + "ReverseTransfer"] = ctl >> 7; s[k, d + "HDMAIndirectAddressing"] = ctl >> 6 & 1; s[k, d + "UnusedBit43x0"] = ctl >> 5 & 1; s[k, d + "AAddressFixed"] = ctl >> 3 & 1;
                s[k, d + "AAddressDecrement"] = ctl >> 4 & 1; s[k, d + "TransferMode"] = ctl & 7; s[k, d + "BAddress"] = S[o + 0x14]; s[k, d + "AAddress"] = Bin.U16(S, o + 4); s[k, d + "ABank"] = S[o + 6];
                s[k, d + "DMACount_Or_HDMAIndirectAddress"] = Bin.U16(S, o + 8); s[k, d + "IndirectBank"] = S[o + 10]; s[k, d + "Address"] = Bin.U16(S, o + 12);
                s[k, d + "Repeat"] = S[o + 0x29] != 0 ? 1 : 0; s[k, d + "LineCount"] = S[o + 0x2a] & 0x7f;
            }
        }

        static byte[] Registers(Snapshot s, CanoeState c)
        {
            var f = new byte[0x8000]; byte[] S = c.S; Buffer.BlockCopy(PpuRegs(c), 0, f, 0x2100, 0x40);
            for (int i = 0; i < 4; i++) f[0x2140 + i] = S[CanoeState.Aram + 0xf4 + i];
            f[0x2181] = S[0x54de4]; f[0x2182] = S[0x54de5]; f[0x2183] = (byte)(S[0x54de6] & 1); f[0x213f] = 0x80;
            f[0x4016] = f[0x4017] = (byte)(S[0x72] & 1);
            f[0x4200] = S[0x73]; f[0x4201] = S[0x82]; f[0x4202] = S[0x8e]; f[0x4203] = S[0x8f]; f[0x4204] = S[0x88]; f[0x4205] = S[0x89]; f[0x4206] = S[0x8a];
            f[0x4207] = S[0x92]; f[0x4208] = S[0x93]; f[0x4209] = S[0x94]; f[0x420a] = S[0x95]; f[0x420c] = S[0x7f]; f[0x420d] = (byte)(FastRom(c) ? 1 : 0);
            f[0x4210] = (byte)(S[0xa0] != 0 ? 0x82 : 2); f[0x4213] = S[0x82];   // not S[0x74]: that stays 0 when the game never writes $4201, and snes9x then no longer latches the H/V counter
            f[0x4214] = S[0x8c]; f[0x4215] = S[0x8d]; f[0x4216] = S[0x90]; f[0x4217] = S[0x91];
            for (int n = 0; n < 8; n++)
            {
                int o = CanoeState.Dma + n * CanoeState.DmaSize, r = 0x4300 + n * 16;
                f[r] = S[o + 0x1c]; f[r + 1] = S[o + 0x14]; for (int i = 0; i < 3; i++) { f[r + 2 + i] = S[o + 4 + i]; f[r + 5 + i] = S[o + 8 + i]; }
                f[r + 8] = S[o + 12]; f[r + 9] = S[o + 13]; f[r + 10] = (byte)((S[o + 0x29] != 0 ? 0x80 : 0) | S[o + 0x2a] & 0x7f);
            }
            return f;
        }

        // The 66560-byte sound block of snes9x 1.54 to 1.61 (versions 8 to 11): SMP state, DSP state, clocks. Newer versions convert it on loading.
        static byte[] Sound(CanoeState c, int cycles)
        {
            byte[] S = c.S, o = new byte[1024 * 65]; int A = CanoeState.Aram;
            Buffer.BlockCopy(S, A, o, 0, 0x10000); for (int i = 0; i < 4; i++) o[0xf4 + i] = S[0xac + i];
            int[] v = new int[41]; int psw = S[0xea], ctl = S[A + 0xf1];
            v[0] = (int)Math.Round((Bin.S32(S, 0xec) - Bin.S32(S, 0x40)) / 256.0 * 15664 / 328125); if (v[0] < -64 || v[0] > 64) v[0] = 0;
            v[3] = Bin.U16(S, 0xf0); v[4] = S[0xf5]; v[5] = S[0xf2]; v[6] = S[0xf4]; v[7] = S[0xf3];
            for (int i = 0; i < 8; i++) v[8 + i] = psw >> (7 - i) & 1;
            v[16] = ctl >> 7; v[17] = S[A + 0xf2]; v[18] = S[A + 0xf8]; v[19] = S[A + 0xf9]; if (v[18] == 0xff && v[19] == 0xff) v[18] = v[19] = 0;   // never written: 0 at power-on in snes9x (Battle Blaze runs code there)
            // timers: Canoe stores the time of the last tick and the period, in 64 kHz steps; now = next event - the lines and clocks left until it
            double left = (Bin.S16(S, 0xe0) * 1364.0 + (Bin.S32(S, 0xe4) - Bin.S32(S, 0x40)) / 256.0) / (21477272.0 / 64000), now = Bin.U32(S, 0xd8) - left;
            for (int k = 0; k < 3; k++)
            {
                int t = 20 + 5 * k, on = ctl >> k & 1, target = S[A + 0xfa + k], unit = k == 2 ? 1 : 8; v[t] = on; v[t + 1] = target; v[t + 4] = on != 0 ? S[A + 0xfd + k] & 15 : 0;
                double e = now - Bin.U32(S, 0xb0 + 12 * k), period = Bin.U32(S, 0xb4 + 12 * k); if (on == 0 || period <= 0) continue;
                if (e < 0) e = 0; if (e >= period) e = period - 0.1;
                v[t + 3] = (int)(e / unit) & 255; v[t + 2] = (int)((e - Math.Floor(e / unit) * unit) * 16);
            }
            for (int i = 0; i < 41; i++) Bin.P32(o, 0x10000 + 4 * i, (uint)v[i]);
            int p = 65700; Buffer.BlockCopy(S, CanoeState.Dsp, o, p, 128); p += 128;
            for (int n = 0; n < 8; n++) p = Voice(c, n, o, p);
            p += 32;   // echo history: 8 samples, starts silent
            o[p] = 1; p += 2; uint lfsr = Bin.U32(S, 0x201a4) & 0x7fff; Bin.P16(o, p, lfsr == 0 ? 0x4000 : (int)lfsr); p += 4;   // every_other_sample, kon, noise, counter
            int length = Bin.U16(S, 0x20186), start = Bin.S32(S, 0x20188), cur = Bin.S32(S, 0x2018c); Bin.P16(o, p, length > 0 && cur >= start && cur - start < length ? cur - start & ~3 : 0); Bin.P16(o, p + 2, length); p += 4;
            p += 2; o[p] = S[CanoeState.Dsp + 0x7c];   // phase, new_kon, endx_buf
            // What snes9x latched from the registers in the sample before. With 0 instead of the echo address it writes an echo sample into the first pages of the sound RAM,
            // over the sound program (Battle Blaze (Japan) went silent), and a voice that starts right now takes its sample from a wrong table.
            int d = CanoeState.Dsp, q = 65700 + 514 - 50; o[q + 15] = (byte)(S[d + 0x2d] & 0xfe); o[q + 16] = S[d + 0x3d]; o[q + 17] = S[d + 0x4d]; o[q + 18] = S[d + 0x5d]; o[q + 19] = S[d + 0x5c];
            o[q + 26] = S[d + 0x6d]; o[q + 27] = S[d + 0x6c]; Bin.P16(o, q + 40, S[d + 0x5d] << 8); Bin.P16(o, q + 46, (S[d + 0x6d] << 8) + Bin.U16(o, q + 6) & 0xffff);
            p = 65700 + 514; Bin.P32(o, p, (uint)cycles);
            for (int i = 0; i < 4; i++) o[p + 12 + i] = S[A + 0xf4 + i];
            return o;
        }

        // The sound block of snes9x 1.53 (version 7, blargg's snes_spc) from the later one: same DSP part, other SMP part; clocks count from the reference time, which is now.
        static byte[] OldSound(byte[] n, int cycles)
        {
            var o = new byte[n.Length]; int[] v = new int[41]; for (int i = 0; i < 41; i++) v[i] = Bin.S32(n, 0x10000 + 4 * i); Buffer.BlockCopy(n, 0, o, 0, 0x10000);
            int p = 0x10000, psw = 0; for (int i = 0; i < 8; i++) if (v[8 + i] != 0) psw |= 0x80 >> i;
            o[p + 1] = (byte)((v[16] != 0 ? 0x80 : 0) | (v[20] != 0 ? 1 : 0) | (v[25] != 0 ? 2 : 0) | (v[30] != 0 ? 4 : 0)); o[p + 2] = (byte)v[17]; o[p + 8] = (byte)v[18]; o[p + 9] = (byte)v[19];
            for (int i = 0; i < 4; i++) { o[p + 4 + i] = n[0xf4 + i]; o[p + 20 + i] = n[65700 + 514 + 12 + i]; } o[p + 24] = (byte)v[18]; o[p + 25] = (byte)v[19]; for (int k = 0; k < 3; k++) o[p + 10 + k] = (byte)v[21 + 5 * k];
            p += 32; Bin.P16(o, p, v[3]); o[p + 2] = (byte)v[5]; o[p + 3] = (byte)v[6]; o[p + 4] = (byte)v[7]; o[p + 5] = (byte)psw; o[p + 6] = (byte)v[4]; p += 8;
            Bin.P16(o, p, v[0]); p += 4; Buffer.BlockCopy(n, 65700, o, p, 514); p += 514;
            for (int k = 0; k < 3; k++) { Bin.P16(o, p, (k == 2 ? 16 : 128) - v[22 + 5 * k]); o[p + 2] = (byte)v[23 + 5 * k]; o[p + 3] = (byte)v[24 + 5 * k]; p += 5; }
            Bin.P32(o, p + 1, (uint)cycles); return o;
        }

        static int Voice(CanoeState c, int n, byte[] o, int p)
        {
            byte[] S = c.S; int b = CanoeState.Voices + n * CanoeState.VoiceSize, A = CanoeState.Aram, state = S[b + 0x88];
            var buf = new short[12]; int next = Bin.U16(S, b + 0x6e), interp = 0, brr = next, offset = 1;
            if (state != 0)
            {
                // Canoe: ring of 32 samples (+3 copied), blocks decoded to index 3-18 and 19-34, always at least 3 samples ahead of the position.
                // DSP: 12 samples = 3 groups of 4, the position lies in the first group.
                int pos = (int)(Bin.U32(S, b + 0x48) >> 16) & 31, half = pos & 16, group = ((pos + 1) & ~3) - 1, have = (half + 15 - group) / 4 + 1;
                interp = pos - group << 12 | Bin.U16(S, b + 0x48) >> 4;
                bool end = S[b + 0x8d] != 0, loop = S[b + 0x8e] != 0;
                for (int g = 0; g < 3 && g < have; g++) for (int i = 0; i < 4; i++) { int at = group + 4 * g + i; if (at < 0) at += 32; buf[4 * g + i] = (short)Bin.S16(S, b + 2 * at); }
                if (have > 3) { brr = next - 9; offset = 1 + 2 * (4 - (have - 3)); }
                else
                {
                    if (end) brr = loop ? Bin.U16(S, A + (Bin.U16(S, b + 0x6c) + 2 & 0xffff)) : next;
                    offset = 1 + 2 * (3 - have); int p1 = buf[4 * have - 1], p2 = buf[4 * have - 2];
                    if (have < 3 && !(end && !loop)) Brr.Decode(S, A, brr, 0, 4 * (3 - have), ref p1, ref p2, buf, 4 * have);
                }
            }
            for (int i = 0; i < 12; i++) Bin.P16(o, p + 2 * i, buf[i]); p += 24;
            int env = state == 0 ? 0 : Math.Max(0, Math.Min(0x7ff, Bin.S16(S, b + 0x60)));
            Bin.P16(o, p, interp); Bin.P16(o, p + 2, brr); Bin.P16(o, p + 4, env); Bin.P16(o, p + 6, env); o[p + 8] = 0; o[p + 9] = (byte)offset; o[p + 10] = 0;
            o[p + 11] = (byte)(state <= 2 ? 0 : state == 9 ? 1 : state == 10 ? 2 : 3);   // release, attack, decay, sustain
            o[p + 12] = (byte)(env >> 4); return p + 14;
        }
    }
}
