// What the converter needs to know about a game, from its ROM (.sfc/.smc/.fig, with or without copier header) or .sfrom.
using System;
using System.IO;
using System.Text;

namespace StateConv
{
    public class GameInfo
    {
        public byte[] Rom; public bool HiRom, ExHiRom, FromSfrom; public int Header, MapMode, Type, SramSize, Preset = -1, SfromChip = -1; public byte Country;
        public short[] Pcm;   // the PCM section of an .sfrom
        public string Title, Chip, File, SfromCode;   // Chip: "", SA1, SFX, CX4, DSP1-DSP4, SDD1, ST010, ST011, ST018, OBC1, SPC7110, SRTC, OTHER

        public static GameInfo Load(string file)
        {
            byte[] d = System.IO.File.ReadAllBytes(file); var g = new GameInfo { File = file };
            if (d.Length > 0x60 && BitConverter.ToUInt32(d, 0) == 0x100 && BitConverter.ToUInt32(d, 4) <= d.Length && BitConverter.ToUInt32(d, 8) < 0x1000)
            {
                int a = BitConverter.ToInt32(d, 8), footer = BitConverter.ToInt32(d, 0x14);   // header: size, ROM start, ..., footer start
                if (a < 0x30 || footer <= a || footer + 0x13 > d.Length) throw new ConvException(T.BadSfrom);
                int size = BitConverter.ToInt32(d, footer + 1); if (size <= 0 || a + size > d.Length) throw new ConvException(T.BadSfrom);
                g.FromSfrom = true; g.Preset = Bin.U16(d, footer + 13); g.SfromChip = d[footer + 18]; g.Rom = Bin.Sub(d, a, size);
                int pcm = BitConverter.ToInt32(d, footer + 5); if (pcm > 0 && a + size + (long)pcm <= d.Length) { g.Pcm = new short[pcm / 2]; for (int i = 0; i < g.Pcm.Length; i++) g.Pcm[i] = (short)(d[a + size + 2 * i] << 8 | d[a + size + 2 * i + 1]); }
                g.SfromCode = Encoding.ASCII.GetString(d, 0x24, 11).Split('\0')[0]; g.HiRom = d[footer + 17] == 0x15; g.Parse(true); return g;
            }
            if (d.Length % 0x400 == 0x200) d = Bin.Sub(d, 0x200, d.Length - 0x200);
            if (d.Length < 0x8000) throw new ConvException(T.BadRom);
            g.Rom = d; g.Parse(false); return g;
        }

        bool ChecksumOk(int h) { return Rom.Length >= h + 0x40 && (Bin.U16(Rom, h + 0x1c) ^ Bin.U16(Rom, h + 0x1e)) == 0xffff; }

        int Score(int h)
        {
            if (Rom.Length < h + 0x40) return -99;
            int s = 0, m = Rom[h + 0x15]; if (ChecksumOk(h)) s += 5; if ((m & 1) == (h == 0x7fc0 ? 0 : 1)) s += 3; if (m == 0x23 && h == 0x7fc0) s += 3; if ((m & 0xe0) == 0x20) s += 1;
            if ((Rom[h + 0x3d] & 0x80) == 0) s -= 6; if (Rom[h + 0x17] > 13) s--; if (Rom[h + 0x18] > 8) s--;
            for (int i = 0; i < 20; i++) if (Rom[h + i] < 0x20 || Rom[h + i] > 0xdf) { s--; break; }
            return s;
        }

        void Parse(bool known)
        {
            if (!known) HiRom = Score(0xffc0) > Score(0x7fc0);
            if (Rom.Length > 0x400000 && Rom.Length >= 0x410000) { int old = HiRom ? 0xffc0 : 0x7fc0; if (Rom[0x40ffd5] == 0x25 || Rom[0x40ffd5] == 0x35) { ExHiRom = true; Header = 0x40ffc0; } else Header = old; }
            else Header = HiRom ? 0xffc0 : 0x7fc0;
            if (Rom.Length < Header + 0x40) Header = 0x7fc0;
            MapMode = Rom[Header + 0x15]; Type = Rom[Header + 0x16]; Country = Rom[Header + 0x19]; Title = Encoding.ASCII.GetString(Rom, Header, 21).Replace('\0', ' ').Replace('?', ' ').Trim();
            int n = Rom[Header + 0x18]; SramSize = n > 0 && n < 9 && (Type & 15) != 0 ? 1024 << n : 0; Chip = FindChip();
            if (Chip == "SFX") SramSize = 1024 << (Rom[0x7fda] == 0x33 && Rom[0x7fbd] > 0 && Rom[0x7fbd] < 9 ? Rom[0x7fbd] : 5);
        }

