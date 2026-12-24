// Sound state of a snes9x snapshot (all snapshot versions) and its way into Canoe's sound core.
using System;

namespace StateConv
{
    public class SoundVoice { public short[] Buf = new short[12]; public int Pos, Brr, Env, Offset, KonDelay, Mode; }   // Buf: oldest sample first; Mode 0 release, 1 attack, 2 decay, 3 sustain

    public class SoundState
    {
        public byte[] Ram = new byte[0x10000], Dsp = new byte[128], PortsIn = new byte[4];
        public int Clock, Pc, Sp, A, X, Y, Psw, Noise, Counter, EchoOffset, EchoLength, Endx, DspAddress, F8, F9; public bool Rom;
        public bool[] TimerOn = new bool[3]; public int[] Target = new int[3], Stage1 = new int[3], Stage2 = new int[3], Stage3 = new int[3];
        public SoundVoice[] Voices = new SoundVoice[8];

        public static SoundState Read(Snapshot s)
        {
            byte[] b = s.Raw["SND"]; var o = new SoundState(); if (b.Length < 66300) throw new ConvException(T.S9xBroken);
            try { if (s.Version >= 8) o.ReadNew(b, s.Version >= 12); else o.ReadOld(b, (int)s["CPU", "Cycles"]); } catch (IndexOutOfRangeException) { throw new ConvException(T.S9xBroken); }
            return o;
        }

        // versions 8 and later (snes9x 1.54 and later): RAM, 41 32-bit values, DSP, clocks, input ports
        void ReadNew(byte[] b, bool secondRegisters)
        {
            Buffer.BlockCopy(b, 0, Ram, 0, 0x10000); Func<int, int> v = i => Bin.S32(b, 0x10000 + 4 * i);
            Clock = v(0); Pc = v(3) & 0xffff; Sp = v(4) & 255; A = v(5) & 255; X = v(6) & 255; Y = v(7) & 255; for (int i = 0; i < 8; i++) if (v(8 + i) != 0) Psw |= 0x80 >> i;
            Rom = v(16) != 0; DspAddress = v(17) & 255; F8 = v(18) & 255; F9 = v(19) & 255;
            for (int k = 0; k < 3; k++) { int t = 20 + 5 * k; TimerOn[k] = v(t) != 0; Target[k] = v(t + 1) & 255; Stage1[k] = v(t + 2) & 255; Stage2[k] = v(t + 3) & 255; Stage3[k] = v(t + 4) & 15; }
            int p = ReadDsp(b, 0x10000 + 4 * 41, secondRegisters); for (int i = 0; i < 4; i++) PortsIn[i] = b[p + 12 + i];
        }

        // version 7 (snes9x 1.53): state of blargg's snes_spc
        void ReadOld(byte[] b, int cycles)
        {
            Buffer.BlockCopy(b, 0, Ram, 0, 0x10000); int p = 0x10000; byte[] regs = Bin.Sub(b, p, 16), inp = Bin.Sub(b, p + 16, 16); p += 32;
            Pc = Bin.U16(b, p); A = b[p + 2]; X = b[p + 3]; Y = b[p + 4]; Psw = b[p + 5]; Sp = b[p + 6]; p += 7; p += 1 + b[p]; int clock = Bin.S16(b, p); p += 4; p = ReadDsp(b, p, false);
            int q = p; for (int k = 0; k < 3; k++) { q += 4; q += 1 + b[q]; } q += 1 + b[q]; int now = (int)((15664L * (cycles - Bin.S32(b, q)) + Bin.S32(b, q + 4)) / 328125); Clock = clock - now;
            Rom = (regs[1] & 0x80) != 0; DspAddress = regs[2]; F8 = inp[8]; F9 = inp[9]; for (int i = 0; i < 4; i++) PortsIn[i] = inp[4 + i];
            for (int k = 0; k < 3; k++)
            {
                int unit = k == 2 ? 16 : 128, left = (short)(Bin.U16(b, p) - now); TimerOn[k] = (regs[1] >> k & 1) != 0; Target[k] = regs[10 + k]; Stage1[k] = Math.Max(0, Math.Min(unit - 1, unit - left));
                Stage2[k] = b[p + 2]; Stage3[k] = b[p + 3] & 15; p += 4; p += 1 + b[p];
            }
        }

