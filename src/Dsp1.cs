// DSP-1: Canoe keeps an image of the chip's 256-word data RAM (D+40), snes9x named variables with the same values.
// The word numbers were found by running both cores with the same random commands.
using System;
using System.Collections.Generic;

namespace StateConv
{
    public static class Dsp1
    {
        const int Ram = 0x40; const string B = "DP1";
        static readonly string[] Names = { "CentreX", "CentreY", "VOffset", "VPlane_C", "SinAas", "CosAas", "SinAzs", "CosAzs", "SinAZS", "CosAZS", "SecAZS_C1", "SecAZS_E1", "SecAZS_C2", "SecAZS_E2", "Nx", "Ny", "Nz", "Gx", "Gy", "Gz", "G_Les",
            "Op02LFE", "Op02LES", "Op06X", "Op06Y", "Op06Z" };
        static readonly int[] Words = { 185, 169, 200, 76, 111, 110, 73, 72, 100, 101, 74, 202, 75, 203, 122, 106, 90, 187, 171, 155, 206, 207, 206, 188, 172, 156 };
        static readonly string[] Matrix = { "matrixA", "matrixB", "matrixC" };

        static int W(byte[] D, int n) { return Bin.U16(D, Ram + 2 * n); }
        static void Put(byte[] D, int n, long v) { Bin.P16(D, Ram + 2 * n, (int)v & 0xffff); }

        static void Normalize(int m, out int c, out int e)
        {
            m = (short)m; int i = 0x4000, n = 0;
            if (m < 0) while ((m & i) != 0 && i != 0) { i >>= 1; n++; } else while ((m & i) == 0 && i != 0) { i >>= 1; n++; }
            c = n > 0 ? m << n : m; e = -n;
        }

        public static void ToS9x(CanoeState c, Snapshot s)
        {
            byte[] D = c.D; s.Struct[B] = new Dictionary<string, long[]>(); bool used = false; for (int i = Ram; i < Ram + 512; i++) if (D[i] != 0) used = true;
            s[B, "waiting4command"] = D[0] != 0 ? 1 : 0; s[B, "first_parameter"] = D[0] != 0 || D[1] != 0 ? 1 : 0; s[B, "command"] = D[2];
            string[] n = { "in_count", "in_index", "out_count", "out_index" }; for (int i = 0; i < 4; i++) s[B, n[i]] = Bin.U16(D, 4 + 2 * i);
            var p = new long[512]; for (int i = 0; i < 16; i++) p[i] = D[0x0c + i]; s.SetArray(B, "parameters", p);
            p = new long[512]; for (int i = 0; i < 16; i++) p[i] = D[0x1c + i]; s.SetArray(B, "output", p);
            if (!used) return;
            for (int i = 0; i < Names.Length; i++) s[B, Names[i]] = W(D, Words[i]);
            int m, e; Normalize(W(D, 154), out m, out e); s[B, "VPlane_E"] = e; Normalize(W(D, 206), out m, out e); s[B, "C_Les"] = m; s[B, "E_Les"] = e;
            for (int k = 0; k < 3; k++) for (int j = 0; j < 3; j++) { var a = new long[3]; for (int i = 0; i < 3; i++) a[i] = W(D, 255 - 16 * k - 3 * j - i); s.SetArray(B, Matrix[j] + "[" + k + "]", a); }
            if (D[2] == 0x0a || D[2] == 0x1a) s[B, "Op0AVS"] = Bin.U16(D, 0x0c);
        }

        // the other words that the commands $06, $0A and $0E read follow from the variables
        public static void ToCanoe(Snapshot s, CanoeState c)
        {
            byte[] D = c.D; Array.Clear(D, 0, D.Length);
            D[0] = (byte)s[B, "waiting4command"]; D[1] = 0; D[2] = (byte)s[B, "command"];
            string[] n = { "in_count", "in_index", "out_count", "out_index" }; for (int i = 0; i < 4; i++) { long v = s[B, n[i]]; Bin.P16(D, 4 + 2 * i, v > 16 ? 0 : (int)v); }
            long[] p = s.Array(B, "parameters"), q = s.Array(B, "output"); for (int i = 0; i < 16; i++) { D[0x0c + i] = (byte)p[i]; D[0x1c + i] = (byte)q[i]; }
            for (int i = 0; i < Names.Length; i++) Put(D, Words[i], s[B, Names[i]]);
            Func<string, int> g = x => (short)s[B, x]; int sa = g("SinAas"), ca = g("CosAas"), sz = g("SinAzs"), cz = g("CosAzs"), e = g("VPlane_E");
            Put(D, 127, ca); Put(D, 126, -sa); Put(D, 201, sz); Put(D, 84, cz); Put(D, 85, -sz); Put(D, 91, -sz); Put(D, 92, 0); Put(D, 107, cz * ca >> 15); Put(D, 108, sa * 0x7fff >> 15);
            Put(D, 123, cz * -sa >> 15); Put(D, 124, ca * 0x7fff >> 15); Put(D, 204, 15 + e); Put(D, 154, (short)s[B, "VPlane_C"] >> -Math.Max(-15, Math.Min(0, e)));
            for (int k = 0; k < 3; k++) for (int j = 0; j < 3; j++) { long[] a = s.Array(B, Matrix[j] + "[" + k + "]"); for (int i = 0; i < 3; i++) Put(D, 255 - 16 * k - 3 * j - i, a[i]); }
        }
    }
}
