// snes9x snapshot files ("#!s9xsnp:00NN"): blocks NAME:length:data, struct blocks with big-endian fields.
// Field names, sizes and the versions that have them: res/snes9x_fields.tsv (from snes9x's snapshot.cpp tables).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace StateConv
{
    public class Field { public string Name; public int Type, Size, From, To; }

    public class Snapshot
    {
        public int Version = 11;
        public Dictionary<string, byte[]> Raw = new Dictionary<string, byte[]>();
        public Dictionary<string, Dictionary<string, long[]>> Struct = new Dictionary<string, Dictionary<string, long[]>>();
        static Dictionary<string, List<Field>> table;
        static readonly string[] Order = { "NAM", "CPU", "REG", "PPU", "DMA", "VRA", "RAM", "SRA", "FIL", "SND", "CTL", "TIM", "SFX", "SA1", "SAR", "DP1",
            "DP2", "DP4", "CX4", "ST0", "OBC", "OBM", "S71", "SRT", "CLK", "BSX", "MSU", "SHO" };

        public static Dictionary<string, List<Field>> Table
        {
            get
            {
                if (table != null) return table;
                var t = new Dictionary<string, List<Field>>();
                foreach (string l in Res.Text("snes9x_fields.tsv").Split('\n'))
                {
                    string[] p = l.TrimEnd('\r').Split('\t'); if (p.Length < 6) continue;
                    if (!t.ContainsKey(p[0])) t[p[0]] = new List<Field>();
                    t[p[0]].Add(new Field { Name = p[1], Type = int.Parse(p[2]), Size = int.Parse(p[3]), From = int.Parse(p[4]), To = int.Parse(p[5]) });
                }
                return table = t;
            }
        }

        // element width of the array types; 0 = one integer of Size bytes, pointers are 4 bytes
        static int Width(int type) { return type == 1 || type == 4 ? 1 : type == 2 || type == 5 ? 2 : type == 3 || type == 6 ? 4 : 0; }

        public static bool Is(byte[] d)
        {
            if (d.Length > 2 && d[0] == 0x1f && d[1] == 0x8b) { try { d = Zip.Gunzip(d, 16); } catch (Exception) { return false; } }
            return d.Length >= 14 && Encoding.ASCII.GetString(d, 0, 9) == "#!s9xsnp:";
        }

        public Snapshot() { }

        public Snapshot(byte[] d)
        {
            if (d.Length > 2 && d[0] == 0x1f && d[1] == 0x8b) { try { d = Zip.Gunzip(d, int.MaxValue); } catch (InvalidDataException) { throw new ConvException(T.S9xBroken); } }
            if (d.Length < 14 || Encoding.ASCII.GetString(d, 0, 9) != "#!s9xsnp:" || !int.TryParse(Encoding.ASCII.GetString(d, 9, 4), out Version)) throw new ConvException(T.NotS9x);
            if (Version < 7) throw new ConvException(T.F(T.S9xOld, Version));
            int p = 14;
            while (p + 11 <= d.Length)
            {
                string name = Encoding.ASCII.GetString(d, p, 3); int n;
                if (d[p + 3] != ':') throw new ConvException(T.S9xBroken);
                if (d[p + 4] == '-') n = d[p + 6] << 24 | d[p + 7] << 16 | d[p + 8] << 8 | d[p + 9];   // lengths over 6 digits: "------" with the number in binary
                else if (!int.TryParse(Encoding.ASCII.GetString(d, p + 4, 6), out n)) throw new ConvException(T.S9xBroken);
                p += 11; if (n < 0 || p + n > d.Length) throw new ConvException(T.S9xBroken);
                byte[] b = Bin.Sub(d, p, n); p += n;
                if (Table.ContainsKey(name)) Struct[name] = Unpack(name, b); else Raw[name] = b;
            }
            foreach (string need in new[] { "VRA", "RAM", "FIL", "SND" }) if (!Raw.ContainsKey(need)) throw new ConvException(T.S9xBroken);
            foreach (string need in new[] { "CPU", "REG", "PPU", "DMA", "TIM" }) if (!Struct.ContainsKey(need)) throw new ConvException(T.S9xBroken);
        }

        Dictionary<string, long[]> Unpack(string name, byte[] b)
        {
            var o = new Dictionary<string, long[]>(); int p = 0;
            foreach (var f in Table[name])
            {
                if (Version < f.From || Version >= f.To) continue;
                int w = Width(f.Type), n = w == 0 ? 1 : f.Size; if (w == 0) w = f.Size;
                if (p + w * n > b.Length) break;       // shorter block (other build): the missing fields stay unset
                var v = new long[n];
                for (int i = 0; i < n; i++) for (int k = 0; k < w; k++) v[i] = v[i] << 8 | b[p++];
                o[f.Name] = v;
            }
            return o;
        }

        byte[] Pack(string name)
        {
            var ms = new MemoryStream(); Dictionary<string, long[]> d = Struct[name];
            foreach (var f in Table[name])
            {
                if (Version < f.From || Version >= f.To) continue;
                int w = Width(f.Type), n = w == 0 ? 1 : f.Size; if (w == 0) w = f.Size;
                long[] v; d.TryGetValue(f.Name, out v);
                for (int i = 0; i < n; i++) for (int k = w - 1; k >= 0; k--) ms.WriteByte((byte)(v == null ? 0 : v[i] >> (8 * k)));
            }
            return ms.ToArray();
        }

        public long this[string block, string name]
        {
            get { Dictionary<string, long[]> d; long[] v; return Struct.TryGetValue(block, out d) && d.TryGetValue(name, out v) ? v[0] : 0; }
            set
            {
                if (!Struct.ContainsKey(block)) Struct[block] = new Dictionary<string, long[]>();
                Struct[block][name] = new[] { value };
            }
        }

        public long[] Array(string block, string name) { Dictionary<string, long[]> d; long[] v; return Struct.TryGetValue(block, out d) && d.TryGetValue(name, out v) ? v : null; }
        public void SetArray(string block, string name, long[] v) { if (!Struct.ContainsKey(block)) Struct[block] = new Dictionary<string, long[]>(); Struct[block][name] = v; }

        public byte[] Save(bool gzip)
        {
            var ms = new MemoryStream(); Ascii(ms, "#!s9xsnp:" + Version.ToString("0000") + "\n");
            foreach (string name in Order)
            {
                byte[] b = name == "NAM" ? new byte[] { (byte)'R', (byte)'e', (byte)'m', (byte)'o', (byte)'v', (byte)'e', (byte)'d', 0 }
                    : Struct.ContainsKey(name) ? Pack(name) : Raw.ContainsKey(name) ? Raw[name] : null;
                if (b == null) continue;
                Ascii(ms, name + ":" + b.Length.ToString("000000") + ":"); ms.Write(b, 0, b.Length);
            }
            byte[] o = ms.ToArray(); return gzip ? Zip.Gzip(o) : o;
        }

        static void Ascii(Stream s, string t) { byte[] b = Encoding.ASCII.GetBytes(t); s.Write(b, 0, b.Length); }
    }

    public static class Zip
    {
        public static byte[] Gunzip(byte[] d, int max)
        {
            using (var g = new GZipStream(new MemoryStream(d), CompressionMode.Decompress))
            {
                var o = new MemoryStream(); var b = new byte[65536]; int n;
                while (o.Length < max && (n = g.Read(b, 0, Math.Min(b.Length, max - (int)o.Length))) > 0) { o.Write(b, 0, n); if (o.Length > 256 << 20) throw new InvalidDataException(); }
                return o.ToArray();
            }
        }
        public static byte[] Gzip(byte[] d)
        {
            var o = new MemoryStream(); using (var g = new GZipStream(o, CompressionMode.Compress, true)) g.Write(d, 0, d.Length);
            return o.ToArray();
        }
    }
}
