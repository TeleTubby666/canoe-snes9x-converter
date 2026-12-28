// Cartridge chips. Canoe -> snes9x and back for SA-1, Super FX, CX4, DSP-1 and the S-DD1's bank registers.
using System;
using System.Collections.Generic;

namespace StateConv
{
    public static partial class Chips
    {
        const int Sa = 0x4cbf0;                 // SA-1 object (S+40bf0) + c000: registers; its CPU has the layout of the main CPU, shifted by SaCpu (the flag bytes by one more)
        const int SaCpu = 0x4cbfc, SaPc = 0x40bf8;

        public static void ToS9x(CanoeState c, Snapshot s, GameInfo game, List<string> warn)
        {
            byte[] f = s.Raw["FIL"];
            if (c.FlagSa1 != 0) Sa1ToS9x(c, s, f);
            if (c.FlagFx != 0) FxToS9x(c, s, f);
            if (c.FlagCx4 != 0) { s.Raw["CX4"] = Bin.Sub(c.P, 0x2265c4, 0x2000); Buffer.BlockCopy(c.P, 0x2265c4, f, 0x6000, 0x2000); }
            if (c.FlagDsp1 != 0) Dsp1.ToS9x(c, s);
            string chip = game == null ? "" : game.Chip;
            if (chip == "SDD1") for (int i = 0; i < 4; i++) f[0x4804 + i] = (byte)(RomPage(c.Map, 0xc00 + i * 0x100) >> 20 & 7);
            if (chip == "SDD1" && game.FirstBank() != 0) warn.Add(T.PatchedRom);
            // chips that the original Canoe does not have: snes9x needs their blocks, but the chip starts idle
            if (chip == "DSP2" || c.FlagDsp1 != 0 && game == null) { s.Struct["DP2"] = new Dictionary<string, long[]>(); s["DP2", "waiting4command"] = 1; }
            if (chip == "DSP4" || c.FlagDsp1 != 0 && game == null) { s.Struct["DP4"] = new Dictionary<string, long[]>(); s["DP4", "waiting4command"] = 1; }
            if (chip == "ST010") s.Struct["ST0"] = new Dictionary<string, long[]>();
            if (chip == "OBC1") { s.Struct["OBC"] = new Dictionary<string, long[]>(); s.Raw["OBM"] = Bin.Fit(c.Sram, 0x2000); }
            if (chip == "SPC7110") s.Struct["S71"] = new Dictionary<string, long[]>();
            if (chip == "SRTC") { s.Struct["SRT"] = new Dictionary<string, long[]>(); s.Raw["CLK"] = new byte[20]; }
            if (chip == "DSP2" || chip == "DSP3" || chip == "DSP4" || chip == "ST010" || chip == "ST011" || chip == "ST018" || chip == "OBC1" || chip == "SPC7110" || chip == "SRTC")
                warn.Add(T.F(T.ChipIdle, chip));
        }

        static int RomPage(Page[] m, int page) { return m[page].Tag == 3 ? (int)m[page].Value : 0; }

        // value of a $2220-$2223 register from the pages Canoe made of it: bit 7 = the LoROM window follows the bank, too
        static byte SaBank(Page[] m, int n)
        {
            int hi = RomPage(m, 0xc00 + n * 0x100) >> 20 & 7, lo = RomPage(m, n * 0x200 + (n >= 2 ? 0x400 : 0) + 8) >> 20 & 7;
            return (byte)(hi | (lo == hi && lo != n ? 0x80 : 0));
        }

