// Reads whatever holds a save: .clvs and other archives, an unpacked console folder, single files of either side.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace StateConv
{
    // one suspend point or savestate; exactly one of Break and Snap is set
    public class SavePoint
    {
        public int Slot; public byte[] Break, Png; public string Time, Name; public Snapshot Snap;
        public SortedDictionary<int, byte[]> Older = new SortedDictionary<int, byte[]>();   // the console's rewind points before Break
    }

    public class SaveSet
    {
        public string Source, Name, Code; public bool Console; public byte[] Battery; public bool BatterySigned = true; public int BatteryRange; public List<SavePoint> Points = new List<SavePoint>(); public List<Entry> Files;
        public bool Empty { get { return Battery == null && Points.Count == 0; } }
    }

    public static class Saves
    {
        static readonly Regex InGame = new Regex(@"^(?:.*/)?(CLV-[A-Z]-[A-Z0-9]{5})/(.*)$"), Point = new Regex(@"^suspendpoint(\d+)/(.*)$"), Broke = new Regex(@"(?:^|/)(\d+)\.break$");

        public static List<SaveSet> Read(string path)
        {
            var l = new List<SaveSet>();
            if (Directory.Exists(path))
            {
                var e = new List<Entry>(); string root = Path.GetFullPath(path).TrimEnd('/', '\\'), up = Path.GetFileName(root); long total = 0;
                foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) { total += new FileInfo(f).Length; if (e.Count > 5000 || total > 400 << 20) throw new ConvException(T.FolderTooBig); e.Add(new Entry { Name = up + f.Substring(root.Length).Replace('\\', '/'), Data = File.ReadAllBytes(f) }); }
                Collect(e, path, l); 
            }
            else One(Path.GetFileName(path), File.ReadAllBytes(path), path, l, 0);
            if (l.Count == 0) throw new ConvException(T.NothingFound); return l;
        }

        static void One(string name, byte[] d, string src, List<SaveSet> l, int depth)
        {
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (Snapshot.Is(d)) { Add(l, src, name, new SavePoint { Snap = new Snapshot(d), Slot = SlotOf(name), Name = name }); return; }
            if (CanoeState.Is(d)) { Add(l, src, name, new SavePoint { Break = d, Slot = 1, Name = name }); return; }
            byte[] ra = RetroArch(d); if (ra != null) { One(name, ra, src, l, depth + 1); return; }
            if (d.Length > 2 && d[0] == 0x1f && d[1] == 0x8b && depth < 3) { try { d = Zip.Gunzip(d, int.MaxValue); } catch (Exception) { throw new ConvException(T.BadArchive); } One(name, d, src, l, depth + 1); return; }
            if (Tar.Is(d)) { Collect(Tar.Read(d), src, l); return; }
            if (SevenZip.Is(d))
            {
                var e = SevenZip.Read(d); bool roll = e.Exists(x => Broke.IsMatch(x.Name) && x.Name.IndexOf('/') < 0);
                if (roll) { var p = new SavePoint { Slot = 1, Name = name }; Rollback(p, e, ""); Add(l, src, name, p); } else Collect(e, src, l); return;
            }
            if (d.Length > 4 && d[0] == 'P' && d[1] == 'K' && d[2] == 3 && d[3] == 4)
            {
                var e = new List<Entry>(); long total = 0;
                try { using (var z = new ZipArchive(new MemoryStream(d))) foreach (var x in z.Entries) if (!x.FullName.EndsWith("/")) { if ((total += x.Length) > 400 << 20) throw new ConvException(T.FolderTooBig); using (var s = x.Open()) { var o = new MemoryStream(); s.CopyTo(o); e.Add(new Entry { Name = x.FullName.Replace('\\', '/'), Data = o.ToArray() }); } } }
                catch (InvalidDataException) { throw new ConvException(T.BadArchive); }
                Collect(e, src, l); return;
            }
            if (ext == ".srm" || ext == ".sav" || ext == ".sram")
            {
                bool signed; int range; byte[] b = Sram.Strip(d, ext == ".sram", out signed, out range); var s = new SaveSet { Source = src, Name = Base(name), Battery = b, Console = range >= 0 || ext == ".sram", BatterySigned = signed || ext != ".sram", BatteryRange = Math.Max(0, range) }; l.Add(s);
            }
        }

        static void Add(List<SaveSet> l, string src, string name, SavePoint p) { var s = new SaveSet { Source = src, Name = Base(name), Console = p.Break != null }; s.Points.Add(p); l.Add(s); }
        static string Base(string n) { n = Path.GetFileName(n); int k = n.LastIndexOf('.'); return k > 0 ? n.Substring(0, k) : n; }
        static int SlotOf(string n) { var m = Regex.Match(n, @"\.(?:0(\d\d)|state(\d*))$"); if (!m.Success) return -1; string s = m.Groups[1].Value + m.Groups[2].Value; return s == "" ? 0 : int.Parse(s); }

        // files out of an archive or folder: console games by their CLV folder, anything else one by one
        static void Collect(List<Entry> all, string src, List<SaveSet> l)
        {
            var games = new SortedDictionary<string, SaveSet>(StringComparer.Ordinal); var rest = new List<Entry>(); var pts = new Dictionary<SavePoint, List<Entry>>();
            foreach (var e in all)
            {
                if (e.Dir) continue; var m = InGame.Match(e.Name); string inner = m.Success ? m.Groups[2].Value : null;
                if (inner == null || !(inner.StartsWith("suspendpoint") || inner.StartsWith("cartridge.sram"))) { rest.Add(e); continue; }
                SaveSet s; if (!games.TryGetValue(m.Groups[1].Value, out s)) games[m.Groups[1].Value] = s = new SaveSet { Source = src, Name = Base(src), Code = m.Groups[1].Value, Console = true, Files = new List<Entry>() };
                s.Files.Add(new Entry { Name = m.Groups[1].Value + "/" + inner, Data = e.Data, Time = e.Time });
                if (inner == "cartridge.sram") s.Battery = Sram.Strip(e.Data, true, out s.BatterySigned, out s.BatteryRange);
                var q = Point.Match(inner); if (!q.Success) continue; int n = int.Parse(q.Groups[1].Value); string f = q.Groups[2].Value;
                var p = s.Points.Find(x => x.Slot == n); if (p == null) { s.Points.Add(p = new SavePoint { Slot = n, Name = "suspendpoint" + n }); pts[p] = new List<Entry>(); }
                if (f == "state.png") p.Png = e.Data; else if (f == "state.time") p.Time = Encoding.ASCII.GetString(e.Data).Trim(); else if (f == "rollback/rollback.7z") pts[p].InsertRange(0, SevenZip.Read(e.Data)); else if (f.StartsWith("rollback/")) pts[p].Add(new Entry { Name = f.Substring(9), Data = e.Data });
            }
            foreach (var s in games.Values)
            {
                foreach (var p in s.Points) Rollback(p, pts[p], p.Name); s.Points.RemoveAll(p => p.Break == null); s.Points.Sort((a, b) => a.Slot - b.Slot);
                if (s.Battery != null && s.Battery.Length == 0) s.Battery = null; if (games.Count > 1) s.Name += " " + s.Code; l.Add(s);
            }
            foreach (var e in rest) if (e.Data.Length > 0 && !e.Name.EndsWith(".inputs")) One(Path.GetFileName(e.Name), e.Data, src, l, 1);
        }

        // N.break belongs to the start of N.inputs; the last one, without inputs, is the moment of the save
        static void Rollback(SavePoint p, List<Entry> e, string name)
        {
            foreach (var x in e) { var m = Broke.Match(x.Name); if (m.Success && CanoeState.Is(x.Data)) p.Older[int.Parse(m.Groups[1].Value)] = x.Data; }
            int last = -1; foreach (int n in p.Older.Keys) if (!e.Exists(x => x.Name == n + ".inputs" && x.Data.Length > 0)) last = n; if (last < 0) foreach (int n in p.Older.Keys) last = n;
            if (last >= 0) { p.Break = p.Older[last]; p.Older.Remove(last); }
        }

        // RetroArch wraps the core's data: "#RZIPv1#" (deflated chunks) and "RASTATE1" (chunks, the core's is "MEM ")
        static byte[] RetroArch(byte[] d)
        {
            if (d.Length > 20 && Encoding.ASCII.GetString(d, 0, 6) == "#RZIPv" && d[7] == '#')
            {
                try
                {
                    var o = new MemoryStream(); for (int p = 20; p + 6 < d.Length;) { int n = BitConverter.ToInt32(d, p); if (n < 2 || p + 4 + n > d.Length || o.Length > 256 << 20) break; using (var z = new DeflateStream(new MemoryStream(d, p + 6, n - 2), CompressionMode.Decompress)) z.CopyTo(o); p += 4 + n; }
                    return o.ToArray();
                }
                catch (InvalidDataException) { throw new ConvException(T.S9xBroken); }
            }
            if (d.Length > 16 && Encoding.ASCII.GetString(d, 0, 7) == "RASTATE") for (int p = 8; p + 8 <= d.Length;) { string id = Encoding.ASCII.GetString(d, p, 4); int n = BitConverter.ToInt32(d, p + 4); if (n < 0 || p + 8 + n > d.Length) break; if (id == "MEM ") return Bin.Sub(d, p + 8, n); p += 8 + (n + 7 & ~7); }
            return null;
        }
    }

    // Canoe's cartridge.sram = data + SHA-1. Some presets hash only a part; a save whose hash does not match is ignored by Canoe.
    public static class Sram
    {
        static readonly int[][] Ranges = { new[] { 0, 0 }, new[] { 0, 0x1ffd }, new[] { 0x1f00, 0xff }, new[] { 0x3912, 0x134 }, new[] { 0x7c00, 0x27c } };   // offset, length; the first = everything
        public static int RangeOf(int preset) { switch (preset) { case 0x109c: case 0x109d: return 1; case 0x109f: case 0x10a0: return 2; case 0x123c: case 0x1245: return 3; case 0x123d: case 0x1243: return 4; } return 0; }

        public static byte[] Hash(byte[] d, int range)
        {
            int o = Ranges[range][0], n = Ranges[range][1]; if (n == 0 || o + n > d.Length) { o = 0; n = d.Length; }
            using (var h = System.Security.Cryptography.SHA1.Create()) return h.ComputeHash(d, o, n);
        }
        public static byte[] Sign(byte[] d, int range) { var o = new byte[d.Length + 20]; Buffer.BlockCopy(d, 0, o, 0, d.Length); Buffer.BlockCopy(Hash(d, range), 0, o, d.Length, 20); return o; }

        public static byte[] Strip(byte[] d, bool canoe, out bool signed, out int range)
        {
            signed = false; range = -1; if (d.Length < 20) return d; byte[] b = Bin.Sub(d, 0, d.Length - 20), h = Bin.Sub(d, d.Length - 20, 20);
            for (int i = 0; i < Ranges.Length; i++) if ((i == 0 || b.Length >= Ranges[i][0] + Ranges[i][1]) && Bin.Same(Hash(b, i), h)) { signed = true; range = i; return b; }
            return canoe && (b.Length & b.Length - 1) == 0 ? b : d;
        }
    }
}