        // secondRegisters: version 12 (snes9x 1.62 and later) has a second copy of the DSP registers behind the rest
        int ReadDsp(byte[] b, int p, bool secondRegisters)
        {
            Buffer.BlockCopy(b, p, Dsp, 0, 128); p += 128;
            for (int n = 0; n < 8; n++)
            {
                var v = Voices[n] = new SoundVoice(); var raw = new short[12]; for (int i = 0; i < 12; i++) raw[i] = (short)Bin.U16(b, p + 2 * i); p += 24;
                v.Pos = Bin.U16(b, p); v.Brr = Bin.U16(b, p + 2); v.Env = Bin.U16(b, p + 4); int at = b[p + 8] % 12; v.Offset = b[p + 9]; v.KonDelay = b[p + 10]; v.Mode = b[p + 11] & 3; p += 13; p += 1 + b[p];
                for (int i = 0; i < 12; i++) v.Buf[i] = raw[(at + i) % 12];
            }
            p += 32 + 2; Noise = Bin.U16(b, p); Counter = Bin.U16(b, p + 2); EchoOffset = Bin.U16(b, p + 4); EchoLength = Bin.U16(b, p + 6); p += 9 + 1; Endx = b[p]; p += 3 + 5 + 2 + 6 + 12; p += 9;   // misc values, see SPC_DSP::copy_state
            if (secondRegisters) p += 128; p += 1 + b[p]; return p;
        }
    }

    public static class CanoeSound
    {
        static readonly int[] Rates = { 0, 2048, 1536, 1280, 1024, 768, 640, 512, 384, 320, 256, 192, 160, 128, 96, 80, 64, 48, 40, 32, 24, 20, 16, 12, 10, 8, 6, 5, 4, 3, 2, 1 };
        const double ClocksPerTick = 21477272.0 / 64000;   // Canoe's timer unit: 64 kHz

        public static void Write(SoundState g, CanoeState c)
        {
            byte[] S = c.S; const int A = CanoeState.Aram, D = CanoeState.Dsp; Buffer.BlockCopy(g.Ram, 0, S, A, 0x10000); Buffer.BlockCopy(g.Dsp, 0, S, D, 128);
            int ctl = (g.Rom ? 0x80 : 0) | (g.TimerOn[0] ? 1 : 0) | (g.TimerOn[1] ? 2 : 0) | (g.TimerOn[2] ? 4 : 0); S[A + 0xf1] = (byte)ctl; S[A + 0xf2] = (byte)g.DspAddress; S[A + 0xf8] = (byte)g.F8; S[A + 0xf9] = (byte)g.F9;
            for (int i = 0; i < 4; i++) { S[A + 0xf4 + i] = g.PortsIn[i]; S[0xac + i] = g.Ram[0xf4 + i]; }
            S[0xea] = (byte)g.Psw; Bin.P16(S, 0xf0, g.Pc); S[0xf2] = (byte)g.A; S[0xf3] = (byte)g.Y; S[0xf4] = (byte)g.X; S[0xf5] = (byte)g.Sp;
            double cycles = Bin.S32(S, 0x40) / 256.0, clock = Math.Max(-64, Math.Min(64, g.Clock)); Bin.P32(S, 0xec, (uint)(int)Math.Round((cycles + clock * 328125 / 15664) * 256));
            Timers(g, S, A, cycles);
            for (int n = 0; n < 8; n++) Voice(g, n, S);
            // echo: FIR memory starts silent
            int start = g.Dsp[0x6d] << 8, len = (g.Dsp[0x7d] & 15) * 2048, cur = g.EchoOffset < len ? g.EchoOffset & ~3 : 0;
            Array.Clear(S, 0x20144, 0x42); Bin.P16(S, 0x20186, len); Bin.P32(S, 0x20188, (uint)start); Bin.P32(S, 0x2018c, (uint)(start + cur)); Bin.P32(S, 0x20190, (uint)Math.Min(start + len, 0xff01));
            S[0x20198] = 0; S[0x20199] = (byte)((g.Dsp[0x6c] & 0x20) == 0 ? 1 : 0); S[0x2019a] = 0;
            int noise = Rate(g.Dsp[0x6c] & 31); Bin.P32(S, 0x2019c, (uint)noise); Bin.P32(S, 0x201a0, (uint)noise); Bin.P32(S, 0x201a4, (uint)(g.Noise & 0x7fff)); Bin.P16(S, 0x201a8, (g.Dsp[0x6c] & 31) == 0 ? 0 : g.Noise << 1); S[0x201aa] = 0; S[0x201ab] = g.Dsp[0x5d];
            int active = 0; for (int n = 0; n < 8; n++) if (S[CanoeState.Voices + n * CanoeState.VoiceSize + 0x88] != 0) active |= 1 << n; S[0x206e0] = S[0x206e4] = S[0x206e5] = (byte)active; S[0x206e6] = 0;
            Bin.P32(S, 0x206cc, (uint)((sbyte)g.Dsp[0x0c] << 7)); Bin.P32(S, 0x206d0, (uint)((sbyte)g.Dsp[0x1c] << 7)); Bin.P32(S, 0x206d4, (uint)(sbyte)g.Dsp[0x2c]); Bin.P32(S, 0x206d8, (uint)(sbyte)g.Dsp[0x3c]);
            S[D + 0x7c] = (byte)g.Endx;
            Array.Clear(S, 0x208ec, 120 * 6); Bin.P32(S, 0x20bbc, 0); Bin.P32(S, 0x20bc0, 0); Bin.P16(S, 0x20bc4, 0);
        }

