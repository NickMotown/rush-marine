namespace Core.Armv7;

/// <summary>
/// An ARMv7-A interpreter, the kit's one ARM CPU: written for Mega Man X for iPhone's differential tests
/// (mme-x-ios), moved here at its second use, the BREW phone game's own code (mme-classic-brew).
/// User-mode integer code in a flat little-endian address space, in both instruction sets — Thumb-2
/// (<c>ArmCpu.Thumb.cs</c>) and ARM (<c>ArmCpu.Arm.cs</c>) — with interworking,
/// conditional execution and IT blocks, the barrel shifter and the flags as the ARM Architecture Reference Manual
/// ARMv7-A/R edition ("ARM ARM" below) gives them in its pseudocode (A2.2 Shift, AddWithCarry; A8 per instruction).
/// No cycles, no exceptions, no privileged state; the floating point the iPhone game needs (<c>ArmCpu.Vfp.cs</c>): every other coprocessor instruction, every encoding outside
/// the set and every form the manual calls UNPREDICTABLE that the harness could otherwise run halts with its address
/// and encoding, never guessed. A call into the host (an import's stand-in, the platform a user supplies) is a jump to an
/// address at or above <see cref="HostBase"/>.
/// </summary>
public sealed partial class ArmCpu(ArmMemory memory)
{
    public const int Sp = 13, Lr = 14, Pc = 15;
    /// <summary>Addresses from here up are the host's: reaching one runs <see cref="Host"/> instead of fetching.</summary>
    public const uint HostBase = 0xFF000000;

    public readonly ArmMemory Mem = memory;
    /// <summary>r0-r15. r15 holds the address of the next instruction (not the pipeline's +4/+8: reads of PC as an
    /// operand add that themselves).</summary>
    public readonly uint[] R = new uint[16];
    /// <summary>APSR's condition flags.</summary>
    public bool N, Z, C, V;
    /// <summary>CPSR.T: executing Thumb.</summary>
    public bool Thumb;
    /// <summary>ITSTATE (ARM ARM A2.5.2): base condition in bits 7:5 with the mask below; 0 outside an IT block.</summary>
    public int ItState;
    /// <summary>The host's handler for a call that reached <see cref="HostBase"/> or above (an import's stand-in).</summary>
    public Action<ArmCpu>? Host;
    /// <summary>Names an address for a halt report (the image's symbols).</summary>
    public Func<uint, string?>? Describe;
    public long Instructions;
    /// <summary>The address of each recent instruction, a ring for the halt report.</summary>
    public readonly uint[] Recent = new uint[64];

    /// <summary>
    /// A count of the instructions run at each address from <see cref="ProfileBase"/> on, one cell a halfword, while it
    /// is set (which code a slow stretch spends its instructions in). Null in every run but a
    /// measurement's; while it is set every instruction is stepped, none run decoded (<c>ArmCpu.Decoded.cs</c>).
    /// </summary>
    public int[]? Profile;
    public uint ProfileBase;

    /// <summary>
    /// Routines of the program translated to C# (Rush Marine's software divides, run 314,000
    /// times a frame, and its screen fade): one cell a word from <see cref="RoutinesBase"/> on, a routine's cell
    /// holding its translation, every other cell null. Arriving at a routine's word in ARM state, the step asks the
    /// translation, which runs the routine, registers, flags, memory and <see cref="Instructions"/> left as its
    /// instructions leave them, returns as its <c>bx lr</c> does (or leaves the program counter inside the routine,
    /// the state there as the instructions leave it) and answers true; false leaves the step to the instructions.
    /// Set it again (and <see cref="RoutinesBase"/> before it) after writing its cells: the decoded instructions remember
    /// which words have a routine, and setting it forgets them.
    /// </summary>
    public Func<ArmCpu, bool>?[]? Routines
    {
        get => _routines;
        set
        {
            _routines = value;
            _decoded = [];
        }
    }

    Func<ArmCpu, bool>?[]? _routines;
    public uint RoutinesBase;

    // per-instruction state: the instruction's own address, its words, the address execution continues at
    uint _cia, _next;
    uint _word;
    ushort _hw1, _hw2;