        string FindChip()
        {
            int s = MapMode, id = Type << 8 | s;
            if (Type == 3) return s == 0x30 ? "DSP4" : "DSP1";
            if (Type == 5) return s == 0x20 ? "DSP2" : s == 0x30 && Rom[Header + 0x1a] == 0xb2 ? "DSP3" : "DSP1";
            switch (id)
            {
                case 0x5535: return "SRTC"; case 0xf93a: case 0xf53a: return "SPC7110"; case 0x2530: return "OBC1"; case 0x3423: case 0x3523: case 0x3223: return "SA1";
                case 0x4332: case 0x4532: return "SDD1"; case 0xf530: return "ST018"; case 0xf630: return Rom[Header + 0x17] == 9 ? "ST011" : "ST010"; case 0xf320: return "CX4";
            }
            if (s == 0x20 && (Type == 0x13 || Type == 0x14 || Type == 0x15 || Type == 0x1a)) return "SFX";
            return "";
        }

        // S-DD1 board: the first of the four 1 MB banks at $C0-$FF after the start, from the ROM's own code (LDA #n / STA $4804 / LDA #n+1 / STA $4805 / LDA #n+2 / STA $4806)
        public int FirstBank()
        {
            byte[] r = Rom; for (int i = 0; i + 15 <= r.Length; i++) if (r[i] == 0xa9 && r[i + 2] == 0x8d && r[i + 3] == 4 && r[i + 4] == 0x48 && r[i + 5] == 0xa9 && r[i + 6] == r[i + 1] + 1 && r[i + 7] == 0x8d && r[i + 8] == 5 && r[i + 9] == 0x48
                && r[i + 10] == 0xa9 && r[i + 11] == r[i + 1] + 2 && r[i + 12] == 0x8d && r[i + 13] == 6 && r[i + 14] == 0x48) return r[i + 1] & 7;
            return 0;
        }

        // The Canoe patch copies its own code to the second 8 KB of the save RAM when the game starts (LDA #length-1 / LDX #from / LDY #$6000 / MVN $F0,$B1) and calls it there.
        // A state that comes from the unpatched ROM does not have it.
        public void CopyPatchCode(byte[] sram)
        {
            byte[] r = Rom; for (int i = 0; i + 12 <= r.Length; i++) if (r[i] == 0xa9 && r[i + 3] == 0xa2 && r[i + 6] == 0xa0 && r[i + 7] == 0 && r[i + 8] == 0x60 && r[i + 9] == 0x54 && r[i + 10] == 0xb1 && r[i + 11] == 0xf0)
            {
                int n = Bin.U16(r, i + 1) + 1, from = (i & ~0xfffff) + Bin.U16(r, i + 4); if (from + n <= r.Length && 0x2000 + n <= sram.Length) Buffer.BlockCopy(r, from, sram, 0x2000, n); return;
            }
        }

        // 8 KB of save RAM in the original, 16 KB with the Canoe patch: the second half holds no save
        public bool SameBattery(int size) { return Title == "TALES OF PHANTASIA" && (size == 0x2000 || size == 0x4000); }

        // the games that need the chip's decompression, in their original size; other ROMs only use its memory banks
        public bool PackedGraphics { get { return Chip == "SDD1" && (Title.StartsWith("STREET FIGHTER") && Rom.Length <= 0x400000 || Title.StartsWith("STAR OCEAN") && Rom.Length <= 0x600000); } }

        public bool Pal { get { return Country >= 2 && Country <= 12 || Country == 17; } }

        // the code hakchi gives a game: CLV-U- and five letters made of the CRC32 of the ROM file
        public string HakchiCode { get { return Code(Crc.Of(Rom)); } }
        static string Code(uint c) { var b = new StringBuilder("CLV-U-"); for (int s = 0; s <= 20; s += 5) b.Append((char)('A' + (c >> s) % 26)); return b.ToString(); }
    }

    public static class Crc
    {
        static uint[] t;
        public static uint Of(byte[] b)
        {
            if (t == null) { var n = new uint[256]; for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xedb88320 : c >> 1; n[i] = c; } t = n; }
            uint r = 0xffffffff; foreach (byte x in b) r = t[(r ^ x) & 255] ^ r >> 8; return ~r;
        }
    }
}
