using System.Security.Cryptography;
using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The compiler's two software divides of Rush Marine 1.0.7's module, translated (78% of the
/// instructions of the story's first frames run in them, 314,000 calls a frame): the signed one at 0x240 and the
/// unsigned one at 0x318 (docs/findings/rushmarine-2026-12.md, "The divides"), r0 the divisor, r1 the dividend, back
/// r0 the quotient and r1 the remainder. A translation leaves r0-r3, r12, the flags and the CPU's instruction count as
/// the routine's own instructions leave them (the count is in the run's state hash), so a run is the same with it or
/// without; <c>BrewDivideTests</c> runs both on the same operands. It is installed only over the bytes it was
/// translated from; a divide by zero (the routine's branch to 0x830) is left to the instructions. <c>BrewFade</c>, the
/// screen fade translated, takes its divides from <see cref="RunSigned"/> and <see cref="RunUnsigned"/>.
/// </summary>
public static class BrewDivide
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    /// <summary>The routines' offsets in the module, and the end of the second.</summary>
    public const uint Signed = 0x240, Unsigned = 0x318, End = 0x3D8;

    /// <summary>SHA-256 of the module's bytes [<see cref="Signed"/>, <see cref="End"/>) in 1.0.7 (LG AX8600, 506,032 bytes).</summary>
    public const string Sha256 = "f9b5b933c40c41d22916cae208ed77e7732eae0cee1a345224e1308c5c4a5af1";

    /// <summary>What a divide leaves: the registers it writes, the flags, and how many instructions it ran.</summary>
    public readonly record struct Result(uint R0, uint R1, uint R2, uint R3, uint R12, bool N, bool Z, bool C, bool V, long Ran);

    /// <summary>Whether a module's bytes are the ones translated.</summary>
    public static bool Same(byte[] image) =>
        image.Length >= End && Convert.ToHexStringLower(SHA256.HashData(image.AsSpan((int)Signed, (int)(End - Signed)))) == Sha256;

    /// <summary>
    /// Puts the translations in a CPU's table of routines (a cell a word from the module's base) when the module's
    /// bytes are the ones translated; says which.
    /// </summary>
    public static bool Install(Func<ArmCpu, bool>?[] routines, byte[] image)
    {
        bool same = Same(image);
        if (same)
        {
            routines[Signed >> 2] = DivideSigned;
            routines[Unsigned >> 2] = DivideUnsigned;
        }
        Log.Info("brew:divide", new { translated = same });
        return same;
    }

    /// <summary>0x240..0x310: the signs taken off (r2 bit 31 the divisor's, r3 = that ^ the dividend's sign word), the divide, the signs put back.</summary>
    public static bool DivideSigned(ArmCpu cpu)
    {
        if (!RunSigned(cpu.R[0], cpu.R[1], out var left)) return false;
        Leave(cpu, left);
        return true;
    }

    /// <summary>The signed divide of <paramref name="r1"/> by <paramref name="r0"/> on values; false at a divide by zero.</summary>
    public static bool RunSigned(uint r0, uint r1, out Result left)
    {
        left = default;
        uint r2 = r0 & 0x80000000;                  // 240 ands r2, r0, #0x80000000
        if (r2 != 0) r0 = 0u - r0;                  // 244 rsbmi r0, r0, #0
        uint r3 = r2 ^ (uint)((int)r1 >> 31);       // 248 eors r3, r2, r1, asr #32 (carry: r1 bit 31)
        if (r1 >> 31 != 0) r1 = 0u - r1;            // 24c rsbhs r1, r1, #0
        long ran = 4;
        if (!Divide(ref r0, ref r1, ref r2, out uint r12, ref ran, out _, out _, out _, out bool v)) return false;
        bool c = (r3 >> 30 & 1) != 0;               // 304 eors r0, r2, r3, asr #31 (carry: r3 bit 30)
        r0 = r2 ^ (uint)((int)r3 >> 31);
        bool n = (int)r0 < 0, z = r0 == 0;
        r0 += r3 >> 31;                             // 308 add r0, r0, r3, lsr #31
        if (c) r1 = 0u - r1;                        // 30c rsbhs r1, r1, #0
        ran += 4;                                   // 304, 308, 30c, 310 bx lr
        left = new Result(r0, r1, r2, r3, r12, n, z, c, v, ran);
        return true;
    }

    /// <summary>0x318..0x3d4: r2 cleared, the divide, the quotient moved to r0; r3 untouched, the flags the last <c>adcs</c>'s.</summary>
    public static bool DivideUnsigned(ArmCpu cpu)
    {
        if (!RunUnsigned(cpu.R[0], cpu.R[1], cpu.R[3], out var left)) return false;
        Leave(cpu, left);
        return true;
    }

    /// <summary>The unsigned divide of <paramref name="r1"/> by <paramref name="r0"/> on values (<paramref name="r3"/> is kept); false at a divide by zero.</summary>
    public static bool RunUnsigned(uint r0, uint r1, uint r3, out Result left)
    {
        left = default;
        uint r2 = 0;                                // 318 mov r2, #0
        long ran = 1;
        if (!Divide(ref r0, ref r1, ref r2, out uint r12, ref ran, out bool n, out bool z, out bool c, out bool v)) return false;
        ran += 2;                                   // 3d0 mov r0, r2; 3d4 bx lr
        left = new Result(r2, r1, r2, r3, r12, n, z, c, v, ran);
        return true;
    }

    static void Leave(ArmCpu cpu, in Result left)
    {
        cpu.R[0] = left.R0;
        cpu.R[1] = left.R1;
        cpu.R[2] = left.R2;
        cpu.R[3] = left.R3;
        cpu.R[12] = left.R12;
        cpu.N = left.N;
        cpu.Z = left.Z;
        cpu.C = left.C;
        cpu.V = left.V;
        cpu.Instructions += left.Ran;
        cpu.ReturnFromHost();
    }

    /// <summary>
    /// The body both share, 0x250..0x300 (0x31c..0x3cc): the divisor moved up a byte at a time while it stays under the
    /// dividend (r2 taking 0xFF marks above the quotient, which the last <c>adcs</c> shifts out as the carry that sends
    /// the loop round again), then eight quotient bits a turn, each <c>rsbs r12, r0, r1, lsr #k</c> /
    /// <c>subhs r1, r1, r0, lsl #k</c> / <c>adc r2, r2, r2</c>. False at the divide by zero (0x298 <c>bhs 0x830</c>),
    /// nothing changed. <paramref name="ran"/> counts every instruction the routine fetches, a failed condition's too.
    /// </summary>
    static bool Divide(ref uint r0, ref uint r1, ref uint r2, out uint r12, ref long ran, out bool n, out bool z, out bool c, out bool v)
    {
        n = z = v = false;
        uint d = r0, rest = r1, q = r2;
        long count = ran;
        int k;
        c = rest >> 3 >= d; r12 = (rest >> 3) - d; count += 2;      // 250 rsbs, 254 blo 2dc
        if (!c) { k = 2; goto steps; }
        c = rest >> 8 >= d; r12 = (rest >> 8) - d; count += 2;      // 258 rsbs, 25c blo 2a0
        if (!c) { k = 7; goto steps; }
        d <<= 8; q |= 0xFF000000; count += 2;                       // 260 lsl, 264 orr
        c = rest >> 4 >= d; r12 = (rest >> 4) - d; count += 2;      // 268 rsbs, 26c blo 2d0
        if (!c) { k = 3; goto steps; }
        c = rest >> 8 >= d; r12 = (rest >> 8) - d; count += 2;      // 270 rsbs, 274 blo 2a0
        if (!c) { k = 7; goto steps; }
        d <<= 8; q |= 0x00FF0000; count += 2;                       // 278 lsl, 27c orr
        c = rest >> 8 >= d; r12 = (rest >> 8) - d; count += 3;      // 280 rsbs, 284 lslhs, 288 orrhs
        if (c) { d <<= 8; q |= 0x0000FF00; }
        c = rest >> 4 >= d; r12 = (rest >> 4) - d; count += 2;      // 28c rsbs, 290 blo 2d0
        if (!c) { k = 3; goto steps; }
        c = d == 0; r12 = 0u - d; count += 2;                       // 294 rsbs r12, r0, #0; 298 bhs 0x830
        if (c) return false;
        count++;                                                    // 29c lsrhs, not run
        k = 7;
    steps:
        while (true)
        {
            for (; k >= 1; k--)
            {
                c = rest >> k >= d; r12 = (rest >> k) - d;
                if (c) rest -= d << k;
                q = q + q + (c ? 1u : 0u);
                count += 3;
            }
            c = rest >= d; r12 = rest - d;                          // 2f4 rsbs r12, r0, r1
            if (c) rest -= d;                                       // 2f8 subhs
            var sum = ArmCpu.AddWithCarry(q, q, c);                 // 2fc adcs r2, r2, r2
            q = sum.Result; c = sum.Carry; v = sum.Overflow;
            n = (int)q < 0; z = q == 0;
            count += 4;                                             // and 300 bhs 29c
            if (!c) break;
            d >>= 8; count++;                                       // 29c lsrhs r0, r0, #8
            k = 7;
        }
        r0 = d; r1 = rest; r2 = q; ran = count;
        return true;
    }
}
