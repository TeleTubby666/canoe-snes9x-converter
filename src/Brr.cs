// BRR sample blocks as the S-DSP decodes them (9 bytes -> 16 samples, stored as 16 bit with bit 0 clear).
namespace StateConv
{
    public static class Brr
    {
        // decodes samples first..first+count-1 of the block at addr; p1/p2 = the last two decoded samples
        public static void Decode(byte[] ram, int at, int addr, int first, int count, ref int p1, ref int p2, short[] dst, int d)
        {
            int header = ram[at + (addr & 0xffff)], shift = header >> 4, filter = header & 12;
            for (int i = first; i < first + count; i++)
            {
                int b = ram[at + (addr + 1 + i / 2 & 0xffff)], s = (i & 1) == 0 ? b >> 4 : b & 15; if (s > 7) s -= 16;
                if (shift < 13) s = (s << shift) >> 1; else s = s < 0 ? -0x800 : 0;
                int q2 = p2 >> 1;
                if (filter >= 8)
                {
                    s += p1; s -= q2;
                    if (filter == 8) { s += q2 >> 4; s += p1 * -3 >> 6; } else { s += p1 * -13 >> 7; s += q2 * 3 >> 4; }
                }
                else if (filter != 0) { s += p1 >> 1; s += -p1 >> 5; }
                if (s > 32767) s = 32767; else if (s < -32768) s = -32768;
                short r = (short)(s * 2); dst[d++] = r; p2 = p1; p1 = r;
            }
        }
    }
}