    /// <summary>
    /// Calls the routine at <paramref name="entry"/> (bit 0 set for Thumb, as a BLX register would take it) with LR
    /// holding <paramref name="returnAddress"/>; the run stops when execution reaches that address (bit 0 dropped).
    /// Halts after <paramref name="maxInstructions"/>.
    /// </summary>
    public void Run(uint entry, uint returnAddress, long maxInstructions)
    {
        R[Lr] = returnAddress;
        BxTo(entry);
        uint stop = returnAddress & ~1u;
        long end = Instructions + maxInstructions;
        // the decoded run stops at a host address: a return address below them is looked for at each step
        bool decoded = stop >= HostBase;
        while (R[Pc] != stop)
        {
            if (Instructions >= end)
                throw new ArmHalt($"no return to 0x{returnAddress:x8} within {maxInstructions} instructions (at {Where(R[Pc])})");
            if (decoded && !Thumb && Profile is null && R[Pc] < HostBase && !(N && Z)) RunDecoded(end);
            else Step();
        }
    }

    /// <summary>The address with its symbol, for messages.</summary>
    public string Where(uint address)
    {
        string? name = Describe?.Invoke(address);
        return name is null ? $"0x{address:x8}" : $"0x{address:x8} ({name})";
    }

    public string RecentTrace()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < Recent.Length; i++)
        {
            uint a = Recent[(Instructions + i) % Recent.Length];
            if (a != 0) sb.Append($"{a:x8} ");
        }
        return sb.ToString();
    }

    /// <summary>Runs one instruction (or, at a host address, the host's stand-in).</summary>
    public void Step()
    {
        uint pc = R[Pc];
        if (pc >= HostBase)
        {
            if (Host is null) throw new ArmHalt($"call into the host at 0x{pc:x8} with no host");
            Host(this);
            return;
        }
        if (_routines is { } routines && !Thumb)
        {
            uint word = pc - RoutinesBase;
            if (word >> 2 < (uint)routines.Length && (word & 3) == 0 && routines[word >> 2] is { } routine && routine(this)) return;
        }
        _cia = pc;
        Recent[Instructions % Recent.Length] = pc;
        Instructions++;
        if (Profile is { } counts)
        {
            uint cell = (pc - ProfileBase) >> 1;
            if (cell < (uint)counts.Length) counts[cell]++;
        }
        if (Thumb) StepThumb();
        else StepArm();
        R[Pc] = _next;
    }

    /// <summary>Returns from a host stand-in as its <c>bx lr</c> would.</summary>
    public void ReturnFromHost() => BxTo(R[Lr]);

    ArmHalt Halt(string what) =>
        new($"{what} at {Where(_cia)} ({(Thumb ? "Thumb" : "ARM")} {Encoding()})");

    string Encoding() => Thumb
        ? (IsWide(_hw1) ? $"0x{_hw1:x4} 0x{_hw2:x4}" : $"0x{_hw1:x4}")
        : $"0x{_word:x8}";

    static bool IsWide(ushort hw1) => (hw1 >> 11) >= 0x1D;

    // ---- registers and PC writes (ARM ARM A2.3.1, B1.3.2) ----

    /// <summary>A register as an operand: PC reads as the instruction's address + 4 (Thumb) or + 8 (ARM).</summary>
    uint Reg(int n) => n == Pc ? _cia + (Thumb ? 4u : 8u) : R[n];

    /// <summary>PC as a literal base: Align(PC, 4).</summary>
    uint AlignedPc => Reg(Pc) & ~3u;

    /// <summary>A plain register write; one to PC from an instruction whose PC write the manual leaves UNPREDICTABLE halts.</summary>
    void SetReg(int d, uint value)
    {
        if (d == Pc) throw Halt("UNPREDICTABLE write of PC");
        R[d] = value;
    }

    /// <summary>BranchWritePC: a branch within the instruction set.</summary>
    void BranchTo(uint address) => _next = Thumb ? address & ~1u : address & ~3u;

    /// <summary>BXWritePC (and LoadWritePC, ARMv5 and later): bit 0 selects Thumb.</summary>
    void BxTo(uint address)
    {
        if ((address & 1) != 0)
        {
            Thumb = true;
            _next = address & ~1u;
        }
        else
        {
            if ((address & 2) != 0) throw new ArmHalt($"BX to 0x{address:x8}: an ARM address not word-aligned (UNPREDICTABLE)");
            Thumb = false;
            _next = address;
        }
        R[Pc] = _next;
    }

    /// <summary>ALUWritePC: interworking in ARM state, a plain branch in Thumb state.</summary>
    void AluWritePc(uint address)
    {
        if (Thumb) BranchTo(address);
        else BxTo(address);
    }

    // ---- conditions (ARM ARM A8.3) ----

    bool Passed(int cond) => cond switch
    {
        0 => Z,
        1 => !Z,
        2 => C,
        3 => !C,
        4 => N,
        5 => !N,
        6 => V,
        7 => !V,
        8 => C && !Z,
        9 => !C || Z,
        10 => N == V,
        11 => N != V,
        12 => !Z && N == V,
        13 => Z || N != V,
        14 => true,
        _ => throw Halt("condition 1111"),
    };

    void SetNz(uint result)
    {
        N = (int)result < 0;
        Z = result == 0;
    }

    // ---- the barrel shifter (ARM ARM A8.4) ----

    public const int Lsl = 0, Lsr = 1, Asr = 2, Ror = 3, Rrx = 4;

    /// <summary>DecodeImmShift: a 2-bit type and a 5-bit amount as an immediate shift encodes them.</summary>
    public static (int Type, int Amount) DecodeImmShift(int type, int imm5) => type switch
    {
        0 => (Lsl, imm5),
        1 => (Lsr, imm5 == 0 ? 32 : imm5),
        2 => (Asr, imm5 == 0 ? 32 : imm5),
        _ => imm5 == 0 ? (Rrx, 1) : (Ror, imm5),
    };

    /// <summary>Shift_C: the shifted value and the shifter's carry out; an amount of 0 leaves both as they were.</summary>
    public static (uint Result, bool Carry) ShiftC(uint value, int type, int amount, bool carryIn)
    {
        if (type == Rrx) return ((carryIn ? 0x80000000u : 0) | value >> 1, (value & 1) != 0);
        if (amount == 0) return (value, carryIn);
        switch (type)
        {
            case Lsl:
                if (amount < 32) return (value << amount, ((value >> (32 - amount)) & 1) != 0);
                return (0, amount == 32 && (value & 1) != 0);
            case Lsr:
                if (amount < 32) return (value >> amount, ((value >> (amount - 1)) & 1) != 0);
                return (0, amount == 32 && (value & 0x80000000) != 0);
            case Asr:
                if (amount < 32) return ((uint)((int)value >> amount), ((value >> (amount - 1)) & 1) != 0);
                return ((uint)((int)value >> 31), (value & 0x80000000) != 0);
            default: // ROR: by the amount mod 32, the carry is the result's bit 31
                {
                    int m = amount & 31;
                    uint r = m == 0 ? value : value >> m | value << (32 - m);
                    return (r, (r & 0x80000000) != 0);
                }
        }
    }

    /// <summary>AddWithCarry (ARM ARM A2.2.1): the sum, its carry out and its signed overflow.</summary>
    public static (uint Result, bool Carry, bool Overflow) AddWithCarry(uint x, uint y, bool carryIn)
    {
        ulong sum = (ulong)x + y + (carryIn ? 1u : 0u);
        uint r = (uint)sum;
        return (r, (sum >> 32) != 0, ((x ^ r) & (y ^ r) & 0x80000000) != 0);
    }

    // ---- data processing, shared by both sets: ARM's opcode numbering, with ORN (Thumb-2 only) as 16 ----

    public const int OpAnd = 0, OpEor = 1, OpSub = 2, OpRsb = 3, OpAdd = 4, OpAdc = 5, OpSbc = 6, OpRsc = 7,
        OpTst = 8, OpTeq = 9, OpCmp = 10, OpCmn = 11, OpOrr = 12, OpMov = 13, OpBic = 14, OpMvn = 15, OpOrn = 16;

    /// <summary>
    /// One data-processing operation on its first operand and its (already shifted) second operand, the shifter's carry
    /// given for the logical ones; writes Rd unless it is a test (TST/TEQ/CMP/CMN), and the flags when
    /// <paramref name="setFlags"/>. A write of PC goes through <see cref="AluWritePc"/>.
    /// </summary>
    void DataProcessing(int op, int rd, uint a, uint b, bool shifterCarry, bool setFlags)
    {
        uint result;
        bool logical = true, carry = shifterCarry, overflow = V;
        switch (op)
        {
            case OpAnd: case OpTst: result = a & b; break;
            case OpEor: case OpTeq: result = a ^ b; break;
            case OpOrr: result = a | b; break;
            case OpOrn: result = a | ~b; break;
            case OpMov: result = b; break;
            case OpBic: result = a & ~b; break;
            case OpMvn: result = ~b; break;
            default:
                {
                    logical = false;
                    (result, carry, overflow) = op switch
                    {
                        OpSub or OpCmp => AddWithCarry(a, ~b, true),
                        OpRsb => AddWithCarry(~a, b, true),
                        OpAdd or OpCmn => AddWithCarry(a, b, false),
                        OpAdc => AddWithCarry(a, b, C),
                        OpSbc => AddWithCarry(a, ~b, C),
                        OpRsc => AddWithCarry(~a, b, C),
                        _ => throw Halt($"data-processing opcode {op}"),
                    };
                    break;
                }
        }
        bool test = op is OpTst or OpTeq or OpCmp or OpCmn;
        if (!test)
        {
            if (rd == Pc)
            {
                if (setFlags) throw Halt("flag-setting write of PC (an exception return)");
                AluWritePc(result);
                return;
            }
            R[rd] = result;
        }
        if (setFlags || test)
        {
            SetNz(result);
            C = carry;
            if (!logical) V = overflow;
        }
    }

    // ---- loads and stores ----

    uint Load32(uint address) => Mem.Read32(address);

    /// <summary>LDRD/STRD/LDM/STM need a word-aligned address on ARMv7 (an alignment fault otherwise).</summary>
    void CheckWordAligned(uint address, string what)
    {
        if ((address & 3) != 0) throw Halt($"{what} at unaligned 0x{address:x8} (an alignment fault)");
    }

    /// <summary>
    /// LDM/STM over <paramref name="list"/> from <paramref name="start"/> upwards (the lowest register at the lowest
    /// address), then the base's write-back. A load of PC is LoadWritePC; a load that writes back into a base it also
    /// loads, or a store of the written-back base that is not the lowest register, is UNPREDICTABLE and halts.
    /// </summary>
    void Multiple(bool load, int rn, int list, uint start, bool writeBack, uint writeBackValue)
    {
        if (list == 0) throw Halt("LDM/STM with an empty list");
        CheckWordAligned(start, load ? "LDM" : "STM");
        bool baseInList = (list & (1 << rn)) != 0;
        if (writeBack && baseInList)
        {
            if (load) throw Halt("LDM with write-back to a base it loads (UNPREDICTABLE)");
            if ((list & ((1 << rn) - 1)) != 0) throw Halt("STM of a written-back base that is not the lowest register");
        }
        uint address = start;
        uint? newPc = null;
        for (int i = 0; i < 16; i++)
        {
            if ((list & (1 << i)) == 0) continue;
            if (load)
            {
                uint v = Load32(address);
                if (i == Pc) newPc = v;
                else R[i] = v;
            }
            else
            {
                if (i == Pc) throw Halt("STM of PC");
                Mem.Write32(address, Reg(i));
            }
            address += 4;
        }
        if (writeBack) R[rn] = writeBackValue;
        if (newPc is uint target) BxTo(target);
    }

    static int Count(int list) => System.Numerics.BitOperations.PopCount((uint)list);

    /// <summary>The width and signedness of a single load or store.</summary>
    enum Size { Byte, SignedByte, Half, SignedHalf, Word }

    /// <summary>
    /// A single load or store at <paramref name="offsetAddress"/> or, post-indexed, at the base, with the base's
    /// write-back. A load into PC is LoadWritePC (a word only); write-back into the register loaded halts (UNPREDICTABLE).
    /// </summary>
    void Single(bool load, Size size, int rt, int rn, uint offsetAddress, bool index, bool writeBack)
    {
        uint address = index ? offsetAddress : Reg(rn);
        if (writeBack && (rn == Pc || (load && rn == rt))) throw Halt("load/store write-back to PC or to the register loaded");
        if (load)
        {
            uint v = size switch
            {
                Size.Byte => Mem.Read8(address),
                Size.SignedByte => (uint)(sbyte)Mem.Read8(address),
                Size.Half => Mem.Read16(address),
                Size.SignedHalf => (uint)(short)Mem.Read16(address),
                _ => Mem.Read32(address),
            };
            if (writeBack) R[rn] = offsetAddress;
            if (rt == Pc)
            {
                if (size != Size.Word) throw Halt("a narrow load into PC");
                BxTo(v);
            }
            else R[rt] = v;
        }
        else
        {
            uint v = Reg(rt);
            switch (size)
            {
                case Size.Byte: Mem.Write8(address, (byte)v); break;
                case Size.Half: Mem.Write16(address, (ushort)v); break;
                case Size.Word: Mem.Write32(address, v); break;
                default: throw Halt("a signed store");
            }
            if (writeBack) R[rn] = offsetAddress;
        }
    }

    /// <summary>LDRD/STRD of Rt and Rt2 at a word-aligned address, then the base's write-back.</summary>
    void Dual(bool load, int rt, int rt2, int rn, uint offsetAddress, bool index, bool writeBack)
    {
        uint address = index ? offsetAddress : Reg(rn);
        CheckWordAligned(address, load ? "LDRD" : "STRD");
        if (rt == Pc || rt2 == Pc || (load && rt == rt2)) throw Halt("LDRD/STRD of PC or of one register twice");
        if (writeBack && (rn == Pc || rn == rt || rn == rt2)) throw Halt("LDRD/STRD write-back to PC or to a register moved");
        if (load)
        {
            uint lo = Load32(address), hi = Load32(address + 4);
            R[rt] = lo;
            R[rt2] = hi;
        }
        else
        {
            Mem.Write32(address, Reg(rt));
            Mem.Write32(address + 4, Reg(rt2));
        }
        if (writeBack) R[rn] = offsetAddress;
    }

    // ---- multiplies and bit-field helpers shared by both sets ----

    static ulong Unsigned64(uint lo, uint hi) => (ulong)hi << 32 | lo;

    /// <summary>SMMUL/SMMLA/SMMLS: the high word of (Ra:0) ± Rn×Rm, with Rn×Rm signed, rounded when R.</summary>
    static uint MostSignificantMultiply(uint rn, uint rm, uint ra, bool accumulate, bool subtract, bool round)
    {
        long product = (long)(int)rn * (int)rm;
        long acc = accumulate ? (long)((ulong)ra << 32) : 0;
        long sum = subtract ? acc - product : acc + product;
        if (round) sum += 0x80000000L;
        return (uint)((ulong)sum >> 32);
    }

    /// <summary>The 32-bit rotation an extend instruction applies first (ROR by 0, 8, 16 or 24).</summary>
    static uint Rotated(uint value, int rotation) => rotation == 0 ? value : value >> rotation | value << (32 - rotation);

    /// <summary>The extend family by its ARM opcode bits 22:20 (SXTB16 and UXTB16 excluded): its value from the rotated source.</summary>
    uint Extend(int kind, uint rotated) => kind switch
    {
        0b010 => (uint)(sbyte)rotated,
        0b011 => (uint)(short)rotated,
        0b110 => rotated & 0xFF,
        0b111 => rotated & 0xFFFF,
        _ => throw Halt($"extend kind {kind}"),
    };

    static uint Rbit(uint v)
    {
        uint r = 0;
        for (int i = 0; i < 32; i++) r |= ((v >> i) & 1) << (31 - i);
        return r;
    }

    static uint Rev16(uint v) => (v & 0x00FF00FF) << 8 | (v & 0xFF00FF00) >> 8;

    static uint RevSh(uint v) => (uint)(short)(ushort)((v & 0xFF) << 8 | (v >> 8) & 0xFF);

    static uint BitMask(int width) => width >= 32 ? 0xFFFFFFFFu : (1u << width) - 1;
}
