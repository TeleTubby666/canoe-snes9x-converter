// The window: files in, a few settings, a log. All work is done by Job.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace StateConv
{
    public class MainForm : Form
    {
        static readonly int[] Formats = { 11, 9, 8, 7 };
        readonly ListView files = new ListView(); readonly TextBox rom = new TextBox(), outDir = new TextBox(), code = new TextBox(), into = new TextBox(), preset = new TextBox();
        readonly Label romInfo = new Label(), hint = new Label(); readonly ComboBox format = new ComboBox(); readonly CheckBox rewind = new CheckBox(), force = new CheckBox();
        readonly Button go = new Button(), open = new Button(); readonly RichTextBox log = new RichTextBox(); readonly ToolTip tips = new ToolTip { AutoPopDelay = 30000 };
        string autoCode = "", lastDir; bool busy;

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        public static void Start(string[] args)
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) try { SetProcessDPIAware(); } catch (EntryPointNotFoundException) { }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args));
        }

        public MainForm(string[] args)
        {
            Text = T.Title + " " + T.Version; Font = SystemFonts.MessageBoxFont; AutoScaleMode = AutoScaleMode.Font; StartPosition = FormStartPosition.CenterScreen; AllowDrop = true; int em = Font.Height;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }   // an icon is not worth failing for
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(em * 2 / 3), GrowStyle = TableLayoutPanelGrowStyle.AddRows };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); Controls.Add(t);

            hint.Text = T.Intro; hint.AutoSize = true; hint.Dock = DockStyle.Fill; hint.Margin = new Padding(3, 0, 3, em / 2); Row(t, SizeType.AutoSize, 0, hint, 3);
            files.View = View.Details; files.FullRowSelect = true; files.HideSelection = false; files.Dock = DockStyle.Fill; foreach (string c in new[] { T.ColFile, T.ColContent, T.ColTo }) files.Columns.Add(c);
            files.Resize += (s, e) => { int w = files.ClientSize.Width - 4; files.Columns[2].Width = em * 6; files.Columns[0].Width = (w - em * 6) / 2; files.Columns[1].Width = w - em * 6 - (w - em * 6) / 2; };
            files.MouseMove += (s, e) => { var i = files.GetItemAt(e.X, e.Y); string tip = i != null ? (string)i.Tag : T.TipList; if (tips.GetToolTip(files) != tip) tips.SetToolTip(files, tip); };   // the path over an entry, the general help elsewhere
            files.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); }; Row(t, SizeType.Percent, 40, files, 2);
            var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            side.Controls.Add(Btn(T.Add, T.TipAdd, AddFiles)); side.Controls.Add(Btn(T.AddFolder, T.TipAddFolder, AddFolder)); side.Controls.Add(Btn(T.Remove, T.TipRemove, RemoveSelected)); side.Controls.Add(Btn(T.Clear, T.TipClear, () => files.Items.Clear())); t.Controls.Add(side, 2, t.RowCount - 1);

            Field(t, T.LRom, rom, T.TipRom, () => Pick(rom, T.RomFilter)); romInfo.AutoSize = true; romInfo.ForeColor = SystemColors.GrayText; romInfo.Margin = new Padding(3, 0, 3, em / 2); romInfo.Text = T.RomHint; Row(t, SizeType.AutoSize, 0, null, 1); t.Controls.Add(romInfo, 1, t.RowCount - 1); t.SetColumnSpan(romInfo, 2);
            Field(t, T.LOut, outDir, T.TipOut, () => { using (var d = new FolderBrowserDialog()) if (d.ShowDialog(this) == DialogResult.OK) outDir.Text = d.SelectedPath; });
            format.DropDownStyle = ComboBoxStyle.DropDownList; format.Items.AddRange(T.FormatNames); format.SelectedIndex = 0; Field(t, T.LFormat, format, T.TipFormat, null);
            Field(t, T.LCode, code, T.TipCode, null); Field(t, T.LInto, into, T.TipInto, () => Pick(into, T.ClvsFilter)); Field(t, T.LPreset, preset, T.TipPreset, null);
            Check(t, rewind, T.CRewind, T.TipRewind); Check(t, force, T.CForce, T.TipForce);

            go.Text = T.Go; go.AutoSize = true; go.Font = new Font(Font, FontStyle.Bold); go.Padding = new Padding(em, em / 4, em, em / 4); go.Click += (s, e) => Convert(); open.Text = T.OpenDir; open.AutoSize = true; open.Padding = new Padding(em / 2, em / 4, em / 2, em / 4); open.Enabled = false;
            open.Click += (s, e) => { try { Process.Start(new ProcessStartInfo(lastDir) { UseShellExecute = true }); } catch (Exception x) { Append(Kind.Error, x.Message); } };
            var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, em / 3, 0, em / 3) }; bar.Controls.Add(go); bar.Controls.Add(open); Row(t, SizeType.AutoSize, 0, bar, 3);
            log.ReadOnly = true; log.Dock = DockStyle.Fill; log.BackColor = SystemColors.Window; log.DetectUrls = false; Row(t, SizeType.Percent, 60, log, 3);

            tips.SetToolTip(files, T.TipList); tips.SetToolTip(go, T.TipGo); tips.SetToolTip(open, T.TipOpen); tips.SetToolTip(log, T.TipLog);
            ClientSize = new Size(em * 52, em * 46); MinimumSize = new Size(em * 40, em * 40); AcceptButton = go; rom.TextChanged += (s, e) => RomChanged();
            DragEnter += (s, e) => { e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) && !busy ? DragDropEffects.Copy : DragDropEffects.None; }; DragDrop += (s, e) => AddAll((string[])e.Data.GetData(DataFormats.FileDrop));
            Shown += (s, e) => { if (args.Length > 0) AddAll(args); };
        }

        static void Row(TableLayoutPanel t, SizeType kind, float size, Control c, int span) { t.RowStyles.Add(new RowStyle(kind, size)); t.RowCount = t.RowStyles.Count; if (c == null) return; t.Controls.Add(c, 0, t.RowCount - 1); t.SetColumnSpan(c, span); }
        Button Btn(string text, string tip, Action a) { var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(Font.Height * 8, 0) }; b.Click += (s, e) => a(); tips.SetToolTip(b, tip); return b; }
        void Field(TableLayoutPanel t, string label, Control c, string tip, Action browse)
        {
            Row(t, SizeType.AutoSize, 0, null, 1); int r = t.RowCount - 1; var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }; tips.SetToolTip(l, tip); t.Controls.Add(l, 0, r); c.Dock = DockStyle.Fill; t.Controls.Add(c, 1, r); tips.SetToolTip(c, tip);
            if (browse != null) t.Controls.Add(Btn(T.Browse, T.TipBrowse, browse), 2, r); else t.SetColumnSpan(c, 2);
        }
        void Check(TableLayoutPanel t, CheckBox c, string text, string tip) { c.Text = text; c.AutoSize = true; tips.SetToolTip(c, tip); Row(t, SizeType.AutoSize, 0, null, 1); t.Controls.Add(c, 1, t.RowCount - 1); t.SetColumnSpan(c, 2); }
        void Pick(TextBox b, string filter) { using (var d = new OpenFileDialog { Filter = filter }) if (d.ShowDialog(this) == DialogResult.OK) b.Text = d.FileName; }

        void AddFiles() { using (var d = new OpenFileDialog { Filter = T.SaveFilter, Multiselect = true }) if (d.ShowDialog(this) == DialogResult.OK) AddAll(d.FileNames); }
        void AddFolder() { using (var d = new FolderBrowserDialog { Description = T.FolderHint }) if (d.ShowDialog(this) == DialogResult.OK) AddAll(new[] { d.SelectedPath }); }
        void RemoveSelected() { foreach (ListViewItem i in files.SelectedItems) files.Items.Remove(i); }

        void AddAll(string[] paths)
        {
            if (busy) return; Cursor = Cursors.WaitCursor;
            foreach (string p in paths)
            {
                string x = Path.GetExtension(p).ToLowerInvariant(); if (x == ".sfc" || x == ".smc" || x == ".sfrom" || x == ".fig" || x == ".swc") { rom.Text = p; continue; }
                bool known = false; foreach (ListViewItem i in files.Items) if ((string)i.Tag == p) known = true; if (known) continue;
                try
                {
                    int points = 0, battery = 0; bool con = false, emu = false; var codes = new List<string>(); foreach (var s in Saves.Read(p)) { points += s.Points.Count; if (s.Battery != null) battery++; if (s.Console) con = true; else emu = true; if (s.Code != null) codes.Add(s.Code); }
                    string what = (points > 0 ? T.F(con ? T.NPoints : T.NStates, points) : "") + (points > 0 && battery > 0 ? ", " : "") + (battery > 0 ? T.Battery : "") + (codes.Count > 0 ? " (" + string.Join(", ", codes.ToArray()) + ")" : "");
                    if (points == 0 && battery == 0) what = T.Nothing; files.Items.Add(new ListViewItem(new[] { Path.GetFileName(p.TrimEnd('/', '\\')), what, con && emu ? T.Both : con ? "→ snes9x" : "→ Canoe" }) { Tag = p });
                    if (rom.Text == "") Neighbour(p);
                }
                catch (Exception e) { Append(Kind.Error, Path.GetFileName(p) + ": " + e.Message); }
            }
            Cursor = Cursors.Default;
        }

        // a ROM with the same name next to the save, or next to snes9x's Saves folder
        void Neighbour(string save)
        {
            if (Directory.Exists(save)) return; string d = Path.GetDirectoryName(Path.GetFullPath(save)), n = Path.GetFileNameWithoutExtension(save);
            foreach (string at in new[] { d, Path.GetDirectoryName(d), Path.Combine(Path.GetDirectoryName(d) ?? d, "Roms") }) if (at != null) foreach (string x in new[] { ".sfc", ".smc", ".sfrom" }) { string f = Path.Combine(at, n + x); if (File.Exists(f)) { rom.Text = f; return; } }
        }

        void RomChanged()
        {
            string f = rom.Text.Trim().Trim('"'); if (f == "" || !File.Exists(f)) { romInfo.Text = f == "" ? T.RomHint : T.RomMissing; return; }
            try { var g = GameInfo.Load(f); romInfo.Text = T.F(T.RomIs, g.Title, g.Chip == "" ? T.NoChip : g.Chip, g.SramSize / 1024); string c = Job.CodeOf(g); if (code.Text == autoCode) code.Text = autoCode = c; } catch (Exception e) { romInfo.Text = e.Message; }
        }

        void Append(Kind k, string s)
        {
            log.SelectionStart = log.TextLength; log.SelectionColor = k == Kind.Error ? Color.Firebrick : k == Kind.Warn ? Color.DarkGoldenrod : k == Kind.Ok ? Color.DarkGreen : SystemColors.WindowText;
            log.AppendText((k == Kind.Error ? T.PError : k == Kind.Warn ? T.PWarn : "") + s + "\n"); log.ScrollToCaret();
        }

        void Convert()
        {
            if (busy) return; if (files.Items.Count == 0) { Append(Kind.Error, T.NoFiles); return; }
            int pre = -1; string ps = preset.Text.Trim(); if (ps != "" && (!int.TryParse(ps, System.Globalization.NumberStyles.HexNumber, null, out pre) || pre > 0xffff)) { Append(Kind.Error, T.BadPreset); return; }
            var j = new Job { RomFile = rom.Text.Trim().Trim('"'), OutDir = outDir.Text.Trim().Trim('"'), Code = code.Text.Trim(), Template = into.Text.Trim().Trim('"'), Format = Formats[format.SelectedIndex], Preset = pre, Rewind = rewind.Checked, Force = force.Checked };
            foreach (ListViewItem i in files.Items) j.Inputs.Add((string)i.Tag); j.Log = (k, s) => BeginInvoke((Action)(() => Append(k, s))); busy = true; go.Enabled = false; log.Clear();
            var th = new Thread(() =>
            {
                j.Run(); BeginInvoke((Action)(() =>
                {
                    busy = false; go.Enabled = true; if (j.Written.Count > 0) { lastDir = Path.GetDirectoryName(j.Written[0]); open.Enabled = true; }
                    Append(j.Errors > 0 ? Kind.Error : j.Warnings > 0 ? Kind.Warn : Kind.Ok, T.F(T.Summary, j.Written.Count, j.Warnings, j.Errors)); if (lastDir != null && j.Written.Count > 0) Append(Kind.Info, lastDir);
                }));
            }) { IsBackground = true }; th.Start();
        }
    }
}
