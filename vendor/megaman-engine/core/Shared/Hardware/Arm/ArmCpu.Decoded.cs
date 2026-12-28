using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Core.Armv7;

/// <summary>
/// ARM code run from decoded instructions (an update of Rush Marine's play runs 125,000
/// instructions, its fades and loads tens of millions, each decoded again every time). An instruction is decoded the first time it
/// is reached and kept beside its word, one array a page of code; the word is compared with the memory's at each run, so
/// code written over is decoded again. The common instructions run here; every other one (a form that halts, a coprocessor's,
/// one with PC where few put it, an access that leaves its page or is unmapped, a translated routine's word) goes to
/// <see cref="Step"/>, with the registers, the flags and the count as the instructions before it leave them. So a run is the
/// same either way, the instruction count and <see cref="Recent"/> included (<c>ArmCpuDecodedTests</c> runs both), but
/// that a translated routine's own address enters <see cref="Recent"/> here, which only a halt's report reads.
/// </summary>
public sealed partial class ArmCpu
{
    /// <summary>What a decoded instruction does; the letter after the name is its second operand or its address: I an
    /// immediate, L a register shifted left by 0 to 31, W a base written back.</summary>
    enum Does : byte
    {
        /// <summary>Not decoded yet (a zeroed cell).</summary>
        Unknown,
        /// <summary>Left to <see cref="Step"/>.</summary>
        Stepped,
        Branch, BranchLink, Bx, BlxRegister, AddPc, LoadPc,
        AndI, EorI, SubI, RsbI, AddI, OrrI, MovI, BicI, MvnI, CmpI, CmnI, TstI, SubsI, AddsI,
        AndL, EorL, SubL, RsbL, AddL, OrrL, MovL, BicL, MvnL, CmpL, CmnL, TstL, SubsL, AddsL,
        MovLsr, MovAsr,
        /// <summary>An address and a register: <c>add rd, pc, rm</c>, position-independent code's.</summary>
        AddBase,
        /// <summary>Any other data processing: the opcode, the S bit and the operand's form in <see cref="Op.Extra"/>.</summary>
        Data,
        Mul, Mla, MulLong,
        LdrLiteral,
        LdrI, StrI, LdrbI, StrbI, LdrhI, StrhI, LdrsbI, LdrshI,
        LdrL, StrL, LdrbL, StrbL, LdrhL, StrhL, LdrsbL, LdrshL,
        LdrW, StrW, LdrbW, StrbW, LdrhW, StrhW,
        Ldm, Stm,
    }

    /// <summary>A decoded instruction, 16 bytes.</summary>
    struct Op
    {
        /// <summary>The word it was decoded from.</summary>
        public uint Word;
        /// <summary>The immediate, the target, the address or the register list.</summary>
        public uint Imm;
        /// <summary>The condition: the bit of each value of NZCV (N at 8, V at 1) under which it runs.</summary>
        public ushort Passes;
        public Does Does;
        public byte Rd, Rn, Rm;
        /// <summary>A shift's amount or its register; a block transfer's base change (signed).</summary>
        public byte Amount;
        public byte Extra;
    }

    const ushort Always = 0xFFFF;
    const int OpsPerPage = ArmMemory.PageSize / 4;

    // a page of code's decoded instructions, by its number; as long as the highest page run needs
    Op[]?[] _decoded = [];

    static readonly ushort[] ConditionMasks = MakeConditionMasks();

    static ushort[] MakeConditionMasks()
    {
        var masks = new ushort[15];
        for (int flags = 0; flags < 16; flags++)
        {
            bool n = (flags & 8) != 0, z = (flags & 4) != 0, c = (flags & 2) != 0, v = (flags & 1) != 0;
            // ARM ARM A8.3, as Passed
            bool[] passed = [z, !z, c, !c, n, !n, v, !v, c && !z, !c || z, n == v, n != v, !z && n == v, z || n != v, true];
            for (int cond = 0; cond < masks.Length; cond++)
                if (passed[cond]) masks[cond] |= (ushort)(1 << flags);
        }
        return masks;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ref uint At(ref uint registers, byte n) => ref Unsafe.Add(ref registers, (nuint)n);

    /// <summary>The memory at <paramref name="address"/>, for an access of up to PageSize - <paramref name="last"/> bytes; a
    /// null reference when the page is not mapped or the access leaves it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ref byte Bytes(ref byte[]? pages, uint address, uint last)
    {
        var page = Unsafe.Add(ref pages, (nuint)(address >> ArmMemory.PageBits));
        uint offset = address & (ArmMemory.PageSize - 1);
        if (page is null || offset > last) return ref Unsafe.NullRef<byte>();
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(page), (nuint)offset);
    }