        static void Timers(SoundState g, byte[] S, int A, double cycles)
        {
            const int now = 0x100000; double best = double.MaxValue; int index = 0;
            for (int k = 0; k < 3; k++)
            {
                int t = 0xb0 + 12 * k, unit = k == 2 ? 1 : 8, target = g.Target[k] == 0 ? 256 : g.Target[k]; S[A + 0xfa + k] = (byte)g.Target[k]; S[A + 0xfd + k] = (byte)g.Stage3[k];
                if (!g.TimerOn[k]) { Bin.P32(S, t, 0); Bin.P32(S, t + 4, 0); Bin.P32(S, t + 8, 1); continue; }
                int period = target * unit, gone = Math.Min(period - 1, g.Stage2[k] * unit + g.Stage1[k] / 16); Bin.P32(S, t, (uint)(now - gone)); Bin.P32(S, t + 4, (uint)period); Bin.P32(S, t + 8, (uint)period);
                if (now - gone + period < best) { best = now - gone + period; index = k; }
            }
            if (best == double.MaxValue) { Bin.P32(S, 0xd8, 0); Bin.P16(S, 0xe0, 0); Bin.P32(S, 0xe4, 0); S[0xe8] = 3; return; }   // no timer: Canoe hangs when an event without one comes up
            double total = cycles + (best - now) * ClocksPerTick; int lines = (int)(total / 1364); Bin.P32(S, 0xd8, (uint)best); Bin.P16(S, 0xe0, lines); Bin.P32(S, 0xe4, (uint)((total - lines * 1364.0) * 256)); S[0xe8] = (byte)index;
        }

        static int Rate(int r) { return r == 0 ? -1 : Rates[r]; }

