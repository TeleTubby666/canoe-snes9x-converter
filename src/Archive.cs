// The archives around a console save: tar (.clvs = tar.gz) and 7z (rollback.7z), read and write.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StateConv
{
    public class Entry { public string Name; public byte[] Data; public bool Dir; public long Time; }

    public static class Tar
    {
        public static bool Is(byte[] d) { return d.Length >= 1024 && Encoding.ASCII.GetString(d, 257, 5) == "ustar"; }

        static long Num(byte[] d, int o, int n)
        {
            if ((d[o] & 0x80) != 0) { long b = 0; for (int i = 1; i < n; i++) b = b * 256 + d[o + i]; return b; }
            long v = 0; for (int i = 0; i < n; i++) { byte c = d[o + i]; if (c >= '0' && c <= '7') v = v * 8 + (c - '0'); else if (v > 0) break; } return v;
        }
        static string Str(byte[] d, int o, int n) { int e = 0; while (e < n && d[o + e] != 0) e++; return Encoding.UTF8.GetString(d, o, e); }

        public static List<Entry> Read(byte[] d)
        {
            var l = new List<Entry>(); string longName = null;
            for (int p = 0; p + 512 <= d.Length && d[p] != 0;)
            {
                long n = Num(d, p + 124, 12); char t = (char)d[p + 156]; string name = Str(d, p, 100), pre = Encoding.ASCII.GetString(d, p + 257, 6) == "ustar\0" ? Str(d, p + 345, 155) : "";
                if (n < 0 || p + 512 + n > d.Length) throw new ConvException(T.BadArchive);
                if (pre != "") name = pre + "/" + name; if (longName != null) { name = longName; longName = null; }
                if (t == 'L') longName = Str(d, p + 512, (int)n);
                else if (t == '0' || t == '\0' || t == '7') l.Add(new Entry { Name = Clean(name), Data = Bin.Sub(d, p + 512, (int)n), Time = Num(d, p + 136, 12) });
                else if (t == '5') l.Add(new Entry { Name = Clean(name).TrimEnd('/'), Dir = true, Time = Num(d, p + 136, 12) });
                p += 512 + (int)((n + 511) / 512 * 512);
            }
            return l;
        }
        static string Clean(string n) { return n.StartsWith("./") ? n.Substring(2) : n; }

        public static byte[] Write(List<Entry> l)
        {
            var o = new MemoryStream();
            foreach (var e in l)
            {
                var h = new byte[512]; string name = e.Dir ? e.Name + "/" : e.Name; Put(h, 0, name); Put(h, 100, e.Dir ? "0000755" : "0000644"); Put(h, 108, "0000000"); Put(h, 116, "0000000");
                int n = e.Dir ? 0 : e.Data.Length; Put(h, 124, Convert.ToString(n, 8).PadLeft(11, '0')); Put(h, 136, Convert.ToString(e.Time, 8).PadLeft(11, '0')); h[156] = (byte)(e.Dir ? '5' : '0');
                Put(h, 257, "ustar  "); Put(h, 265, "root"); Put(h, 297, "root"); for (int i = 148; i < 156; i++) h[i] = 32; int s = 0; foreach (byte b in h) s += b; Put(h, 148, Convert.ToString(s, 8).PadLeft(6, '0')); h[154] = 0;
                o.Write(h, 0, 512); if (n > 0) { o.Write(e.Data, 0, n); o.Write(new byte[511], 0, (512 - n % 512) % 512); }
            }
            o.Write(new byte[1024], 0, 1024); while (o.Length % 10240 != 0) o.Write(new byte[512], 0, 512); return o.ToArray();
        }
        static void Put(byte[] h, int o, string s) { byte[] b = Encoding.ASCII.GetBytes(s); if (b.Length > 100) throw new ConvException(T.BadArchive); Buffer.BlockCopy(b, 0, h, o, b.Length); }
    }

    public static class SevenZip
    {
        static readonly byte[] Sig = { 0x37, 0x7a, 0xbc, 0xaf, 0x27, 0x1c };
        public static bool Is(byte[] d) { if (d.Length < 32) return false; for (int i = 0; i < 6; i++) if (d[i] != Sig[i]) return false; return true; }

        class Rd
        {
            public byte[] D; public int P;
            public int Byte() { if (P >= D.Length) throw new InvalidDataException(); return D[P++]; }
            public long Num() { int f = Byte(), mask = 0x80; long v = 0; for (int i = 0; i < 8; i++) { if ((f & mask) == 0) return v | (long)(f & mask - 1) << 8 * i; v |= (long)Byte() << 8 * i; mask >>= 1; } return v; }
            public int Int() { long v = Num(); if (v < 0 || v > 1 << 28) throw new InvalidDataException(); return (int)v; }
            public byte[] Take(int n) { if (n < 0 || P + n > D.Length) throw new InvalidDataException(); P += n; return Bin.Sub(D, P - n, n); }
            public bool[] Bits(int n) { var r = new bool[n]; int b = 0, m = 0; for (int i = 0; i < n; i++) { if (m == 0) { b = Byte(); m = 0x80; } r[i] = (b & m) != 0; m >>= 1; } return r; }
            public bool[] All(int n) { if (Byte() == 0) return Bits(n); var r = new bool[n]; for (int i = 0; i < n; i++) r[i] = true; return r; }
        }

        class Folder { public List<byte[]> Method = new List<byte[]>(), Props = new List<byte[]>(); public List<int> Sizes = new List<int>(); public uint? Crc; public int Out { get { return Sizes[Sizes.Count - 1]; } } }
        class Streams { public int Pos; public List<int> Pack = new List<int>(); public List<Folder> Folders = new List<Folder>(); public List<int[]> Sub = new List<int[]>(); public List<uint?> Crcs = new List<uint?>(); }

        static Streams ReadStreams(Rd r)
        {
            var s = new Streams();
            for (int id; (id = r.Byte()) != 0;)
            {
                if (id == 6) { s.Pos = r.Int(); int n = r.Int(); for (int t; (t = r.Byte()) != 0;) { if (t == 9) for (int i = 0; i < n; i++) s.Pack.Add(r.Int()); else if (t == 10) { foreach (bool b in r.All(n)) if (b) r.Take(4); } else throw new InvalidDataException(); } }
                else if (id == 7)
                {
                    if (r.Byte() != 11) throw new InvalidDataException(); int n = r.Int(); if (r.Byte() != 0) throw new InvalidDataException();
                    for (int i = 0; i < n; i++)
                    {
                        var f = new Folder(); int c = r.Int();
                        for (int k = 0; k < c; k++) { int b = r.Byte(); f.Method.Add(r.Take(b & 15)); if ((b & 0xd0) != 0) throw new ConvException(T.Bad7z); f.Props.Add((b & 0x20) != 0 ? r.Take(r.Int()) : new byte[0]); }
                        if (c != 1) throw new ConvException(T.Bad7z); s.Folders.Add(f);
                    }
                    if (r.Byte() != 12) throw new InvalidDataException(); foreach (var f in s.Folders) f.Sizes.Add(r.Int());
                    for (int t; (t = r.Byte()) != 0;) { if (t != 10) throw new InvalidDataException(); var a = r.All(n); for (int i = 0; i < n; i++) if (a[i]) s.Folders[i].Crc = Bin.U32(r.Take(4), 0); }
                }
                else if (id == 8)
                {
                    var num = new int[s.Folders.Count]; for (int i = 0; i < num.Length; i++) num[i] = 1; int t = r.Byte(); if (t == 13) { for (int i = 0; i < num.Length; i++) num[i] = r.Int(); t = r.Byte(); }
                    for (int i = 0; i < num.Length; i++) { var a = new int[num[i]]; int left = s.Folders[i].Out; if (t == 9 || num[i] == 1) for (int k = 0; k + 1 < a.Length; k++) left -= a[k] = r.Int(); if (a.Length > 0) a[a.Length - 1] = left; if (left < 0) throw new InvalidDataException(); s.Sub.Add(a); }
                    if (t == 9) t = r.Byte();
                    int need = 0; for (int i = 0; i < num.Length; i++) if (num[i] != 1 || s.Folders[i].Crc == null) need += num[i];
                    var crc = new Queue<uint?>(); if (t == 10) { var a = r.All(need); for (int i = 0; i < need; i++) crc.Enqueue(a[i] ? Bin.U32(r.Take(4), 0) : (uint?)null); t = r.Byte(); }
                    for (int i = 0; i < num.Length; i++) for (int k = 0; k < num[i]; k++) s.Crcs.Add(num[i] == 1 && s.Folders[i].Crc != null ? s.Folders[i].Crc : crc.Count > 0 ? crc.Dequeue() : null);
                    if (t != 0) throw new InvalidDataException();
                }
                else throw new InvalidDataException();
            }
            if (s.Sub.Count == 0) foreach (var f in s.Folders) { s.Sub.Add(new[] { f.Out }); s.Crcs.Add(f.Crc); }
            return s;
        }

        static byte[] Unpack(byte[] d, Streams s, int i)
        {
            int at = 32 + s.Pos; for (int k = 0; k < i; k++) at += s.Pack[k]; int n = s.Pack[i]; var f = s.Folders[i]; if (at < 0 || at + n > d.Length) throw new InvalidDataException();
            string m = BitConverter.ToString(f.Method[0]);
            if (m == "00") return Bin.Sub(d, at, n); if (m == "21") return LzmaDecoder.Lzma2(d, at, n, f.Out); if (m == "03-01-01") return LzmaDecoder.Lzma(d, at, n, f.Props[0], f.Out); throw new ConvException(T.Bad7z);
        }

        public static List<Entry> Read(byte[] d)
        {
            try
            {
                if (!Is(d)) throw new InvalidDataException(); long o = BitConverter.ToInt64(d, 12), z = BitConverter.ToInt64(d, 20); var l = new List<Entry>(); if (z == 0) return l;
                if (o < 0 || z < 0 || o + z + 32 > d.Length) throw new InvalidDataException(); var r = new Rd { D = Bin.Sub(d, 32 + (int)o, (int)z) }; if (Crc.Of(r.D) != BitConverter.ToUInt32(d, 28)) throw new InvalidDataException();
                int id = r.Byte(); while (id == 23) { r = new Rd { D = Unpack(d, ReadStreams(r), 0) }; id = r.Byte(); }
                if (id != 1) throw new InvalidDataException(); id = r.Byte(); if (id == 2) { while (r.Byte() != 0) r.Take(r.Int()); id = r.Byte(); }
                var s = new Streams(); if (id == 4) { s = ReadStreams(r); id = r.Byte(); }
                if (id != 5) return l; int n = r.Int(); var empty = new bool[n]; for (int i = 0; i < n; i++) l.Add(new Entry { Data = new byte[0] });
                for (int t; (t = r.Byte()) != 0;)
                {
                    var p = new Rd { D = r.Take(r.Int()) };
                    if (t == 14) empty = p.Bits(n);
                    else if (t == 17) { p.Byte(); foreach (var e in l) { var b = new StringBuilder(); for (int c; (c = p.Byte() | p.Byte() << 8) != 0;) b.Append((char)c); e.Name = b.ToString().Replace('\\', '/'); } }
                }
                int at = 0, k = 0; var data = new List<byte[]>();
                for (int f = 0; f < s.Folders.Count; f++) { byte[] u = Unpack(d, s, f); at = 0; foreach (int len in s.Sub[f]) { byte[] x = Bin.Sub(u, at, len); at += len; if (s.Crcs[k] != null && Crc.Of(x) != s.Crcs[k]) throw new InvalidDataException(); k++; data.Add(x); } }
                k = 0; for (int i = 0; i < n; i++) if (!empty[i]) l[i].Data = data[k++];
                return l;
            }
            catch (Exception e) { if (e is ConvException) throw; throw new ConvException(T.BadArchive); }
        }

        class Wr : MemoryStream
        {
            public void B(params int[] b) { foreach (int x in b) WriteByte((byte)x); }
            public void Num(long v) { int f = 0, m = 0x80, i = 0; for (; i < 8; i++) { if (v < 1L << 7 * (i + 1)) { f |= (int)(v >> 8 * i); break; } f |= m; m >>= 1; } B(f); for (; i > 0; i--) { B((int)(v & 255)); v >>= 8; } }
            public void U32(uint v) { Write(BitConverter.GetBytes(v), 0, 4); }
        }

        // one solid LZMA2 block with a packed header, laid out like the console's own files
        public static byte[] Write(List<Entry> l)
        {
            var all = new MemoryStream(); foreach (var e in l) all.Write(e.Data, 0, e.Data.Length); int dict = 20; while (1L << dict < all.Length) dict++;
            byte[] pack = LzmaEncoder.Lzma2(all.ToArray(), 1 << dict); var h = new Wr(); h.B(1, 4, 6); h.Num(0); h.Num(1); h.B(9); h.Num(pack.Length); h.B(0, 7, 11, 1, 0, 1, 0x21, 0x21, 1, 2 * (dict - 12), 12); h.Num(all.Length); h.B(0, 8);
            if (l.Count > 1) { h.B(13); h.Num(l.Count); h.B(9); for (int i = 0; i + 1 < l.Count; i++) h.Num(l[i].Data.Length); }
            h.B(10, 1); foreach (var e in l) h.U32(Crc.Of(e.Data)); h.B(0, 0, 5); h.Num(l.Count);
            var names = new Wr(); names.B(0); foreach (var e in l) { byte[] b = Encoding.Unicode.GetBytes(e.Name + "\0"); names.Write(b, 0, b.Length); } h.B(17); h.Num(names.Length); names.WriteTo(h);
            h.B(20); h.Num(2 + 8 * l.Count); h.B(1, 0); foreach (var e in l) { byte[] b = BitConverter.GetBytes(116444736000000000L + e.Time * 10000000L); h.Write(b, 0, 8); }
            h.B(21); h.Num(2 + 4 * l.Count); h.B(1, 0); foreach (var e in l) h.U32(0x81a48020); h.B(0, 0);
            byte[] head = h.ToArray(), hp = LzmaEncoder.Lzma(head); var x = new Wr(); x.B(23, 6); x.Num(pack.Length); x.Num(1); x.B(9); x.Num(hp.Length); x.B(0, 7, 11, 1, 0, 1, 0x23, 3, 1, 1, 5, LzmaEncoder.Props); x.U32((uint)Math.Max(4096, head.Length)); x.B(12); x.Num(head.Length); x.B(10, 1); x.U32(Crc.Of(head)); x.B(0, 0);
            byte[] end = x.ToArray(); var st = new Wr(); st.Write(BitConverter.GetBytes((long)pack.Length + hp.Length), 0, 8); st.Write(BitConverter.GetBytes((long)end.Length), 0, 8); st.U32(Crc.Of(end)); byte[] sh = st.ToArray();
            var o = new Wr(); o.Write(Sig, 0, 6); o.B(0, 4); o.U32(Crc.Of(sh)); o.Write(sh, 0, sh.Length); o.Write(pack, 0, pack.Length); o.Write(hp, 0, hp.Length); o.Write(end, 0, end.Length); return o.ToArray();
        }
    }
}
