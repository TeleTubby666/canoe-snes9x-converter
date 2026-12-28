// One conversion: reads the save files, converts in the direction they need and writes new files, never over existing ones.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace StateConv
{
    public enum Kind { Info, Ok, Warn, Error }

    public class Job
    {
        public List<string> Inputs = new List<string>(); public string RomFile, OutDir, Code, Template, Name; public int Format = 11, Preset = -1; public bool Rewind, Force;
        public Action<Kind, string> Log = (k, s) => { }; public List<string> Written = new List<string>(); public int Errors, Warnings;
        GameInfo game;

        void Say(Kind k, string s) { if (k == Kind.Error) Errors++; if (k == Kind.Warn) Warnings++; Log(k, s); }
        static string Text(Exception e) { return e is ConvException || e is IOException || e is UnauthorizedAccessException ? e.Message : T.F(T.Unexpected, e.GetType().Name + ": " + e.Message); }

        public void Run()
        {
            try
            {
                if (!string.IsNullOrEmpty(RomFile)) { game = GameInfo.Load(RomFile); Say(Kind.Info, T.F(T.RomIs, game.Title, game.Chip == "" ? T.NoChip : game.Chip, game.SramSize / 1024)); }
                var con = new List<SaveSet>(); var emu = new List<SaveSet>();
                foreach (string f in Inputs) { try { foreach (var s in Saves.Read(f)) (s.Console ? con : emu).Add(s); } catch (Exception e) { Say(Kind.Error, Path.GetFileName(f) + ": " + Text(e)); } }
                foreach (var s in con) ToS9x(s);
                if (emu.Count > 0) ToCanoe(emu);
            }
            catch (Exception e) { Say(Kind.Error, Text(e)); }
        }

        string DirOf(string src) { return !string.IsNullOrEmpty(OutDir) ? OutDir : Path.GetDirectoryName(Path.GetFullPath(src)); }

        static string Free(string p, bool dir)
        {
            string d = Path.GetDirectoryName(p), n = dir ? Path.GetFileName(p) : Path.GetFileNameWithoutExtension(p), x = dir ? "" : Path.GetExtension(p), r = p;
            for (int i = 2; File.Exists(r) || Directory.Exists(r); i++) r = Path.Combine(d, n + " (" + i + ")" + x); return r;
        }

        void Write(string p, byte[] d) { using (var f = new FileStream(p, FileMode.CreateNew)) f.Write(d, 0, d.Length); Written.Add(p); }

        // ---- console -> snes9x ----
        void ToS9x(SaveSet s)
        {
            Say(Kind.Info, T.F(T.HeadToS9x, s.Name, s.Code ?? "-", s.Points.Count)); string dir = null, name = SafeName(game != null ? Path.GetFileNameWithoutExtension(RomFile) : s.Name);
            Func<string> open = () => { if (dir == null) { dir = Free(Path.Combine(DirOf(s.Source), SafeName(s.Name) + " snes9x"), true); Directory.CreateDirectory(dir); } return dir; };
            if (s.Battery != null)
            {
                if (!s.BatterySigned) Say(Kind.Warn, T.BatteryHash);
                if (game != null && game.SramSize > 0 && game.SramSize != s.Battery.Length && !game.SameBattery(s.Battery.Length)) Say(Kind.Warn, T.F(T.BatterySize, s.Battery.Length, game.SramSize));
                Write(Path.Combine(open(), name + ".srm"), s.Battery); Say(Kind.Ok, T.F(T.BatteryOut, name + ".srm"));
            }
            foreach (var p in s.Points)
            {
                Point(p.Break, p.Png, open, name, p.Slot, p.Name ?? "");
                if (Rewind) foreach (var o in p.Older) if (o.Key < 10) Point(o.Value, null, open, name, p.Slot * 10 + o.Key, T.F(T.Older, p.Name, o.Key));
            }
        }

        void Point(byte[] d, byte[] png, Func<string> open, string name, int slot, string label)
        {
            try
            {
                var c = new CanoeState(d); var w = new List<string>();
                if (game != null && !SameGame(c)) { if (!Force) throw new ConvException(T.OtherRom); w.Add(T.OtherRom); }
                var sn = CanoeToS9x.Convert(c, Format, game, w); if (png != null) Picture.ToSnapshot(png, sn);
                string f = name + "." + slot.ToString("000"); Write(Path.Combine(open(), f), sn.Save(true)); Say(Kind.Ok, label + " -> " + f); foreach (string x in w) Say(Kind.Warn, x);
            }
            catch (Exception e) { Say(Kind.Error, label + ": " + Text(e)); }
        }

        bool SameGame(CanoeState c)   // the state holds a copy of the ROM header; hacks often keep the name, so either part may differ
        {
            const int o = 0x228e08; string t = Encoding.ASCII.GetString(c.P, o + 24, 21).Replace('\0', ' ').Replace('?', ' ').Trim();
            return t == game.Title || Bin.U32(c.P, o + 8) == Bin.U16(game.Rom, game.Header + 0x1e);
        }

        // ---- snes9x -> console ----
        void ToCanoe(List<SaveSet> sets)
        {
            var states = new List<SavePoint>(); byte[] battery = null; string src = sets[0].Source; int have = 0;
            foreach (var s in sets) { if (s.Battery != null) { if (battery != null) Say(Kind.Warn, T.F(T.SecondBattery, s.Name)); else battery = s.Battery; } states.AddRange(s.Points); have += s.Points.Count; }
            SaveSet old = null; if (!string.IsNullOrEmpty(Template)) { old = Saves.Read(Template).Find(x => x.Files != null && (string.IsNullOrEmpty(Code) || x.Code == Code)); if (old == null) throw new ConvException(T.BadTemplate); }
            string code = !string.IsNullOrEmpty(Code) ? Code.Trim().ToUpperInvariant() : old != null ? old.Code : game != null ? CodeOf(game) : null;
            string name = SafeName(!string.IsNullOrEmpty(Name) ? Name : game != null ? Path.GetFileNameWithoutExtension(RomFile) : sets[0].Name);
            Say(Kind.Info, T.F(T.HeadToCanoe, have, battery != null ? T.Yes : T.No, code ?? "-"));
            if (states.Count > 0 && game == null) { Say(Kind.Error, T.RomNeeded); states.Clear(); if (battery == null) return; }
            if (code != null && !Regex.IsMatch(code, "^CLV-[A-Z]-[A-Z0-9]{5}$")) throw new ConvException(T.F(T.BadCode, code));
            int size = game != null ? CanoeBase.SramSize(game) : 0, preset = Preset >= 0 ? Preset : game != null ? PresetOf(game) : 0, range = old != null && old.BatterySigned && old.Battery != null && Preset < 0 ? old.BatteryRange : Sram.RangeOf(preset);
            if (battery != null)
            {
                if (size > 0 && size != battery.Length) { if (!game.SameBattery(battery.Length)) Say(Kind.Warn, T.F(T.BatterySize, battery.Length, size)); battery = Bin.Fit(battery, size); }
                else if (size == 0 && game != null) { Say(Kind.Warn, T.NoBattery); battery = null; }
                else if (size == 0 && (battery.Length & battery.Length - 1) != 0) { int n = 2048; while (n < battery.Length) n *= 2; battery = Bin.Fit(battery, n); }
            }
            if (range > 0) Say(Kind.Info, T.F(T.HashRange, preset.ToString("X4")));

            var files = new List<Entry>(); var free = new List<int> { 1, 2, 3, 4 }; long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            if (old != null) { foreach (var f in old.Files) files.Add(new Entry { Name = code + f.Name.Substring(old.Code.Length), Data = f.Data, Time = f.Time }); foreach (var p in old.Points) free.Remove(p.Slot); }
            byte[] first = null; var done = new List<string>(); states.Sort((a, b) => a.Slot != b.Slot ? a.Slot - b.Slot : string.CompareOrdinal(a.Name, b.Name));
            foreach (var p in states)
            {
                try
                {
                    if (free.Count == 0) throw new ConvException(T.NoSlot);
                    if (Array.IndexOf(CanoeKnows, game.Chip) < 0 && !Force) throw new ConvException(T.F(T.ChipRefused, game.Chip));
                    if (game.PackedGraphics && string.IsNullOrEmpty(game.SfromCode)) Say(Kind.Warn, T.NoSdd1);
                    var w = new List<string>(); if (RomCheck.Foreign(game.Rom, RomCheck.Memory(p.Snap))) { if (!Force) throw new ConvException(T.MaybeOtherRom); w.Add(T.MaybeOtherRom); }
                    byte[] png = Picture.FromSnapshot(p.Snap, game.Title), sram; var c = S9xToCanoe.Convert(p.Snap, CanoeBase.Make(game), game, w); sram = c.Sram; byte[] br = c.Save();
                    int n = free.Contains(p.Slot) ? p.Slot : free[0]; free.Remove(n); string dir = code + "/suspendpoint" + n + "/"; if (first == null) first = sram; files.RemoveAll(e => e.Name.StartsWith(dir));
                    files.Add(new Entry { Name = dir + "state.png", Data = png, Time = now }); files.Add(new Entry { Name = dir + "state.time", Data = Encoding.ASCII.GetBytes("1"), Time = now });
                    files.Add(new Entry { Name = dir + "rollback/rollback.7z", Data = SevenZip.Write(new List<Entry> { new Entry { Name = "0.break", Data = br, Time = now } }), Time = now }); files.Add(new Entry { Name = dir + "rollback/sram.hash", Data = Sram.Hash(sram, range), Time = now });
                    Say(Kind.Ok, T.F(T.PointOut, p.Name, n)); foreach (string x in w) Say(Kind.Warn, x); done.Add(p.Name);
                }
                catch (Exception e) { Say(Kind.Error, p.Name + ": " + Text(e)); }
            }
            if (done.Count == 0 && battery == null) return;
            if (battery == null && old == null) battery = first ?? new byte[0];
            if (battery != null)
            {
                byte[] b = Sram.Sign(battery, range); string at = code == null ? "" : code + "/"; files.RemoveAll(e => e.Name.StartsWith(at + "cartridge.sram"));
                files.Add(new Entry { Name = at + "cartridge.sram", Data = b, Time = now }); files.Add(new Entry { Name = at + "cartridge.sram.hash", Data = Bin.Sub(b, battery.Length, 20), Time = now });
            }
            Directory.CreateDirectory(DirOf(src));
            if (code == null) { string d = Free(Path.Combine(DirOf(src), name + " Canoe"), true); Directory.CreateDirectory(d); foreach (var f in files) Write(Path.Combine(d, f.Name), f.Data); Say(Kind.Ok, T.F(T.LooseOut, d)); return; }
            string o = Free(Path.Combine(DirOf(src), name + ".clvs"), false); Write(o, Zip.Gzip(Tar.Write(Tree(files, code)))); Say(Kind.Ok, T.F(T.ClvsOut, Path.GetFileName(o)));
        }

        static readonly string[] CanoeKnows = { "", "SA1", "SFX", "CX4", "DSP1", "SDD1" };

        // directories before their contents, the way the console's own archives look
        static List<Entry> Tree(List<Entry> files, string code)
        {
            var o = new List<Entry>(); var seen = new HashSet<string>(); files.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name)); long t = 0; foreach (var f in files) t = Math.Max(t, f.Time);
            foreach (var f in files) { for (int i = f.Name.IndexOf('/'); i > 0; i = f.Name.IndexOf('/', i + 1)) if (seen.Add(f.Name.Substring(0, i))) o.Add(new Entry { Name = f.Name.Substring(0, i), Dir = true, Time = t }); o.Add(f); }
            return o;
        }

        public static string CodeOf(GameInfo g) { var m = Regex.Match(g.File, "CLV-[A-Z]-[A-Z0-9]{5}"); return m.Success ? m.Value : g.HakchiCode; }

        // the presets Nintendo and hakchi give the games whose save hash covers only a part
        public static int PresetOf(GameInfo g)
        {
            if (g.Preset >= 0) return g.Preset; string t = g.Title;
            return t.StartsWith("YOSHI'S ISLAND") ? 0x123d : t.StartsWith("STAR FOX 2") || t.StartsWith("STARFOX2") || t.StartsWith("STAR FOX2") ? 0x1245 : t.StartsWith("KIRBY SUPER") || t.StartsWith("HOSHI NO KIRBY SUPER") ? 0x109f : g.Chip == "SA1" ? 0x109c : 0;
        }

        static string SafeName(string s) { foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); s = s.Trim().TrimEnd('.'); return s == "" ? "save" : s; }
    }

    // preview pictures: state.png on the console, the SHO block (5 bits per colour) in a snapshot
    static class Picture
    {
        public static byte[] FromSnapshot(Snapshot s, string title)
        {
            long[] d = s.Array("SHO", "Data"); int w = (int)s["SHO", "Width"], h = (int)s["SHO", "Height"]; int ow = 256, oh = 224;
            using (var b = new Bitmap(ow, oh, PixelFormat.Format32bppArgb))
            {
                if (d != null && w >= 256 && w <= 512 && h >= 200 && h <= 478 && d.Length >= w * h * 3)
                {
                    int sx = w / 256, sy = h > 240 ? 2 : 1, top = Math.Max(0, (h / sy - oh) / 2);
                    for (int y = 0; y < oh; y++) for (int x = 0; x < ow; x++) { int o = ((y + top) * sy * w + x * sx) * 3; if ((y + top) * sy >= h) { b.SetPixel(x, y, Color.Black); continue; } b.SetPixel(x, y, Color.FromArgb(Up(d[o]), Up(d[o + 1]), Up(d[o + 2]))); }
                }
                else using (var g = Graphics.FromImage(b)) using (var f = new Font(FontFamily.GenericSansSerif, 14, FontStyle.Bold, GraphicsUnit.Pixel)) using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                { g.Clear(Color.FromArgb(38, 42, 60)); g.DrawString(title + "\n\nsnes9x", f, Brushes.White, new RectangleF(0, 0, ow, oh), fmt); }
                using (var m = new MemoryStream()) { b.Save(m, ImageFormat.Png); return m.ToArray(); }
            }
        }
        static int Up(long v) { int x = (int)v & 31; return x << 3 | x >> 2; }

        public static void ToSnapshot(byte[] png, Snapshot s)
        {
            try
            {
                using (var b = new Bitmap(new MemoryStream(png)))
                {
                    int w = b.Width, h = b.Height; if (w > 512 || h > 478 || w < 1 || h < 1) return; var d = new long[512 * 478 * 3]; if (d.Length > 734208) Array.Resize(ref d, 734208);
                    for (int y = 0, o = 0; y < h; y++) for (int x = 0; x < w; x++) { var c = b.GetPixel(x, y); d[o++] = c.R >> 3; d[o++] = c.G >> 3; d[o++] = c.B >> 3; }
                    s["SHO", "Width"] = w; s["SHO", "Height"] = h; s["SHO", "Interlaced"] = 0; s.SetArray("SHO", "Data", d);
                }
            }
            catch (ArgumentException) { }   // no usable picture: the snapshot goes without one
        }
    }
}