        static void Sa1ToS9x(CanoeState c, Snapshot s, byte[] f)
        {
            byte[] S = c.S, bw = s.Raw["SRA"]; Func<int, byte> r = x => S[Sa + x]; Buffer.BlockCopy(c.I, 0, f, 0x3000, 0x800);
            if (c.Sram.Length > 0) for (int i = c.Sram.Length; i < bw.Length; i++) bw[i] = bw[i % c.Sram.Length];   // BW-RAM is mirrored; snes9x addresses it without a mask
            byte cfr = r(0x8d), cie = r(0x8b), sfr = r(0x8c), sie = r(0x8a);
            f[0x2200] = (byte)(r(0x32) & 0x60 | cfr & 0x9f); f[0x2201] = sie; f[0x2202] = (byte)(~(sfr & sie) & 0xa0); f[0x2209] = (byte)(sfr & 0x5f);
            for (int i = 0; i < 6; i++) f[0x2203 + i] = r(0x84 + i);
            f[0x220a] = cie; f[0x220b] = (byte)(~(cfr & cie) & 0xf0); for (int i = 0; i < 4; i++) f[0x220c + i] = r(0x80 + i);
            f[0x2210] = r(0x94); for (int i = 0; i < 4; i++) { f[0x2212 + i] = r(0x96 + i); f[0x2220 + i] = SaBank(c.Map, i); }
            f[0x2224] = r(0x8e); f[0x2225] = r(0x8f); f[0x2226] = r(0x90); f[0x2227] = r(0x91); f[0x2228] = r(0x92); f[0x2229] = f[0x222a] = 0xff;
            f[0x2230] = r(0x9a); f[0x2231] = r(0x9b); for (int i = 0; i < 3; i++) { f[0x2232 + i] = r(0x9c + i); f[0x2235 + i] = r(0xa0 + i); }
            f[0x2238] = r(0xa4); f[0x2239] = r(0xa5); f[0x223f] = r(0x93); f[0x2250] = r(0xa7); for (int i = 0; i < 4; i++) f[0x2251 + i] = r(0xa8 + i);
            f[0x2258] = r(0xb9); for (int i = 0; i < 3; i++) f[0x2259 + i] = r(0xbc + i); f[0x2300] = (byte)(sfr & 0xa0); f[0x2301] = (byte)(cfr & 0xf0);
            s["CPU", "IRQExternal"] = (sfr & sie & 0xa0) != 0 ? 1 : 0;
            const string a = "SA1"; s.Struct[a] = new Dictionary<string, long[]>();
            s[a, "ShiftedPB"] = S[SaPc + 2] << 16; s[a, "ShiftedDB"] = S[SaCpu + 0x5e] << 16; s[a, "WaitingForInterrupt"] = S[Sa + 0x30] != 0 ? 1 : 0;
            s[a, "Executing"] = 1; s[a, "overflow"] = r(0xb8) >> 7; s[a, "in_char_dma"] = (r(0x9a) & 0xb0) == 0xb0 && r(0xa6) != 0 ? 1 : 0;
            s[a, "op1"] = Bin.U16(S, Sa + 0xa8); s[a, "op2"] = Bin.U16(S, Sa + 0xaa); s[a, "arithmetic_op"] = r(0xa7) & 3; s[a, "sum"] = (long)(BitConverter.ToUInt64(S, Sa + 0xb0) & 0xffffffffffUL);
            s[a, "VirtualBitmapFormat"] = (r(0x93) & 0x80) != 0 ? 2 : 4; s[a, "Cycles"] = s[a, "PrevCycles"] = s["CPU", "Cycles"] * 3;
            s[a, "HTimerIRQPos"] = f[0x2212] | f[0x2213] << 8; s[a, "VTimerIRQPos"] = f[0x2214] | f[0x2215] << 8; s[a, "VCounter"] = (r(0x94) & 0x80) == 0 ? c.VCounter : 0;
            s[a, "MemSpeed"] = 6; s[a, "MemSpeedx2"] = 12;
            const string g = "SAR"; s.Struct[g] = new Dictionary<string, long[]>();
            s[g, "PB"] = S[SaPc + 2]; s[g, "PCw"] = Bin.U16(S, SaPc); s[g, "DB"] = S[SaCpu + 0x5e]; s[g, "P.W"] = CpuFlags(S, SaCpu + 1);
            s[g, "A.W"] = Bin.U16(S, SaCpu + 0x62); s[g, "D.W"] = Bin.U16(S, SaCpu + 0x5c); s[g, "S.W"] = Bin.U16(S, SaCpu + 0x60); s[g, "X.W"] = Bin.U16(S, SaCpu + 0x58); s[g, "Y.W"] = Bin.U16(S, SaCpu + 0x5a);
        }

        // Canoe works with one byte per flag (its packed P is stale); bit 8 = emulation mode as in snes9x
        public static readonly int[,] Flags = { { 0x4b, 0x80 }, { 0x4f, 0x40 }, { 0x4d, 0x20 }, { 0x4e, 0x10 }, { 0x49, 8 }, { 0x50, 4 }, { 0x4a, 2 }, { 0x4c, 1 }, { 0x51, 0x100 } };
        public static int CpuFlags(byte[] S, int cpu) { int p = 0; for (int i = 0; i < 9; i++) if (S[cpu + Flags[i, 0]] != 0) p |= Flags[i, 1]; return p; }