        static void Voice(SoundState g, int n, byte[] S)
        {
            var v = g.Voices[n]; int o = CanoeState.Voices + n * CanoeState.VoiceSize, d = n * 16; byte[] D = g.Dsp, M = g.Ram; int adsr1 = D[d + 5], adsr2 = D[d + 6], gain = D[d + 7], dir = (D[0x5d] << 8) + D[d + 4] * 4 & 0xffff;
            var ring = new short[32]; int block, half = 0, pos, next, env = v.Env & 0x7ff, p1 = 0, p2 = 0; bool end = false, loop = false; var dec = new short[16];
            if (v.KonDelay > 0) { block = Bin.U16(M, dir); env = 0; Brr.Decode(M, 0, block, 0, 16, ref p1, ref p2, dec, 0); for (int i = 0; i < 16; i++) ring[3 + i] = dec[i]; pos = 3 << 16; next = block + 9 & 0xffff; end = (M[block] & 1) != 0; loop = (M[block] & 2) != 0; }
            else
            {
                // snes9x: 12 samples in groups of 4, q groups of the block at Brr are decoded. Canoe: whole blocks, sample 0 of a block at ring index 3 (or 19)
                int q = Math.Max(0, Math.Min(3, (v.Offset - 1) / 2)), w = 4 * (q - 3) + (v.Pos >> 12), frac = (v.Pos & 0xfff) << 4; block = v.Brr;
                if (w >= -3)
                {
                    for (int i = 0; i < 12; i++) ring[3 + 4 * (q - 3) + i & 31] = v.Buf[i];
                    p1 = v.Buf[11]; p2 = v.Buf[10]; Brr.Decode(M, 0, block, 4 * q, 16 - 4 * q, ref p1, ref p2, dec, 4 * q); for (int i = 4 * q; i < 16; i++) ring[3 + i] = dec[i];
                    pos = (3 + w << 16) + frac; next = block + 9 & 0xffff; end = (M[block] & 1) != 0; loop = (M[block] & 2) != 0;
                }
                else { half = 0; for (int i = 0; i < 12; i++) ring[3 + 16 + 4 * (q - 3) + i & 31] = v.Buf[i]; pos = (3 + 16 + w << 16) + frac; next = block; }
            }
            for (int i = 0; i < 35; i++) Bin.P16(S, o + 2 * i, ring[i & 31]);
            bool silent = v.Mode == 0 && env == 0 && v.KonDelay == 0; int state, rate, r;
            if (silent) { state = 0; rate = 1; r = 31; }
            else if (v.Mode == 0 && v.KonDelay == 0) { state = 2; rate = 1; r = 31; }
            else if ((adsr1 & 0x80) == 0) { state = gain < 0x80 ? 3 : 4 + (gain >> 5 & 3); r = gain < 0x80 ? 0 : gain & 31; rate = Rate(r); if (gain < 0x80 && v.KonDelay == 0) env = gain * 16; }
            else if (v.KonDelay > 0 || v.Mode == 1) { state = 9; r = (adsr1 & 15) * 2 + 1; rate = Rate(r); }
            else if (v.Mode == 2) { state = 10; r = 16 + (adsr1 >> 4 & 7) * 2; rate = Rate(r); }
            else { state = 11; r = adsr2 & 31; rate = Rate(r); }
            int left = rate <= 1 ? rate : (g.Counter + (r == 0 ? 0 : (r - 1) % 3 == 0 && r != 31 ? 0 : (r - 1) % 3 == 1 ? 1040 : 536)) % rate; if (left == 0) left = rate;
            int pitch = D[d + 2] | (D[d + 3] & 0x3f) << 8, vl = (sbyte)D[d], vr = (sbyte)D[d + 1];
            Bin.P16(S, o + 0x46, 0); Bin.P32(S, o + 0x48, (uint)pos); Bin.P32(S, o + 0x4c, (uint)pitch << 4); Bin.P32(S, o + 0x54, (uint)(vl * env >> 3)); Bin.P32(S, o + 0x58, (uint)(vr * env >> 3)); Bin.P16(S, o + 0x5c, vl); Bin.P16(S, o + 0x5e, vr);
            Bin.P32(S, o + 0x60, (uint)env); Bin.P16(S, o + 0x68, half); Bin.P16(S, o + 0x6a, D[d + 4] * 4); Bin.P16(S, o + 0x6c, dir); Bin.P16(S, o + 0x6e, next);
            Bin.P16(S, o + 0x70, Rates[(adsr1 & 15) * 2 + 1]); Bin.P16(S, o + 0x72, Rates[16 + (adsr1 >> 4 & 7) * 2]); Bin.P16(S, o + 0x74, ((adsr2 >> 5) + 1) * 255); Bin.P32(S, o + 0x78, (uint)Rate(adsr2 & 31));
            Bin.P32(S, o + 0x7c, (uint)left); Bin.P32(S, o + 0x80, (uint)rate); S[o + 0x88] = (byte)state; S[o + 0x89] = (byte)gain; S[o + 0x8a] = (byte)(adsr1 & 0x80); S[o + 0x8b] = (byte)(n > 0 ? D[0x2d] & 1 << n : 0); S[o + 0x8c] = (byte)(D[0x3d] & 1 << n);
            Bin.P32(S, o + 0x84, (D[0x4d] >> n & 1) != 0 ? 8u : 0u); S[o + 0x8d] = (byte)(end ? 1 : 0); S[o + 0x8e] = (byte)(loop ? 2 : 0);
        }
    }
}
