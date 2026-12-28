using System.Security.Cryptography;
using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The screen fade of Rush Marine 1.0.7's module, translated (after the divides, the 2.2 million
/// instructions a frame left in the story's first frames are this routine's own): module offset 0xED70, r1 a bitmap's
/// record (pixels at +8, width at +0x14, height at +0x16, a row's bytes at +0x18, bits a pixel at +0x1C, the colour
/// layout at +0x1D), r2, r3 and the fifth argument three factors, each held to 0..255. Every pixel's three channels
/// are widened to 0..255 (× 255 ÷ the channel's highest value), multiplied by their factor, divided by 255 and
/// narrowed back (× the highest value ÷ 255): nine calls of the software divides a pixel
/// (docs/findings/rushmarine-2026-12.md, "The fade").
///
/// The translation runs 0xED70..0xF210 (the entry, the rows, the pixels) and leaves the program at 0xF214, where the
/// routine goes on to its two calls: every register, the flags, the stack's frame, the pixels and the CPU's instruction
/// count as the instructions leave them there (<c>BrewFadeTests</c> runs both). It reads and writes memory where the
/// instructions do, in their order, so nothing is assumed of where the record, the pixels and the stack lie. A divide's
/// quotient is the machine's; how many instructions the routine's divide runs for a pair of operands is asked once of
/// <see cref="BrewDivide"/> and kept (a byte for each dividend under 65,536, 64 KB a divisor met: six for a layout's
/// three highest values and 255).
/// </summary>
public sealed class BrewFade
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    /// <summary>The routine's offset in the module, and where the translation leaves it.</summary>
    public const uint Entry = 0xED70, Leave = 0xF214;

    /// <summary>SHA-256 of the module's bytes [<see cref="Entry"/>, <see cref="Leave"/>) in 1.0.7 (LG AX8600, 506,032 bytes).</summary>
    public const string Sha256 = "00e4ae2cfde9731f919e3cac7d67c41a3e3286c60659a0d68841ac5b18371cf6";

    readonly uint _base;
    readonly byte[]?[] _counts = new byte[256][];

    BrewFade(uint imageBase) => _base = imageBase;

    /// <summary>
    /// Puts the translation in a CPU's table of routines when the module's bytes are the ones translated and the
    /// divides' are too (the fade calls them); says which.
    /// </summary>
    public static bool Install(Func<ArmCpu, bool>?[] routines, byte[] image, uint imageBase, bool divides)
    {
        bool same = divides && image.Length >= Leave && Convert.ToHexStringLower(SHA256.HashData(image.AsSpan((int)Entry, (int)(Leave - Entry)))) == Sha256;
        if (same) routines[Entry >> 2] = new BrewFade(imageBase).Run;
        Log.Info("brew:fade", new { translated = same });
        return same;
    }

    /// <summary>
    /// A divide of the pixel loop: the quotient, and the instructions the routine at 0x240 (signed) or 0x318 runs for
    /// it added to <paramref name="ran"/>. Both run the same body on operands that are not negative, 8 instructions
    /// around it in the signed one and 3 in the other.
    /// </summary>
    uint Div(bool signed, uint divisor, uint dividend, ref long ran)
    {
        if (dividend < 0x10000 && divisor - 1 < 255)
        {
            var counts = _counts[divisor] ??= new byte[0x10000];
            int body = counts[dividend];
            if (body == 0)
            {
                BrewDivide.RunUnsigned(divisor, dividend, 0, out var counted);
                body = (int)counted.Ran - 3;
                if (body < 256) counts[dividend] = (byte)body;
            }
            ran += body + (signed ? 8 : 3);
            return dividend / divisor;
        }
        BrewDivide.Result left;
        if (!(signed ? BrewDivide.RunSigned(divisor, dividend, out left) : BrewDivide.RunUnsigned(divisor, dividend, 0, out left)))
            throw new ArmHalt($"the fade divides 0x{dividend:x8} by zero (0x{_base + Entry:x8})");
        ran += left.Ran;
        return left.R0;
    }

    /// <summary>
    /// A 16-bit pixel's three channels (0xEEDC, 0xEF8C, 0xF054, 0xF114: one block a layout, the same but for the
    /// shifts): red is <paramref name="pixel"/> >> <paramref name="redDown"/>, green (pixel &lt;&lt; greenUp) >> greenDown,
    /// blue pixel &amp; maxBlue; the widened values are kept at sp+8, sp+0xC and sp+0x10 as the routine keeps them.
    /// </summary>
    uint Wide(ArmMemory mem, uint sp, uint pixel, uint red, uint green, uint blue, int redDown, int greenUp, int greenDown, uint maxRed, uint maxGreen, uint maxBlue, int outUp, int outDown, int greenPlace, ref long ran)
    {
        mem.Write32(sp + 8, Div(true, maxRed, (pixel >> redDown) * 255, ref ran));
        mem.Write32(sp + 0xC, Div(false, maxGreen, (pixel << greenUp >> greenDown) * 255, ref ran));
        mem.Write32(sp + 0x10, Div(false, maxBlue, (pixel & maxBlue) * 255, ref ran));
        uint r11 = Div(true, 255, red * mem.Read32(sp + 8), ref ran);
        mem.Write32(sp + 0xC, Div(true, 255, green * mem.Read32(sp + 0xC), ref ran));
        mem.Write32(sp + 0x10, Div(true, 255, blue * mem.Read32(sp + 0x10), ref ran));
        r11 = Div(true, 255, r11 * maxRed, ref ran) << outUp >> outDown;
        r11 |= (Div(true, 255, mem.Read32(sp + 0xC) * maxGreen, ref ran) & maxGreen) << greenPlace;
        r11 |= Div(true, 255, mem.Read32(sp + 0x10) * maxBlue, ref ran) & maxBlue;
        return r11;
    }

    static uint Held(uint factor) => (uint)Math.Clamp((int)factor, 0, 255);

    /// <summary>0xED70..0xF210, then the program counter at 0xF214. False, nothing touched, when the bitmap has under 8 bits a pixel (the row's divide would be by zero: left to the instructions).</summary>
    public bool Run(ArmCpu cpu)
    {
        var mem = cpu.Mem;
        var r = cpu.R;
        uint r4 = r[1];
        if (mem.Read8(r4 + 0x1C) >> 3 == 0) return false;

        // ed70 push {r4-r11, lr}; ed80 sub sp, sp, #36; the factors held to 0..255: r6 from r2, r7 from r3, r5 from the
        // caller's first stack word; r4 the record; the row r1, r11 and the row's first pixel r10 cleared; b 0xf204
        uint sp = r[ArmCpu.Sp] - 36;
        for (int k = 0; k < 8; k++) mem.Write32(sp + 4 * (uint)k, r[4 + k]);
        mem.Write32(sp + 32, r[ArmCpu.Lr]);
        sp -= 36;
        uint r6 = Held(r[2]), r7 = Held(r[3]), r5 = Held(mem.Read32(sp + 0x48));
        uint r0, r1 = 0, r2 = r[2], r3 = r[3], r8 = r[8], r9 = r[9], r10 = 0, r11 = 0, r12 = r[12], lr = r[ArmCpu.Lr];
        long ran = 22;
        while (true)
        {
            mem.Write32(sp + 4, r1);                            // f204 str r1, [sp, #4]
            r0 = mem.Read16(r4 + 22);                           // f208 ldrh r0, [r4, #22]
            ran += 4;                                           // f20c cmp r0, r1; f210 bgt 0xedc8
            if ((int)r0 <= (int)r1) break;
            r8 = 0;                                             // edc8 mov r8, #0; edcc b 0xf1dc
            ran += 2;
            while (true)
            {
                r0 = mem.Read16(r4 + 20);                       // f1dc ldrh r0, [r4, #20]; f1e0 cmp r0, r8; f1e4 bgt 0xedd0
                ran += 3;
                if ((int)r0 <= (int)r8) break;
                bool eight = mem.Read8(r4 + 0x1C) == 8;         // edd0 ldrb r0, [r4, #0x1c]; edd4 cmp r0, #8
                r0 = mem.Read32(r4 + 8);                        // edd8 ldr r0, [r4, #8]; eddc bne 0xeec4
                ran += 4;
                if (eight)
                {
                    r1 = r10 + r8;                              // ede0..edf8: the pixel's byte, 3-3-2
                    mem.Write32(sp + 0x1C, r1);
                    mem.Write32(sp + 0x20, r0);
                    r9 = mem.Read8(r0 + r1);
                    ran += 7;
                    if (mem.Read8(r4 + 0x1D) == 8)
                    {
                        mem.Write32(sp + 8, Div(true, 7, (r9 >> 5) * 255, ref ran));                    // edfc
                        r11 = Div(false, 7, (r9 << 27 >> 29) * 255, ref ran);                           // ee10
                        mem.Write32(sp + 0x10, Div(false, 3, (r9 & 3) * 255, ref ran));                 // ee28
                        r9 = Div(true, 255, r5 * mem.Read32(sp + 8), ref ran);                          // ee3c
                        r11 = Div(true, 255, r7 * r11, ref ran);                                        // ee50
                        mem.Write32(sp + 0x10, Div(true, 255, r6 * mem.Read32(sp + 0x10), ref ran));    // ee60
                        r9 = Div(true, 255, r9 * 7, ref ran) << 29 >> 24;                               // ee74
                        r9 |= (Div(true, 255, r11 * 7, ref ran) & 7) << 2;                              // ee88
                        r11 = r9 | (Div(true, 255, mem.Read32(sp + 0x10) * 3, ref ran) & 3);            // ee9c
                        ran += 46;
                    }
                    r0 = mem.Read32(sp + 0x20);                 // eeb4..eec0: the byte back (r11 as it stands when the layout is another)
                    r1 = mem.Read32(sp + 0x1C);
                    mem.Write8(r0 + r1, (byte)r11);
                    ran += 4;
                }
                else
                {
                    r1 = r10 + r8;                              // eec4..eed8: the pixel's halfword
                    r9 = r0 + (r1 << 1);
                    r11 = mem.Read16(r9);
                    r0 = mem.Read8(r4 + 0x1D);
                    ran += 6;
                    if (r0 == 16)                               // eedc: 5-6-5
                    {
                        r11 = Wide(mem, sp, r11, r5, r7, r6, 11, 21, 26, 31, 63, 31, 27, 16, 5, ref ran);
                        ran += 42 + 8;
                    }
                    else if (r0 == 12)                          // ef84 cmp, bne; ef8c: 4-4-4
                    {
                        r11 = Wide(mem, sp, r11, r5, r7, r6, 8, 24, 28, 15, 15, 15, 28, 20, 4, ref ran);
                        ran += 2 + 48 + 2;
                    }
                    else if (r0 == 18)                          // f04c cmp, bne; f054: 6-6-6
                    {
                        r11 = Wide(mem, sp, r11, r5, r7, r6, 12, 20, 26, 63, 63, 63, 26, 14, 6, ref ran);
                        ran += 2 + 2 + 48 + 2;
                    }
                    else                                        // f114: 5-5-5
                    {
                        r11 = Wide(mem, sp, r11, r5, r7, r6, 10, 22, 27, 31, 31, 31, 27, 17, 5, ref ran);
                        ran += 2 + 2 + 41 + 8;
                    }
                    mem.Write16(r9, (ushort)r11);               // f1d4 strh r11, [r9]
                }
                r8++;                                           // f1d8 add r8, r8, #1
                ran++;
            }
            r1 = (uint)(short)mem.Read16(r4 + 24);              // f1e8 ldrsh r1, [r4, #24]
            r0 = (uint)mem.Read8(r4 + 0x1C) >> 3;               // f1ec ldrb r0, [r4, #0x1c]; f1f0 lsr r0, r0, #3
            if (!BrewDivide.RunSigned(r0, r1, out var row))     // f1f4 bl 0x240: the row's length in pixels
                throw new ArmHalt($"the fade's bitmap at 0x{r4:x8} came to under 8 bits a pixel inside the fade (0x{_base + 0xF1F4:x8})");
            r2 = row.R2;
            r3 = row.R3;
            r12 = row.R12;
            lr = _base + 0xF1F8;
            r1 = mem.Read32(sp + 4);                            // f1f8 ldr r1, [sp, #4]
            r10 = row.R0 + r10;                                 // f1fc add r10, r0, r10
            r1++;                                               // f200 add r1, r1, #1
            ran += 4 + row.Ran + 3;
        }
        var cmp = ArmCpu.AddWithCarry(r0, ~r1, true);           // the last f20c cmp r0, r1
        cpu.N = (int)cmp.Result < 0;
        cpu.Z = cmp.Result == 0;
        cpu.C = cmp.Carry;
        cpu.V = cmp.Overflow;
        r[0] = r0;
        r[1] = r1;
        r[2] = r2;
        r[3] = r3;
        r[4] = r4;
        r[5] = r5;
        r[6] = r6;
        r[7] = r7;
        r[8] = r8;
        r[9] = r9;
        r[10] = r10;
        r[11] = r11;
        r[12] = r12;
        r[ArmCpu.Sp] = sp;
        r[ArmCpu.Lr] = lr;
        r[ArmCpu.Pc] = _base + Leave;
        cpu.Instructions += ran;
        return true;
    }
}
