// Canoe suspend state (the N.break files inside rollback.7z of a suspend point), format version 3.
// The field order lives in res/canoe_layout.txt (space, address and size of every field).
// Every field keeps the address it has inside Canoe: S = system object, P = PPU object (S+0x61080), V = VRAM,
// G = Super FX, D = DSP-1, I = SA-1 I-RAM. Pointers are stored as in the file: offset to a base, -1 = null.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace StateConv
{
    public class ConvException : Exception { public ConvException(string m) : base(m) { } }

    public struct LayoutItem { public char Space; public int Addr, Size; public bool Pointer; }

    public class Page { public byte Tag; public uint Value; public Page(byte t, uint v) { Tag = t; Value = v; } }

    public class CanoeState
    {
        const uint Magic = 0xe40d99f3;
        static Dictionary<string, List<LayoutItem>> layout;

        public byte[] Version = new byte[20], Arch = new byte[10];
        public byte[] S = new byte[0x61080], P = new byte[0x229000], V = new byte[0x10000], G = new byte[0x1000], D = new byte[0x400], I = new byte[0x800];
        public byte[] Sram = new byte[0], Ring = new byte[0];
        public int RingRead, RingWrite;
        public Page[] Map = new Page[0x2000], Sa1Read, Sa1Write;
        public uint FlagSa1, FlagCx4, FlagDsp1; public byte FlagFx;

        public static Dictionary<string, List<LayoutItem>> Layout { get { return layout ?? (layout = ReadLayout()); } }

        static Dictionary<string, List<LayoutItem>> ReadLayout()
        {
            var d = new Dictionary<string, List<LayoutItem>>(); List<LayoutItem> cur = null;
            foreach (string line in Res.Text("canoe_layout.txt").Split('\n'))
            {
                string[] p = line.Trim().Split(' '); if (p[0].Length == 0) continue;
                if (p[0] == "#") { cur = new List<LayoutItem>(); d[string.Join(" ", p, 1, p.Length - 1)] = cur; continue; }
                int n = int.Parse(p[0]), stride = Convert.ToInt32(p[1], 16);
                for (int k = 0; k < n; k++) for (int i = 2; i < p.Length; i++)
                {
                    string x = p[i]; var it = new LayoutItem(); if (x[0] == '*') { it.Pointer = true; x = x.Substring(1); }
                    string[] a = x.Substring(1).Split(':');
                    it.Space = x[0]; it.Addr = Convert.ToInt32(a[0], 16) + k * stride; it.Size = Convert.ToInt32(a[1], 16); cur.Add(it);
                }
            }
            return d;
        }

        public byte[] Mem(char sp)
        {
            switch (sp) { case 'S': return S; case 'P': return P; case 'V': return V; case 'G': return G; case 'D': return D; case 'I': return I; }
            throw new ConvException("space " + sp);
        }

        public static bool Is(byte[] f) { return f.Length > 0x200 && BitConverter.ToUInt32(f, 0) == Magic; }

        public CanoeState() { for (int i = 0; i < Map.Length; i++) Map[i] = new Page(0, 0); }

        public CanoeState(byte[] f)
        {
            if (!Is(f)) throw new ConvException(T.NotCanoe);
            if (BitConverter.ToUInt32(f, 4) != 3) throw new ConvException(T.F(T.CanoeVersion, BitConverter.ToUInt32(f, 4)));
            using (var sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(f, 0x1c, f.Length - 0x1c);
                for (int i = 0; i < 20; i++) if (h[i] != f[8 + i]) throw new ConvException(T.CanoeHash);
            }
            var r = new Reader(f, 0x1c);
            try
            {
                Version = r.Bytes(20); Arch = r.Bytes(10);
                Section(r, "head");
                int n = -1;
                foreach (int c in new[] { 0x80000, 0x40000, 0x20000, 0x10000, 0x8000, 0x4000, 0x2000, 0x1000, 0x800, 0 })
                {
                    int o = r.Pos + c;
                    if (o + 8 <= f.Length && BitConverter.ToUInt32(f, o + 4) == c && (c == 0 || BitConverter.ToUInt32(f, o) == c - 1)) { n = c; break; }
                }
                if (n < 0) throw new ConvException(T.CanoeSram);
                Sram = r.Bytes(n); Section(r, "a");
                RingRead = r.U16(); RingWrite = r.U16(); Ring = r.Bytes(RingSize(RingRead, RingWrite));
                Section(r, "b"); Map = ReadPages(r, 0x2000); Section(r, "c");
                FlagSa1 = r.U32(); if (FlagSa1 != 0) { Section(r, "sa1"); Sa1Read = ReadPages(r, 0x1000); Sa1Write = ReadPages(r, 0x1000); Section(r, "sa1b"); }
                FlagCx4 = r.U32(); if (FlagCx4 != 0) Section(r, "cx4");
                FlagDsp1 = r.U32(); if (FlagDsp1 != 0) Section(r, "dsp1");
                FlagFx = r.Bytes(1)[0]; if (FlagFx != 0) Section(r, "sfx");
            }
            catch (ArgumentException) { throw new ConvException(T.CanoeShort); }
            if (r.Pos != f.Length) throw new ConvException(T.F(T.CanoeLength, r.Pos, f.Length));
        }

        static int RingSize(int a, int b) { return a == b ? 0x10000 : a > b ? (0x8000 - a + b) * 2 : (b - a) * 2; }

        void Section(Reader r, string name) { foreach (var it in Layout[name]) r.Copy(Mem(it.Space), it.Addr, it.Size); }

        static Page[] ReadPages(Reader r, int n)
        {
            var o = new Page[n];
            for (int i = 0; i < n; i++) { byte t = r.Bytes(1)[0]; o[i] = new Page(t, t != 0 ? r.U32() : 0); }
            return o;
        }

        public byte[] Save()
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            w.Write(Version); w.Write(Arch); Put(w, "head"); w.Write(Sram); Put(w, "a");
            if (Ring.Length != RingSize(RingRead, RingWrite)) throw new ConvException("ring");
            w.Write((ushort)RingRead); w.Write((ushort)RingWrite); w.Write(Ring); Put(w, "b"); PutPages(w, Map); Put(w, "c");
            w.Write(FlagSa1); if (FlagSa1 != 0) { Put(w, "sa1"); PutPages(w, Sa1Read); PutPages(w, Sa1Write); Put(w, "sa1b"); }
            w.Write(FlagCx4); if (FlagCx4 != 0) Put(w, "cx4");
            w.Write(FlagDsp1); if (FlagDsp1 != 0) Put(w, "dsp1");
            w.Write(FlagFx); if (FlagFx != 0) Put(w, "sfx");
            w.Flush(); byte[] body = ms.ToArray();
            byte[] o = new byte[0x1c + body.Length];
            Bin.P32(o, 0, Magic); Bin.P32(o, 4, 3); Buffer.BlockCopy(body, 0, o, 0x1c, body.Length);
            using (var sha = SHA1.Create()) Buffer.BlockCopy(sha.ComputeHash(body), 0, o, 8, 20);
            return o;
        }

        void Put(BinaryWriter w, string name) { foreach (var it in Layout[name]) w.Write(Mem(it.Space), it.Addr, it.Size); }
        static void PutPages(BinaryWriter w, Page[] p) { foreach (var x in p) { w.Write(x.Tag); if (x.Tag != 0) w.Write(x.Value); } }

        public CanoeState Clone() { return new CanoeState(Save()); }

        // ---- addresses used by the converter ----
        public const int Wram = 0x20bec, Aram = 0xf9, Dsp = 0x2064c, Voices = 0x201ac, VoiceSize = 0x94, Dma = 0x60ef8, DmaSize = 0x2c;
        public const int Oam = 0x41cc4, Cgram = 0x225f52, Bg = 0x45070, BgSize = 0x6c;
        public byte Country { get { return P[0x228e0d]; } }
        public bool Pal { get { return Country >= 2 && Country <= 12 || Country == 17; } }
        public int VCounter { get { return Bin.U16(S, 0x7a); } }
    }

    public class Reader
    {
        readonly byte[] f; public int Pos;
        public Reader(byte[] f, int pos) { this.f = f; Pos = pos; }
        public byte[] Bytes(int n) { var o = new byte[n]; Copy(o, 0, n); return o; }
        public void Copy(byte[] d, int at, int n) { Buffer.BlockCopy(f, Pos, d, at, n); Pos += n; }
        public int U16() { Pos += 2; return BitConverter.ToUInt16(f, Pos - 2); }
        public uint U32() { Pos += 4; return BitConverter.ToUInt32(f, Pos - 4); }
    }

    public static class Bin
    {
        public static int U16(byte[] b, int o) { return b[o] | b[o + 1] << 8; }
        public static int S16(byte[] b, int o) { return (short)(b[o] | b[o + 1] << 8); }
        public static uint U32(byte[] b, int o) { return (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24); }
        public static int S32(byte[] b, int o) { return (int)U32(b, o); }
        public static void P16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        public static void P32(byte[] b, int o, uint v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
        public static byte[] Sub(byte[] b, int o, int n) { var r = new byte[n]; Buffer.BlockCopy(b, o, r, 0, n); return r; }
        public static byte[] Fit(byte[] b, int n) { var r = new byte[n]; Buffer.BlockCopy(b, 0, r, 0, Math.Min(n, b.Length)); return r; }
        public static bool Same(byte[] a, byte[] b) { if (a.Length != b.Length) return false; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false; return true; }
    }

    public static class Res
    {
        public static string Text(string name)
        {
            using (var s = typeof(Res).Assembly.GetManifestResourceStream(name)) using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }
    }
}
