// A Canoe state made from nothing but the ROM: Canoe's own constants (res/canoe_base.txt, the values that are the same in all real states),
// the memory maps and what Canoe copied from the cartridge header. S9xToCanoe puts the moment of play on top of it.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace StateConv
{
    public static class CanoeBase
    {
        public static CanoeState Make(GameInfo g)
        {
            var c = new CanoeState { Version = Hex("version"), Arch = Hex("arch") }; Constants(c, "all");
            c.Sram = new byte[SramSize(g)]; c.RingRead = 0; c.RingWrite = 2800; c.Ring = new byte[5600]; c.Map = PageMap.Make(g);
            Bin.P32(c.S, 0x4cdcc, c.Sram.Length == 0 ? 0u : (uint)c.Sram.Length - 1); Bin.P32(c.S, 0x4cdd0, (uint)c.Sram.Length);
            switch (g.Chip)
            {
                case "SA1": c.FlagSa1 = 1; Constants(c, "sa1"); PageMap.MakeSa1(g, out c.Sa1Read, out c.Sa1Write); break;
                case "CX4": c.FlagCx4 = 1; Constants(c, "cx4"); break;
                case "DSP1": case "DSP2": case "DSP3": case "DSP4": c.FlagDsp1 = 1; Constants(c, "dsp1"); break;
                case "SFX": c.FlagFx = 1; Constants(c, "sfx"); break;
            }
            Header(g, c.P); return c;
        }

        // size of the save RAM in a Canoe state; Canoe goes by the header, whatever the type byte says about a battery
        public static int SramSize(GameInfo g)
        {
            if (g.Chip == "SFX") return Math.Max(0x8000, g.SramSize); return g.SramSize;
        }

        static void Header(GameInfo g, byte[] P)
        {
            byte[] r = g.Rom; int h = g.Header; const int o = 0x228e08; bool maker = r[h + 0x1a] == 0x33;
            P[o] = (byte)(g.HiRom || g.ExHiRom || g.Chip == "SDD1" && Bin.U16(r, 0xffdc) + Bin.U16(r, 0xffde) == 0xffff ? 1 : 0); P[o + 1] = r[h + 0x18]; P[o + 2] = r[h + 0x15]; P[o + 3] = r[h + 0x16]; P[o + 4] = r[h + 0x17]; P[o + 5] = r[h + 0x19];
            Bin.P32(P, o + 8, (uint)Bin.U16(r, h + 0x1e)); Bin.P32(P, o + 12, (uint)Bin.U16(r, h + 0x1c)); if (h >= 0x10) { Buffer.BlockCopy(r, h - 14, P, o + 16, 4); if (maker) Buffer.BlockCopy(r, h - 16, P, o + 21, 2); }
            if (!maker) { P[o + 21] = r[h + 0x1a]; P[o + 22] = r[h + 0x1b]; } Buffer.BlockCopy(r, h, P, o + 24, 21);
        }

        static Dictionary<string, List<string>> parts;
        static List<string> Part(string name)
        {
            if (parts == null)
            {
                parts = new Dictionary<string, List<string>>(); List<string> cur = null;
                foreach (string l in Res.Text("canoe_base.txt").Split('\n')) { string s = l.Trim(); if (s.Length == 0) continue; if (s[0] == '#') parts[s.Substring(2)] = cur = new List<string>(); else cur.Add(s); }
            }
            return parts.ContainsKey(name) ? parts[name] : new List<string>();
        }

        static byte[] Bytes(string s) { var b = new byte[s.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = byte.Parse(s.Substring(2 * i, 2), NumberStyles.HexNumber); return b; }
        static byte[] Hex(string name) { return Bytes(Part(name)[0]); }

        static void Constants(CanoeState c, string name)
        {
            foreach (string l in Part(name))
            {
                string[] p = l.Split(' '); byte[] m = c.Mem(p[0][0]), v = Bytes(p[1]); int at = Convert.ToInt32(p[0].Substring(1), 16), n = p.Length > 2 ? int.Parse(p[2]) : 1;
                for (int i = 0; i < n; i++) Buffer.BlockCopy(v, 0, m, at + i * v.Length, v.Length);
            }
        }
    }
}