        public static void SetCpuFlags(byte[] S, int cpu, int p) { for (int i = 0; i < 9; i++) S[cpu + Flags[i, 0]] = (byte)((p & Flags[i, 1]) != 0 ? 1 : 0); }

        // the chips' states that nobody can carry over
        static readonly string[] Lost = { "DSP2", "DSP3", "DSP4", "ST010", "ST011", "ST018", "OBC1", "SPC7110", "SRTC" };

        public static void ToCanoe(Snapshot s, CanoeState c, GameInfo game, List<string> warn)
        {
            byte[] f = s.Raw["FIL"]; string chip = game == null ? "" : game.Chip;
            if (c.FlagSa1 != 0) { Need(s, "SA1"); Need(s, "SAR"); Sa1ToCanoe(s, c, f, game); }
            if (c.FlagFx != 0) { Need(s, "SFX"); FxToCanoe(s, c, f); }
            if (c.FlagCx4 != 0) Buffer.BlockCopy(s.Raw.ContainsKey("CX4") ? s.Raw["CX4"] : Bin.Sub(f, 0x6000, 0x2000), 0, c.P, 0x2265c4, 0x2000);
            if (c.FlagDsp1 != 0) if (s.Struct.ContainsKey("DP1")) Dsp1.ToCanoe(s, c); else { Array.Clear(c.D, 0, c.D.Length); c.D[0] = 1; }
            // no valid bank numbers: the state comes from a version of the game without S-DD1 (Tales of Phantasia before the Canoe patch), so take the banks the ROM sets at its start
            if (chip == "SDD1")
            {
                bool set = false; for (int i = 1; i < 4; i++) set |= f[0x4804 + i] != f[0x4804]; for (int i = 0; i < 4; i++) set &= (f[0x4804 + i] & 0x78) == 0;
                int first = set ? 0 : game.FirstBank(); for (int i = 0; i < 4; i++) { c.S[0xa6 + i] = (byte)(set ? f[0x4804 + i] : first + i); Banks(c.Map, 0xc00 + i * 0x100, 0x100, (c.S[0xa6 + i] & 7) << 20, game.Rom.Length); }   // the register, which the program can read back, and its effect
                if (!set) game.CopyPatchCode(c.Sram);
            }
            if (Array.IndexOf(Lost, chip) >= 0) warn.Add(T.F(T.ChipIdleCanoe, chip));
        }

        static void Need(Snapshot s, string block) { if (!s.Struct.ContainsKey(block)) throw new ConvException(T.F(T.NoChipBlock, block)); }

        static void Banks(Page[] m, int first, int count, int at, int size) { for (int p = 0; p < count; p++) m[first + p] = new Page(3, (uint)(size > 0 ? PageMap.Mirror(at + p * 0x1000, size) : at + p * 0x1000)); }

