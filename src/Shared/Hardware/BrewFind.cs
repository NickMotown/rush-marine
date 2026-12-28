using System.Security.Cryptography;
using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The word search of Rush Marine 1.0.7's module, translated (the title's one long step, tick
/// 332 of the ticket's replay, runs 15 of its 18.8 million instructions in it, 2.2 million turns of its loop): module
/// offset 0x12E38, r0 a table of words, r1 the word sought, r2 how many words; back r0 the index of the first word
/// equal to r1, or -1 (docs/findings/rushmarine-2026-12.md, "The word search"). The translation leaves r0, r3, r12,
/// the flags and the CPU's instruction count as the instructions leave them (<c>BrewFindTests</c> runs both), reading
/// the table where they do. With 65,536 words or more it is left to the instructions: their index is cleared of bit
/// 16 at each turn (0x12E4C), so they never end there.
/// </summary>
public static class BrewFind
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    /// <summary>The routine's offset in the module, and its end.</summary>
    public const uint Entry = 0x12E38, End = 0x12E6C;

    /// <summary>SHA-256 of the module's bytes [<see cref="Entry"/>, <see cref="End"/>) in 1.0.7 (LG AX8600, 506,032 bytes).</summary>
    public const string Sha256 = "24e683c2a6ec277b51792e23ac1e0b029665bd0af5fe26205e3379606b35c67c";

    /// <summary>Puts the translation in a CPU's table of routines when the module's bytes are the ones translated; says which.</summary>
    public static bool Install(Func<ArmCpu, bool>?[] routines, byte[] image)
    {
        bool same = image.Length >= End && Convert.ToHexStringLower(SHA256.HashData(image.AsSpan((int)Entry, (int)(End - Entry)))) == Sha256;
        if (same) routines[Entry >> 2] = Run;
        Log.Info("brew:find", new { translated = same });
        return same;
    }

    /// <summary>0x12E38..0x12E68.</summary>
    public static bool Run(ArmCpu cpu)
    {
        var r = cpu.R;
        uint table = r[0], sought = r[1], count = r[2];
        if (count >= 0x10000) return false;
        uint index = 0, r12 = r[12];                        // 12e38 mov r3, #0; 12e3c b 0x12e5c
        long ran = 2;
        while (true)
        {
            ran += 2;                                       // 12e5c cmp r3, r2; 12e60 blo 0x12e40
            if (index >= count)
            {
                var cmp = ArmCpu.AddWithCarry(index, ~count, true);
                cpu.N = (int)cmp.Result < 0;
                cpu.Z = cmp.Result == 0;
                cpu.C = cmp.Carry;
                cpu.V = cmp.Overflow;
                r[0] = 0xFFFFFFFF;                          // 12e64 mvn r0, #0; 12e68 bx lr
                ran += 2;
                break;
            }
            r12 = cpu.Mem.Read32(table + (index << 2));     // 12e40 ldr r12, [r0, r3, lsl #2]; 12e44 cmp r12, r1
            if (r12 == sought)
            {
                cpu.N = false;
                cpu.Z = true;
                cpu.C = true;
                cpu.V = false;
                r[0] = index;                               // 12e48, 12e4c, 12e50 not taken; 12e54 mov r0, r3; 12e58 bx lr
                ran += 7;
                break;
            }
            index++;                                        // 12e48 addne r3, r3, #1; 12e4c bicne r3, r3, #0x10000; 12e50 bne 0x12e5c
            ran += 5;
        }
        r[3] = index;
        r[12] = r12;
        cpu.Instructions += ran;
        cpu.ReturnFromHost();
        return true;
    }
}