    Op[] DecodedPage(uint page)
    {
        if (page >= (uint)_decoded.Length) Array.Resize(ref _decoded, (int)System.Numerics.BitOperations.RoundUpToPowerOf2(page + 1));
        return _decoded[page] ??= new Op[OpsPerPage];
    }

    /// <summary>
    /// Runs ARM code from r15 until it reaches a host address or Thumb code, or <see cref="Instructions"/> reaches
    /// <paramref name="end"/>. Called in ARM state below <see cref="HostBase"/>, N and Z not both set (no result sets
    /// both; they are kept here as the result they came from).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void RunDecoded(long end)
    {
        const uint Word = ArmMemory.PageSize - 4, Half = ArmMemory.PageSize - 2, One = ArmMemory.PageSize - 1;
        ref uint r = ref MemoryMarshal.GetArrayDataReference(R);
        ref uint recent = ref MemoryMarshal.GetArrayDataReference(Recent);
        ref byte[]? pages = ref MemoryMarshal.GetArrayDataReference(Mem.Pages);
        uint pc = R[Pc];
        long count = Instructions;
        // N is nz's bit 31 and Z its being 0; C is 0 or 1; V is v's bit 31
        uint nz = Z ? 0 : N ? 0x80000000 : 1, c = C ? 1u : 0, v = V ? 0x80000000 : 0;

    page:
        if (pc >= HostBase || (pc & 3) != 0 || Unsafe.Add(ref pages, (nuint)(pc >> ArmMemory.PageBits)) is not { } bytes)
        {
            R[Pc] = pc;
            Instructions = count;
            N = (int)nz < 0;
            Z = nz == 0;
            C = c != 0;
            V = (int)v < 0;
            if (pc < HostBase) Step(); // it halts, naming the address
            return;
        }
        uint pageStart = pc & ~(uint)(ArmMemory.PageSize - 1);
        ref byte code = ref MemoryMarshal.GetArrayDataReference(bytes);
        ref Op ops = ref MemoryMarshal.GetArrayDataReference(DecodedPage(pc >> ArmMemory.PageBits));

        while (true)
        {
            uint offset = pc - pageStart;
            if (offset >= ArmMemory.PageSize) goto page;
            if (count >= end)
            {
                R[Pc] = pc;
                Instructions = count;
                N = (int)nz < 0;
                Z = nz == 0;
                C = c != 0;
                V = (int)v < 0;
                return;
            }
            ref Op op = ref Unsafe.Add(ref ops, (nuint)(offset >> 2));
            uint word = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref code, (nuint)offset));
            if (op.Word != word || op.Does == Does.Unknown) Decode(ref op, word, pc);
            Unsafe.Add(ref recent, (nuint)((uint)count & 63)) = pc;
            count++;
            if (op.Passes != Always)
            {
                int flags = (int)(nz >> 31 << 3 | (nz == 0 ? 4u : 0u) | c << 1 | v >> 31);
                if ((op.Passes >> flags & 1) == 0)
                {
                    pc += 4;
                    continue;
                }
            }
            switch (op.Does)
            {
                case Does.Branch:
                    pc = op.Imm;
                    continue;
                case Does.BranchLink:
                    At(ref r, Lr) = pc + 4;
                    pc = op.Imm;
                    continue;
                case Does.Bx:
                    {
                        uint target = At(ref r, op.Rm);
                        if ((target & 3) != 0) goto step;
                        pc = target;
                        continue;
                    }
                case Does.BlxRegister:
                    {
                        uint target = At(ref r, op.Rm);
                        if ((target & 3) != 0) goto step;
                        At(ref r, Lr) = pc + 4;
                        pc = target;
                        continue;
                    }
                case Does.AddPc:
                    {
                        uint target = op.Imm + (At(ref r, op.Rm) << op.Amount);
                        if ((target & 3) != 0) goto step;
                        pc = target;
                        continue;
                    }
                case Does.LoadPc:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + op.Imm, Word);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        uint target = Unsafe.ReadUnaligned<uint>(ref m);
                        if ((target & 3) != 0) goto step;
                        pc = target;
                        continue;
                    }

                case Does.AndI: At(ref r, op.Rd) = At(ref r, op.Rn) & op.Imm; break;
                case Does.EorI: At(ref r, op.Rd) = At(ref r, op.Rn) ^ op.Imm; break;
                case Does.SubI: At(ref r, op.Rd) = At(ref r, op.Rn) - op.Imm; break;
                case Does.RsbI: At(ref r, op.Rd) = op.Imm - At(ref r, op.Rn); break;
                case Does.AddI: At(ref r, op.Rd) = At(ref r, op.Rn) + op.Imm; break;
                case Does.OrrI: At(ref r, op.Rd) = At(ref r, op.Rn) | op.Imm; break;
                case Does.MovI: At(ref r, op.Rd) = op.Imm; break;
                case Does.BicI: At(ref r, op.Rd) = At(ref r, op.Rn) & ~op.Imm; break;
                case Does.MvnI: At(ref r, op.Rd) = ~op.Imm; break;
                case Does.CmpI:
                    {
                        uint a = At(ref r, op.Rn), b = op.Imm;
                        nz = a - b;
                        c = a >= b ? 1u : 0;
                        v = (a ^ b) & (a ^ nz);
                        break;
                    }
                case Does.CmnI:
                    {
                        uint a = At(ref r, op.Rn), b = op.Imm;
                        nz = a + b;
                        c = nz < a ? 1u : 0;
                        v = (a ^ nz) & (b ^ nz);
                        break;
                    }
                case Does.TstI:
                    nz = At(ref r, op.Rn) & op.Imm;
                    if (op.Amount != 0) c = op.Imm >> 31;
                    break;
                case Does.SubsI:
                    {
                        uint a = At(ref r, op.Rn), b = op.Imm;
                        nz = a - b;
                        c = a >= b ? 1u : 0;
                        v = (a ^ b) & (a ^ nz);
                        At(ref r, op.Rd) = nz;
                        break;
                    }
                case Does.AddsI:
                    {
                        uint a = At(ref r, op.Rn), b = op.Imm;
                        nz = a + b;
                        c = nz < a ? 1u : 0;
                        v = (a ^ nz) & (b ^ nz);
                        At(ref r, op.Rd) = nz;
                        break;
                    }

                case Does.AndL: At(ref r, op.Rd) = At(ref r, op.Rn) & (At(ref r, op.Rm) << op.Amount); break;
                case Does.EorL: At(ref r, op.Rd) = At(ref r, op.Rn) ^ (At(ref r, op.Rm) << op.Amount); break;
                case Does.SubL: At(ref r, op.Rd) = At(ref r, op.Rn) - (At(ref r, op.Rm) << op.Amount); break;
                case Does.RsbL: At(ref r, op.Rd) = (At(ref r, op.Rm) << op.Amount) - At(ref r, op.Rn); break;
                case Does.AddL: At(ref r, op.Rd) = At(ref r, op.Rn) + (At(ref r, op.Rm) << op.Amount); break;
                case Does.OrrL: At(ref r, op.Rd) = At(ref r, op.Rn) | (At(ref r, op.Rm) << op.Amount); break;
                case Does.MovL: At(ref r, op.Rd) = At(ref r, op.Rm) << op.Amount; break;
                case Does.BicL: At(ref r, op.Rd) = At(ref r, op.Rn) & ~(At(ref r, op.Rm) << op.Amount); break;
                case Does.MvnL: At(ref r, op.Rd) = ~(At(ref r, op.Rm) << op.Amount); break;
                case Does.CmpL:
                    {
                        uint a = At(ref r, op.Rn), b = At(ref r, op.Rm) << op.Amount;
                        nz = a - b;
                        c = a >= b ? 1u : 0;
                        v = (a ^ b) & (a ^ nz);
                        break;
                    }
                case Does.CmnL:
                    {
                        uint a = At(ref r, op.Rn), b = At(ref r, op.Rm) << op.Amount;
                        nz = a + b;
                        c = nz < a ? 1u : 0;
                        v = (a ^ nz) & (b ^ nz);
                        break;
                    }
                case Does.TstL:
                    {
                        uint b = At(ref r, op.Rm);
                        nz = At(ref r, op.Rn) & (b << op.Amount);
                        if (op.Amount != 0) c = b >> (32 - op.Amount) & 1;
                        break;
                    }
                case Does.SubsL:
                    {
                        uint a = At(ref r, op.Rn), b = At(ref r, op.Rm) << op.Amount;
                        nz = a - b;
                        c = a >= b ? 1u : 0;
                        v = (a ^ b) & (a ^ nz);
                        At(ref r, op.Rd) = nz;
                        break;
                    }
                case Does.AddsL:
                    {
                        uint a = At(ref r, op.Rn), b = At(ref r, op.Rm) << op.Amount;
                        nz = a + b;
                        c = nz < a ? 1u : 0;
                        v = (a ^ nz) & (b ^ nz);
                        At(ref r, op.Rd) = nz;
                        break;
                    }
                case Does.MovLsr: At(ref r, op.Rd) = At(ref r, op.Rm) >> op.Amount; break;
                case Does.MovAsr: At(ref r, op.Rd) = (uint)((int)At(ref r, op.Rm) >> op.Amount); break;

                case Does.AddBase: At(ref r, op.Rd) = op.Imm + (At(ref r, op.Rm) << op.Amount); break;

                case Does.Data:
                    {
                        uint b;
                        bool carry = c != 0;
                        int form = op.Extra >> 5;
                        if (form == 0)
                        {
                            b = op.Imm;
                            if (op.Amount != 0) carry = (int)b < 0;
                        }
                        else (b, carry) = ShiftC(At(ref r, op.Rm), (int)op.Imm, form == 1 ? op.Amount : (int)(At(ref r, op.Amount) & 0xFF), carry);
                        uint a = At(ref r, op.Rn), result;
                        bool overflow = (int)v < 0, writes = true;
                        switch (op.Extra & 15)
                        {
                            case OpAnd: result = a & b; break;
                            case OpEor: result = a ^ b; break;
                            case OpSub: (result, carry, overflow) = AddWithCarry(a, ~b, true); break;
                            case OpRsb: (result, carry, overflow) = AddWithCarry(~a, b, true); break;
                            case OpAdd: (result, carry, overflow) = AddWithCarry(a, b, false); break;
                            case OpAdc: (result, carry, overflow) = AddWithCarry(a, b, c != 0); break;
                            case OpSbc: (result, carry, overflow) = AddWithCarry(a, ~b, c != 0); break;
                            case OpRsc: (result, carry, overflow) = AddWithCarry(~a, b, c != 0); break;
                            case OpTst: result = a & b; writes = false; break;
                            case OpTeq: result = a ^ b; writes = false; break;
                            case OpCmp: (result, carry, overflow) = AddWithCarry(a, ~b, true); writes = false; break;
                            case OpCmn: (result, carry, overflow) = AddWithCarry(a, b, false); writes = false; break;
                            case OpOrr: result = a | b; break;
                            case OpMov: result = b; break;
                            case OpBic: result = a & ~b; break;
                            default: result = ~b; break; // MVN
                        }
                        if (writes) At(ref r, op.Rd) = result;
                        if ((op.Extra & 16) != 0)
                        {
                            nz = result;
                            c = carry ? 1u : 0;
                            v = overflow ? 0x80000000 : 0;
                        }
                        break;
                    }

                // MUL, MLA: Rd in Rd, Ra in Rn, the factors in Rm and Amount; the long ones: RdLo in Rd, RdHi in Rn
                case Does.Mul: At(ref r, op.Rd) = At(ref r, op.Rm) * At(ref r, op.Amount); break;
                case Does.Mla: At(ref r, op.Rd) = At(ref r, op.Rm) * At(ref r, op.Amount) + At(ref r, op.Rn); break;
                case Does.MulLong:
                    {
                        uint a = At(ref r, op.Rm), b = At(ref r, op.Amount);
                        ulong product = (op.Extra & 2) != 0 ? (ulong)((long)(int)a * (int)b) : (ulong)a * b;
                        if ((op.Extra & 1) != 0) product += Unsigned64(At(ref r, op.Rd), At(ref r, op.Rn));
                        At(ref r, op.Rd) = (uint)product;
                        At(ref r, op.Rn) = (uint)(product >> 32);
                        break;
                    }

                case Does.LdrLiteral:
                    {
                        ref byte m = ref Bytes(ref pages, op.Imm, Word);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = Unsafe.ReadUnaligned<uint>(ref m);
                        break;
                    }
                case Does.LdrI:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + op.Imm, Word);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = Unsafe.ReadUnaligned<uint>(ref m);
                        break;
                    }
                case Does.StrI:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + op.Imm, Word);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        Unsafe.WriteUnaligned(ref m, At(ref r, op.Rd));
                        break;
                    }
                case Does.LdrbI:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + op.Imm, One);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = m;
                        break;
                    }
                case Does.StrbI:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + op.Imm, One);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        m = (byte)At(ref r, op.Rd);
                        break;
                    }
                case Does.LdrhI:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + op.Imm, Half);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = Unsafe.ReadUnaligned<ushort>(ref m);
                        break;
                    }
                case Does.StrhI:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + op.Imm, Half);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        Unsafe.WriteUnaligned(ref m, (ushort)At(ref r, op.Rd));
                        break;
                    }
                case Does.LdrsbI:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + op.Imm, One);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = (uint)(sbyte)m;
                        break;
                    }
                case Does.LdrshI:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + op.Imm, Half);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = (uint)Unsafe.ReadUnaligned<short>(ref m);
                        break;
                    }

                case Does.LdrL:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + (At(ref r, op.Rm) << op.Amount), Word);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = Unsafe.ReadUnaligned<uint>(ref m);
                        break;
                    }
                case Does.StrL:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + (At(ref r, op.Rm) << op.Amount), Word);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        Unsafe.WriteUnaligned(ref m, At(ref r, op.Rd));
                        break;
                    }
                case Does.LdrbL:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + (At(ref r, op.Rm) << op.Amount), One);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = m;
                        break;
                    }
                case Does.StrbL:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + (At(ref r, op.Rm) << op.Amount), One);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        m = (byte)At(ref r, op.Rd);
                        break;
                    }
                case Does.LdrhL:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + At(ref r, op.Rm), Half);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = Unsafe.ReadUnaligned<ushort>(ref m);
                        break;
                    }
                case Does.StrhL:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + At(ref r, op.Rm), Half);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        Unsafe.WriteUnaligned(ref m, (ushort)At(ref r, op.Rd));
                        break;
                    }
                case Does.LdrsbL:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + At(ref r, op.Rm), One);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = (uint)(sbyte)m;
                        break;
                    }
                case Does.LdrshL:
                    {
                        ref byte m = ref Bytes(ref pages, At(ref r, op.Rn) + At(ref r, op.Rm), Half);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rd) = (uint)Unsafe.ReadUnaligned<short>(ref m);
                        break;
                    }

                // written back: at the new base before the access (Extra 1) or at the old one (0)
                case Does.LdrW:
                    {
                        uint from = At(ref r, op.Rn), to = from + op.Imm;
                        ref byte m = ref Bytes(ref pages, op.Extra != 0 ? to : from, Word);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rn) = to;
                        At(ref r, op.Rd) = Unsafe.ReadUnaligned<uint>(ref m);
                        break;
                    }
                case Does.StrW:
                    {
                        uint from = At(ref r, op.Rn), to = from + op.Imm;
                        ref byte m = ref Bytes(ref pages, op.Extra != 0 ? to : from, Word);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        Unsafe.WriteUnaligned(ref m, At(ref r, op.Rd));
                        At(ref r, op.Rn) = to;
                        break;
                    }
                case Does.LdrbW:
                    {
                        uint from = At(ref r, op.Rn), to = from + op.Imm;
                        ref byte m = ref Bytes(ref pages, op.Extra != 0 ? to : from, One);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rn) = to;
                        At(ref r, op.Rd) = m;
                        break;
                    }
                case Does.StrbW:
                    {
                        uint from = At(ref r, op.Rn), to = from + op.Imm;
                        ref byte m = ref Bytes(ref pages, op.Extra != 0 ? to : from, One);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        m = (byte)At(ref r, op.Rd);
                        At(ref r, op.Rn) = to;
                        break;
                    }
                case Does.LdrhW:
                    {
                        uint from = At(ref r, op.Rn), to = from + op.Imm;
                        ref byte m = ref Bytes(ref pages, op.Extra != 0 ? to : from, Half);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        At(ref r, op.Rn) = to;
                        At(ref r, op.Rd) = Unsafe.ReadUnaligned<ushort>(ref m);
                        break;
                    }
                case Does.StrhW:
                    {
                        uint from = At(ref r, op.Rn), to = from + op.Imm;
                        ref byte m = ref Bytes(ref pages, op.Extra != 0 ? to : from, Half);
                        if (Unsafe.IsNullRef(ref m)) goto step;
                        Unsafe.WriteUnaligned(ref m, (ushort)At(ref r, op.Rd));
                        At(ref r, op.Rn) = to;
                        break;
                    }

                // the list in Imm, the first address from the base in Rm (signed), the base's change in Amount (signed,
                // 0 for none), the bytes in Extra
                case Does.Ldm:
                    {
                        uint from = At(ref r, op.Rn), start = from + (uint)(sbyte)op.Rm, list = op.Imm;
                        ref byte m = ref Bytes(ref pages, start, ArmMemory.PageSize - (uint)op.Extra);
                        if ((start & 3) != 0 || Unsafe.IsNullRef(ref m)) goto step;
                        uint target = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref m, (nuint)op.Extra - 4));
                        if (list >> Pc != 0 && (target & 3) != 0) goto step;
                        // the base written back is not in the list (Decode)
                        At(ref r, op.Rn) = from + (uint)(sbyte)op.Amount;
                        do
                        {
                            Unsafe.Add(ref r, (nuint)(uint)System.Numerics.BitOperations.TrailingZeroCount(list)) = Unsafe.ReadUnaligned<uint>(ref m);
                            m = ref Unsafe.Add(ref m, 4);
                            list &= list - 1;
                        }
                        while (list != 0);
                        if (op.Imm >> Pc == 0) break;
                        pc = target;
                        continue;
                    }
                case Does.Stm:
                    {
                        uint from = At(ref r, op.Rn), start = from + (uint)(sbyte)op.Rm, list = op.Imm;
                        ref byte m = ref Bytes(ref pages, start, ArmMemory.PageSize - (uint)op.Extra);
                        if ((start & 3) != 0 || Unsafe.IsNullRef(ref m)) goto step;
                        do
                        {
                            Unsafe.WriteUnaligned(ref m, Unsafe.Add(ref r, (nuint)(uint)System.Numerics.BitOperations.TrailingZeroCount(list)));
                            m = ref Unsafe.Add(ref m, 4);
                            list &= list - 1;
                        }
                        while (list != 0);
                        At(ref r, op.Rn) = from + (uint)(sbyte)op.Amount;
                        break;
                    }

                default: goto step;
            }
            pc += 4;
            continue;

        step:
            // this instruction by Step, which counts it itself
            R[Pc] = pc;
            Instructions = count - 1;
            N = (int)nz < 0;
            Z = nz == 0;
            C = c != 0;
            V = (int)v < 0;
            Step();
            if (Thumb || (N && Z)) return;
            pc = R[Pc];
            count = Instructions;
            nz = Z ? 0 : N ? 0x80000000 : 1;
            c = C ? 1u : 0;
            v = V ? 0x80000000 : 0;
            goto page;
        }
    }

    /// <summary>Decodes the word at <paramref name="pc"/>: what is not named here is <see cref="Does.Stepped"/>.</summary>
    void Decode(ref Op op, uint w, uint pc)
    {
        op = new Op { Word = w, Does = Does.Stepped, Passes = Always };
        uint cond = w >> 28;
        if (cond == 0xF) return;
        if (Routines is { } routines && (pc - RoutinesBase & 3) == 0 && pc - RoutinesBase >> 2 < (uint)routines.Length && routines[pc - RoutinesBase >> 2] is not null) return;
        var made = new Op { Word = w, Passes = ConditionMasks[cond] };
        made.Does = (w >> 25 & 7) switch
        {
            0 when (w & 0x90) == 0x90 => (w & 0x60) != 0 ? DecodeExtra(ref made, w) : DecodeMultiply(ref made, w),
            0 when (w & 0x0F900000) == 0x01000000 => DecodeBranchExchange(ref made, w),
            0 => DecodeRegister(ref made, w, pc),
            1 => DecodeImmediate(ref made, w, pc),
            2 => DecodeLoadStore(ref made, w, pc, false),
            3 => (w & 0x10) != 0 ? Does.Stepped : DecodeLoadStore(ref made, w, pc, true),
            4 => DecodeBlock(ref made, w),
            5 => DecodeBranch(ref made, w, pc),
            _ => Does.Stepped,
        };
        if (made.Does != Does.Stepped) op = made;
    }

    static Does DecodeBranch(ref Op op, uint w, uint pc)
    {
        op.Imm = pc + 8 + (uint)((int)(w << 8) >> 6);
        return (w & 0x01000000) != 0 ? Does.BranchLink : Does.Branch;
    }

    static Does DecodeBranchExchange(ref Op op, uint w)
    {
        op.Rm = (byte)(w & 0xF);
        if (op.Rm == Pc) return Does.Stepped;
        return (w & 0x0FFFFFF0) switch { 0x012FFF10 => Does.Bx, 0x012FFF30 => Does.BlxRegister, _ => Does.Stepped };
    }

    static Does DecodeMultiply(ref Op op, uint w)
    {
        byte high = (byte)(w >> 16 & 0xF), low = (byte)(w >> 12 & 0xF), rs = (byte)(w >> 8 & 0xF), rm = (byte)(w & 0xF);
        int what = (int)(w >> 21 & 0xF);
        if ((w & 0x0F100000) != 0 || rs == Pc || rm == Pc || high == Pc) return Does.Stepped;
        (op.Rm, op.Amount) = (rm, rs);
        if (what == 0)
        {
            op.Rd = high;
            return Does.Mul;
        }
        if (low == Pc) return Does.Stepped;
        if (what == 1)
        {
            (op.Rd, op.Rn) = (high, low);
            return Does.Mla;
        }
        if (what is < 4 or > 7 || low == high) return Does.Stepped;
        (op.Rd, op.Rn, op.Extra) = (low, high, (byte)(what & 3));
        return Does.MulLong;
    }

    static Does DecodeRegister(ref Op op, uint w, uint pc)
    {
        int what = (int)(w >> 21 & 0xF);
        bool s = (w & 0x100000) != 0, test = what is >= OpTst and <= OpCmn, alone = what is OpMov or OpMvn;
        byte rn = (byte)(w >> 16 & 0xF), rd = (byte)(w >> 12 & 0xF), rm = (byte)(w & 0xF);
        (op.Rd, op.Rn, op.Rm) = (rd, rn, rm);
        if ((w & 0x10) != 0)
        {
            byte rs = (byte)(w >> 8 & 0xF);
            if (rd == Pc || rn == Pc || rm == Pc || rs == Pc) return Does.Stepped;
            (op.Amount, op.Imm, op.Extra) = (rs, w >> 5 & 3, (byte)(what | (s ? 16 : 0) | 2 << 5));
            return Does.Data;
        }
        var (type, amount) = DecodeImmShift((int)(w >> 5 & 3), (int)(w >> 7 & 0x1F));
        op.Amount = (byte)amount;
        if (rm == Pc)
        {
            // mov rd, pc: the address + 8
            if (what != OpMov || s || rd == Pc || type != Lsl || amount != 0) return Does.Stepped;
            op.Imm = pc + 8;
            return Does.MovI;
        }
        if (rd == Pc && !test)
        {
            if (s || type != Lsl) return Does.Stepped;
            if (what == OpMov && amount == 0) return Does.Bx; // mov pc, rm: interworking, as BX
            if (what != OpAdd || rn != Pc) return Does.Stepped;
            op.Imm = pc + 8; // add pc, pc, rm, lsl #n: a jump into a table of branches
            return Does.AddPc;
        }
        if (rn == Pc && !alone)
        {
            if (what != OpAdd || s || type != Lsl) return Does.Stepped;
            op.Imm = pc + 8;
            return Does.AddBase;
        }
        if (type == Lsl)
        {
            var does = (what, s) switch
            {
                (OpAnd, false) => Does.AndL,
                (OpEor, false) => Does.EorL,
                (OpSub, false) => Does.SubL,
                (OpRsb, false) => Does.RsbL,
                (OpAdd, false) => Does.AddL,
                (OpOrr, false) => Does.OrrL,
                (OpMov, false) => Does.MovL,
                (OpBic, false) => Does.BicL,
                (OpMvn, false) => Does.MvnL,
                (OpCmp, true) => Does.CmpL,
                (OpCmn, true) => Does.CmnL,
                (OpTst, true) => Does.TstL,
                (OpSub, true) => Does.SubsL,
                (OpAdd, true) => Does.AddsL,
                _ => Does.Data,
            };
            if (does != Does.Data) return does;
        }
        if (what == OpMov && !s && amount < 32 && type is (Lsr or Asr)) return type == Lsr ? Does.MovLsr : Does.MovAsr;
        (op.Imm, op.Extra) = ((uint)type, (byte)(what | (s ? 16 : 0) | 1 << 5));
        return Does.Data;
    }

    static Does DecodeImmediate(ref Op op, uint w, uint pc)
    {
        int what = (int)(w >> 21 & 0xF);
        bool s = (w & 0x100000) != 0, test = what is >= OpTst and <= OpCmn, alone = what is OpMov or OpMvn;
        byte rn = (byte)(w >> 16 & 0xF), rd = (byte)(w >> 12 & 0xF);
        if ((!s && test) || (rd == Pc && !test)) return Does.Stepped; // MOVW, MOVT, hints; a jump
        op.Imm = ArmExpandImmC((int)(w & 0xFFF), false).Value;
        op.Amount = (byte)((w & 0xF00) != 0 ? 1 : 0); // whether the carry is the value's bit 31
        (op.Rd, op.Rn) = (rd, rn);
        if (rn == Pc && !alone)
        {
            // adr: the address + 8, and more or less
            if (s || what is not (OpAdd or OpSub)) return Does.Stepped;
            op.Imm = what == OpAdd ? pc + 8 + op.Imm : pc + 8 - op.Imm;
            return Does.MovI;
        }
        var does = (what, s) switch
        {
            (OpAnd, false) => Does.AndI,
            (OpEor, false) => Does.EorI,
            (OpSub, false) => Does.SubI,
            (OpRsb, false) => Does.RsbI,
            (OpAdd, false) => Does.AddI,
            (OpOrr, false) => Does.OrrI,
            (OpMov, false) => Does.MovI,
            (OpBic, false) => Does.BicI,
            (OpMvn, false) => Does.MvnI,
            (OpCmp, true) => Does.CmpI,
            (OpCmn, true) => Does.CmnI,
            (OpTst, true) => Does.TstI,
            (OpSub, true) => Does.SubsI,
            (OpAdd, true) => Does.AddsI,
            _ => Does.Data,
        };
        if (does == Does.Data) op.Extra = (byte)(what | (s ? 16 : 0));
        return does;
    }

    static Does DecodeLoadStore(ref Op op, uint w, uint pc, bool register)
    {
        bool p = (w & 0x01000000) != 0, u = (w & 0x00800000) != 0, narrow = (w & 0x00400000) != 0;
        bool wb = (w & 0x00200000) != 0, load = (w & 0x00100000) != 0;
        byte rn = (byte)(w >> 16 & 0xF), rt = (byte)(w >> 12 & 0xF);
        (op.Rd, op.Rn) = (rt, rn);
        if (register)
        {
            byte rm = (byte)(w & 0xF);
            // an index shifted left, added, no write-back
            if (!p || wb || !u || rn == Pc || rt == Pc || rm == Pc || (w >> 5 & 3) != 0) return Does.Stepped;
            (op.Rm, op.Amount) = (rm, (byte)(w >> 7 & 0x1F));
            return (narrow, load) switch { (false, true) => Does.LdrL, (false, false) => Does.StrL, (true, true) => Does.LdrbL, _ => Does.StrbL };
        }
        op.Imm = u ? w & 0xFFF : 0u - (w & 0xFFF);
        if (rn == Pc)
        {
            if (!p || wb || !load || narrow || rt == Pc) return Does.Stepped;
            op.Imm += pc + 8;
            return Does.LdrLiteral;
        }
        if (p && !wb)
        {
            if (rt == Pc) return load && !narrow ? Does.LoadPc : Does.Stepped;
            return (narrow, load) switch { (false, true) => Does.LdrI, (false, false) => Does.StrI, (true, true) => Does.LdrbI, _ => Does.StrbI };
        }
        if ((!p && wb) || rt == Pc || (load && rt == rn)) return Does.Stepped;
        op.Extra = (byte)(p ? 1 : 0);
        return (narrow, load) switch { (false, true) => Does.LdrW, (false, false) => Does.StrW, (true, true) => Does.LdrbW, _ => Does.StrbW };
    }

    static Does DecodeExtra(ref Op op, uint w)
    {
        bool p = (w & 0x01000000) != 0, u = (w & 0x00800000) != 0, immediate = (w & 0x00400000) != 0;
        bool wb = (w & 0x00200000) != 0, load = (w & 0x00100000) != 0;
        byte rn = (byte)(w >> 16 & 0xF), rt = (byte)(w >> 12 & 0xF), rm = (byte)(w & 0xF);
        uint kind = w >> 5 & 3;
        (op.Rd, op.Rn, op.Rm) = (rt, rn, rm);
        // LDRD and STRD (no L bit, kind 2 or 3) are stepped
        if (rn == Pc || rt == Pc || (kind != 1 && !load)) return Does.Stepped;
        if (!immediate)
        {
            if (!p || wb || !u || rm == Pc) return Does.Stepped;
            return kind switch { 1 => load ? Does.LdrhL : Does.StrhL, 2 => Does.LdrsbL, _ => Does.LdrshL };
        }
        uint offset = w >> 4 & 0xF0 | w & 0xF;
        op.Imm = u ? offset : 0u - offset;
        if (p && !wb) return kind switch { 1 => load ? Does.LdrhI : Does.StrhI, 2 => Does.LdrsbI, _ => Does.LdrshI };
        if ((!p && wb) || kind != 1 || (load && rt == rn)) return Does.Stepped;
        op.Extra = (byte)(p ? 1 : 0);
        return load ? Does.LdrhW : Does.StrhW;
    }

    static Does DecodeBlock(ref Op op, uint w)
    {
        bool p = (w & 0x01000000) != 0, u = (w & 0x00800000) != 0, wb = (w & 0x00200000) != 0, load = (w & 0x00100000) != 0;
        byte rn = (byte)(w >> 16 & 0xF);
        uint list = w & 0xFFFF;
        bool baseInList = (list >> rn & 1) != 0;
        // the forms Multiple halts at, and the user registers'
        if ((w & 0x00400000) != 0 || rn == Pc || list == 0 || (!load && list >> Pc != 0)) return Does.Stepped;
        if (wb && baseInList && (load || (list & ((1u << rn) - 1)) != 0)) return Does.Stepped;
        int bytes = 4 * Count((int)list);
        (op.Rn, op.Imm, op.Extra) = (rn, list, (byte)bytes);
        op.Rm = (byte)(sbyte)((p, u) switch { (false, true) => 0, (true, true) => 4, (false, false) => 4 - bytes, _ => -bytes });
        op.Amount = (byte)(sbyte)(!wb ? 0 : u ? bytes : -bytes);
        return load ? Does.Ldm : Does.Stm;
    }
}