        static void Sa1ToCanoe(Snapshot s, CanoeState c, byte[] f, GameInfo game)
        {
            byte[] S = c.S; const string a = "SA1", g = "SAR"; Action<int, int> w = (x, v) => S[Sa + x] = (byte)v; Buffer.BlockCopy(f, 0x3000, c.I, 0, 0x800);
            w(0x32, f[0x2200] & 0x60); w(0x8d, f[0x2301] & 0xf0 | f[0x2200] & 15); w(0x8a, f[0x2201]); w(0x8c, f[0x2300] & 0xa0 | f[0x2209] & 0x5f); w(0x8b, f[0x220a]);
            for (int i = 0; i < 6; i++) w(0x84 + i, f[0x2203 + i]); for (int i = 0; i < 4; i++) { w(0x80 + i, f[0x220c + i]); w(0x96 + i, f[0x2212 + i]); w(0xa8 + i, f[0x2251 + i]); }
            w(0x94, f[0x2210]); w(0x8e, f[0x2224]); w(0x8f, f[0x2225]); w(0x90, f[0x2226]); w(0x91, f[0x2227]); w(0x92, f[0x2228]); w(0x93, f[0x223f]); w(0x9a, f[0x2230]); w(0x9b, f[0x2231]);
            for (int i = 0; i < 3; i++) { w(0x9c + i, f[0x2232 + i]); w(0xa0 + i, f[0x2235 + i]); w(0xbc + i, f[0x2259 + i]); } w(0xa4, f[0x2238]); w(0xa5, f[0x2239]); w(0xa6, s[a, "in_char_dma"] != 0 ? 1 : 0); w(0xa7, f[0x2250]); w(0xb9, f[0x2258]);
            Bin.P16(S, Sa + 0xa8, (int)s[a, "op1"]); Bin.P16(S, Sa + 0xaa, (int)s[a, "op2"]); long sum = s[a, "sum"] & 0xffffffffffL; Bin.P32(S, Sa + 0xb0, (uint)sum); Bin.P32(S, Sa + 0xb4, (uint)(sum >> 32)); w(0xb8, s[a, "overflow"] != 0 ? 0x80 : 0);
            int size = c.Sram.Length; Bin.P32(S, Sa + 0x44, size == 0 ? 0 : (uint)((f[0x2224] & 0x1f) * 0x2000 % size)); Bin.P32(S, Sa + 0x48, size == 0 ? 0 : (uint)((f[0x2225] & 0x7f) * 0x2000 % size)); Bin.P32(S, Sa + 0x4c, size == 0 ? 0 : (uint)size - 1); Bin.P32(S, Sa + 0x50, (uint)size);
            // its CPU
            Bin.P16(S, SaPc, (int)s[g, "PCw"]); S[SaPc + 2] = (byte)s[g, "PB"]; int p = (int)s[g, "P.W"]; S[SaPc + 4] = (byte)p; SetCpuFlags(S, SaCpu + 1, p); S[SaCpu + 0x5e] = (byte)s[g, "DB"]; Bin.P32(S, SaPc + 8, 0); w(0x30, s[a, "WaitingForInterrupt"] != 0 ? 1 : 0); w(0x31, 0);
            Bin.P16(S, SaCpu + 0x62, (int)s[g, "A.W"]); Bin.P16(S, SaCpu + 0x5c, (int)s[g, "D.W"]); Bin.P16(S, SaCpu + 0x60, (int)s[g, "S.W"]); Bin.P16(S, SaCpu + 0x58, (int)s[g, "X.W"]); Bin.P16(S, SaCpu + 0x5a, (int)s[g, "Y.W"]);
            w(0x5f, 1); w(0x60, 0); w(0x61, 0); w(0x62, 0); w(0x78, 0); Bin.P16(S, Sa + 0x7a, 0);
            // ROM banks: $C0-$FF always, the LoROM window only with bit 7 of the register
            int rom = game == null ? 0 : game.Rom.Length;
            for (int i = 0; i < 4; i++) foreach (Page[] m in new[] { c.Map, c.Sa1Read })
            {
                int reg = f[0x2220 + i], at = (reg & 7) << 20, low = (reg & 0x80) != 0 ? at : i << 20, bank = i * 0x200 + (i >= 2 ? 0x400 : 0); Banks(m, 0xc00 + i * 0x100, 0x100, at, rom);
                for (int k = 0; k < 32; k++) Banks(m, bank + 16 * k + 8, 8, low + k * 0x8000, rom);
            }
            Sleep(c, f, game);
        }

        // Canoe lets the SA-1 sleep in a loop that waits for the main CPU (a load and a branch back to it, or a branch to itself) until something is
        // written; if it is resumed inside such a loop without the sleep flags, some games (Kirby's Dream Land 3) hang.
        static void Sleep(CanoeState c, byte[] f, GameInfo game)
        {
            byte[] S = c.S; int pc = Bin.U16(S, SaPc), pb = S[SaPc + 2] << 16; if (game == null) return;
            Func<int, int> read = a =>
            {
                int o = a & 0xffff, bank = a >> 16; if (bank >= 0x40 && bank < 0x44) return c.Sram.Length == 0 ? -1 : c.Sram[(a & 0x3ffff) % c.Sram.Length];
                if ((bank & 0x40) == 0) { if (o < 0x800 || o >= 0x3000 && o < 0x3800) return c.I[o & 0x7ff]; if (o >= 0x6000 && o < 0x8000 && c.Sram.Length > 0 && (f[0x2225] & 0x80) == 0) return c.Sram[(int)Bin.U32(S, Sa + 0x48) + o - 0x6000 & c.Sram.Length - 1]; }
                Page p = c.Sa1Read[a >> 12]; long r = p.Tag == 3 ? p.Value + (o & 0xfff) : -1; return r >= 0 && r < game.Rom.Length ? game.Rom[r] : -1;
            };
            if (read(pb | pc) == 0x80 && read(pb | pc + 1) == 0xfe) { S[Sa + 0x61] = S[Sa + 0x62] = 1; return; }
            foreach (int back in new[] { 0, 2, 3, 4 })
            {
                int p = pb | pc - back & 0xffff, op = read(p), n = op == 0xa5 ? 2 : op == 0xad ? 3 : op == 0xaf ? 4 : 0; if (n == 0 || back != 0 && back != n) continue;
                int br = read(p + n), to = read(p + n + 1), a = n == 2 ? Bin.U16(S, SaCpu + 0x5c) + read(p + 1) & 0xffff : read(p + 1) | read(p + 2) << 8 | (n == 4 ? read(p + 3) : S[SaCpu + 0x5e]) << 16; if (to != 254 - n) continue;
                bool wide = S[SaCpu + 0x4e] == 0; int v = read(a), w = wide ? read(a + 1) : 0; if (v < 0 || w < 0) continue; v |= w << 8; bool neg = (v & (wide ? 0x8000 : 0x80)) != 0;
                if (br == 0xf0 && v == 0 || br == 0xd0 && v != 0 || br == 0x10 && !neg || br == 0x30 && neg) { Bin.P16(S, SaPc, p & 0xffff); S[Sa + 0x61] = S[Sa + 0x62] = 1; return; }
            }
        }

        static void FxToCanoe(Snapshot s, CanoeState c, byte[] f)
        {
            byte[] G = c.G; const string x = "SFX"; Buffer.BlockCopy(f, 0x3000, G, 0x30, 0x300); long[] r = s.Array(x, "avReg"); for (int i = 0; i < 16; i++) Bin.P16(G, 0x30 + 2 * i, (int)r[i]);
            Bin.P16(G, 0x60, (int)s[x, "vStatusReg"]); Bin.P32(G, 0x330, (uint)(s[x, "vPipe"] & 0xff)); Bin.P32(G, 0x334, (uint)(s[x, "pvDreg"] >> 2 & 15 | (s[x, "pvSreg"] >> 2 & 15) << 4)); Bin.P32(G, 0x338, (uint)(s[x, "vLastRamAdr"] & 0xffff)); G[0x33c] = (byte)s[x, "vPlotOptionReg"]; G[0x33d] = 0; G[0x33e] = (byte)s[x, "vColorReg"]; G[0x33f] = 0;
            G[0x558] = f[0x3036]; Bin.P32(G, 0x668, 0); Bin.P32(G, 0x66c, 0xfffffffe);
        }

        // G+30 = register space $3000-$32FF; +330 opcode in the pipe, +334 numbers of the destination (low) and source register, +338 last RAM address, +33c plot options and colour
        static void FxToS9x(CanoeState c, Snapshot s, byte[] f)
        {
            byte[] G = c.G; Buffer.BlockCopy(G, 0x30, f, 0x3000, 0x300); const string x = "SFX"; s.Struct[x] = new Dictionary<string, long[]>();
            var r = new long[16]; for (int i = 0; i < 16; i++) r[i] = Bin.U16(G, 0x30 + 2 * i); s.SetArray(x, "avReg", r);
            s[x, "vPlotOptionReg"] = G[0x33c]; s[x, "vColorReg"] = G[0x33e]; s[x, "vStatusReg"] = Bin.U16(f, 0x3030); s[x, "vPrgBankReg"] = f[0x3034]; s[x, "vRomBankReg"] = f[0x3036];
            s[x, "vRamBankReg"] = f[0x303c] & 1; s[x, "vCacheBaseReg"] = Bin.U16(f, 0x303e); s[x, "vLastRamAdr"] = Bin.U16(G, 0x338); s[x, "vPipe"] = G[0x330]; s[x, "pvDreg"] = (G[0x334] & 15) * 4; s[x, "pvSreg"] = (G[0x334] >> 4) * 4;
            s[x, "nRamBanks"] = 2; s[x, "nRomBanks"] = 32; s[x, "apvRamBank[1]"] = s[x, "apvRamBank[3]"] = 0x10000; s[x, "vPrevMode"] = s[x, "vPrevScreenHeight"] = 0xffffffffL; s[x, "vSCBRDirty"] = 1; s[x, "pvCache"] = 0x100;
            s["CPU", "IRQExternal"] = (f[0x3031] & 0x80) != 0 && (f[0x3037] & 0x80) == 0 ? 1 : 0;
        }
    }
}
