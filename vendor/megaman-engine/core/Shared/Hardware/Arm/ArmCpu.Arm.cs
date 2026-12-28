namespace Core.Armv7;

/// <summary>
/// The ARM (A32) instruction set (ARM ARM chapter A5, the encodings of A8), first for the code of Mega Man X for iPhone
/// that is not Thumb (its symbol stubs, <c>ldr pc, [pc, #off]</c>, and <c>start</c>), and anything a stand-in or a test
/// hands it: conditional execution, data processing (immediate, shifted register, register-shifted register), MOVW/MOVT,
/// the multiplies (MUL, MLA, MLS, UMULL, UMLAL, SMULL, SMLAL), LDR/STR of every width with their addressing forms,
/// LDRD/STRD, LDM/STM (all four modes), B/BL/BLX/BX, CLZ and the extends/REV of the media space. The rest halts.
/// </summary>
public sealed partial class ArmCpu
{
    void StepArm()
    {
        if ((_cia & 3) != 0) throw new ArmHalt($"ARM fetch at unaligned 0x{_cia:x8}");
        _word = Mem.Read32(_cia);
        _next = _cia + 4;
        uint w = _word;
        int cond = (int)(w >> 28);
        if (cond == 0xF)
        {
            Unconditional(w);
            return;
        }
        if (!Passed(cond)) return;
        switch ((w >> 25) & 7)
        {
            case 0: DataProcessingAndMisc(w); return;
            case 1: DataProcessingImmediate(w); return;
            case 2: LoadStoreWord(w, false); return;
            case 3:
                if ((w & 0x10) != 0) { Media(w); return; }
                LoadStoreWord(w, true);
                return;
            case 4: BlockTransfer(w); return;
            case 5:
                {
                    // B, BL: imm24 sign-extended, × 4, from PC (+ 8)
                    int offset = (int)(w << 8) >> 6;
                    if ((w & 0x01000000) != 0) R[Lr] = _next;
                    BranchTo(Reg(Pc) + (uint)offset);
                    return;
                }
            default: throw Halt("coprocessor or SVC instruction (not implemented)");
        }
    }

    /// <summary>A5.7: the unconditional space — BLX (immediate) and the PLD hints.</summary>
    void Unconditional(uint w)
    {
        if ((w & 0x0E000000) == 0x0A000000)
        {
            int offset = ((int)(w << 8) >> 6) | (int)((w >> 23) & 2);
            R[Lr] = _next;
            BxTo((Reg(Pc) + (uint)offset) | 1);
            return;
        }
        if ((w & 0x0D70F000) == 0x0550F000) return; // PLD (immediate, register)
        throw Halt("unconditional instruction not implemented");
    }

    /// <summary>A5.2: data processing (register, register-shifted register), the multiplies, the extra loads/stores and the miscellaneous (BX, BLX, CLZ).</summary>
    void DataProcessingAndMisc(uint w)
    {
        if ((w & 0x0F0000F0) == 0x00000090) { Multiply(w); return; }
        if ((w & 0x0E000090) == 0x00000090 && (w & 0x60) != 0) { ExtraLoadStore(w); return; }
        if ((w & 0x0F900000) == 0x01000000)
        {
            if ((w & 0x0FFFFFF0) == 0x012FFF10) { BxTo(R[(int)(w & 0xF)]); return; } // BX
            if ((w & 0x0FFFFFF0) == 0x012FFF30)
            {
                uint target = R[(int)(w & 0xF)];
                if ((w & 0xF) == Pc) throw Halt("BLX PC");
                R[Lr] = _next;
                BxTo(target);
                return;
            }
            if ((w & 0x0FFF0FF0) == 0x016F0F10)
            {
                SetReg((int)((w >> 12) & 0xF), (uint)System.Numerics.BitOperations.LeadingZeroCount(R[(int)(w & 0xF)]));
                return;
            }
            throw Halt("miscellaneous instruction not implemented (MRS, MSR, saturating, halfword multiplies…)");
        }
        int op = (int)((w >> 21) & 0xF);
        bool s = (w & 0x100000) != 0;
        int rn = (int)((w >> 16) & 0xF), rd = (int)((w >> 12) & 0xF), rm = (int)(w & 0xF);
        uint shifted;
        bool carry;
        if ((w & 0x10) == 0)
        {
            var (type, amount) = DecodeImmShift((int)((w >> 5) & 3), (int)((w >> 7) & 0x1F));
            (shifted, carry) = ShiftC(Reg(rm), type, amount, C);
        }
        else
        {
            // register-shifted register: no operand may be PC
            int rs = (int)((w >> 8) & 0xF);
            if (rd == Pc || rn == Pc || rm == Pc || rs == Pc) throw Halt("register-shifted register with PC");
            (shifted, carry) = ShiftC(R[rm], (int)((w >> 5) & 3), (int)(R[rs] & 0xFF), C);
        }
        uint first = (op is OpMov or OpMvn) ? 0u : Reg(rn);
        DataProcessing(op, rd, first, shifted, carry, s);
    }

    /// <summary>A5.2.3: data processing (immediate) with ARMExpandImm_C, and MOVW/MOVT; NOP is the one hint.</summary>
    void DataProcessingImmediate(uint w)
    {
        int op = (int)((w >> 21) & 0xF);
        bool s = (w & 0x100000) != 0;
        int rn = (int)((w >> 16) & 0xF), rd = (int)((w >> 12) & 0xF);
        if (!s && op is >= 8 and <= 11)
        {
            uint imm16 = (w >> 4) & 0xF000 | w & 0xFFF;
            switch (op)
            {
                case 8: SetReg(rd, imm16); return; // MOVW
                case 10: SetReg(rd, (R[rd] & 0xFFFF) | imm16 << 16); return; // MOVT
                default:
                    if (w == 0xE320F000) return; // NOP
                    throw Halt("MSR (immediate) or a hint (not implemented)");
            }
        }
        var (imm, carry) = ArmExpandImmC((int)(w & 0xFFF), C);
        uint a = (op is OpMov or OpMvn) ? 0u : (rn == Pc ? AlignedPc : R[rn]);
        DataProcessing(op, rd, a, imm, carry, s);
    }

    /// <summary>ARMExpandImm_C (A5.2.4): an 8-bit value rotated right by twice the 4-bit rotation.</summary>
    public static (uint Value, bool Carry) ArmExpandImmC(int imm12, bool carryIn)
    {
        uint imm8 = (uint)(imm12 & 0xFF);
        int rotation = 2 * ((imm12 >> 8) & 0xF);
        if (rotation == 0) return (imm8, carryIn);
        uint value = imm8 >> rotation | imm8 << (32 - rotation);
        return (value, (value & 0x80000000) != 0);
    }

    /// <summary>A5.2.5: MUL, MLA, MLS, UMULL, UMLAL, SMULL, SMLAL (S sets N and Z); UMAAL halts.</summary>
    void Multiply(uint w)
    {
        int op = (int)((w >> 21) & 0xF);
        bool s = (w & 0x100000) != 0;
        int rdHi = (int)((w >> 16) & 0xF), rdLo = (int)((w >> 12) & 0xF), rs = (int)((w >> 8) & 0xF), rm = (int)(w & 0xF);
        uint a = R[rm], b = R[rs];
        switch (op)
        {
            case 0:
            case 1:
                {
                    // MUL, MLA: Rd is bits 19:16, Ra bits 15:12
                    uint r = a * b + (op == 1 ? R[rdLo] : 0);
                    SetReg(rdHi, r);
                    if (s) SetNz(r);
                    return;
                }
            case 3:
                if (s) break;
                SetReg(rdHi, R[rdLo] - a * b); // MLS
                return;
            case 4:
            case 5:
            case 6:
            case 7:
                {
                    if (rdLo == rdHi) throw Halt("long multiply with RdLo = RdHi (UNPREDICTABLE)");
                    bool signedMultiply = (op & 2) != 0, accumulate = (op & 1) != 0;
                    ulong product = signedMultiply ? (ulong)((long)(int)a * (int)b) : (ulong)a * b;
                    if (accumulate) product += Unsigned64(R[rdLo], R[rdHi]);
                    SetReg(rdLo, (uint)product);
                    SetReg(rdHi, (uint)(product >> 32));
                    if (s)
                    {
                        N = (product >> 63) != 0;
                        Z = product == 0;
                    }
                    return;
                }
        }
        throw Halt("multiply encoding not implemented (UMAAL)");
    }

    /// <summary>A5.2.8: STRH/LDRH, LDRD/STRD, LDRSB, LDRSH (immediate and register offsets).</summary>
    void ExtraLoadStore(uint w)
    {
        bool p = (w & 0x01000000) != 0, u = (w & 0x00800000) != 0, immediate = (w & 0x00400000) != 0;
        bool wb = (w & 0x00200000) != 0, load = (w & 0x00100000) != 0;
        int rn = (int)((w >> 16) & 0xF), rt = (int)((w >> 12) & 0xF);
        int op2 = (int)((w >> 5) & 3);
        if (!p && wb) throw Halt("LDRHT/STRHT and the like (unprivileged: not implemented)");
        uint offset = immediate ? (w >> 4) & 0xF0 | w & 0xF : R[(int)(w & 0xF)];
        if (!immediate && (w & 0xF) == Pc) throw Halt("register offset of PC");
        uint baseValue = rn == Pc ? AlignedPc : R[rn];
        uint offsetAddress = u ? baseValue + offset : baseValue - offset;
        bool writeBack = !p || wb;
        if (op2 == 1)
        {
            Single(load, Size.Half, rt, rn, offsetAddress, p, writeBack);
            return;
        }
        if (load)
        {
            Single(true, op2 == 2 ? Size.SignedByte : Size.SignedHalf, rt, rn, offsetAddress, p, writeBack);
            return;
        }
        // op2 2: LDRD, 3: STRD (L clear), on an even Rt and Rt + 1
        if ((rt & 1) != 0) throw Halt("LDRD/STRD with an odd Rt (UNPREDICTABLE)");
        Dual(op2 == 2, rt, rt + 1, rn, offsetAddress, p, writeBack);
    }

    /// <summary>A5.3: LDR, STR, LDRB, STRB with an immediate or a shifted-register offset.</summary>
    void LoadStoreWord(uint w, bool register)
    {
        bool p = (w & 0x01000000) != 0, u = (w & 0x00800000) != 0, isByte = (w & 0x00400000) != 0;
        bool wb = (w & 0x00200000) != 0, load = (w & 0x00100000) != 0;
        int rn = (int)((w >> 16) & 0xF), rt = (int)((w >> 12) & 0xF);
        if (!p && wb) throw Halt("LDRT/STRT (unprivileged: not implemented)");
        uint offset;
        if (register)
        {
            int rm = (int)(w & 0xF);
            if (rm == Pc) throw Halt("register offset of PC");
            var (type, amount) = DecodeImmShift((int)((w >> 5) & 3), (int)((w >> 7) & 0x1F));
            offset = ShiftC(R[rm], type, amount, C).Result;
        }
        else offset = w & 0xFFF;
        uint baseValue = rn == Pc ? AlignedPc : R[rn];
        uint offsetAddress = u ? baseValue + offset : baseValue - offset;
        Single(load, isByte ? Size.Byte : Size.Word, rt, rn, offsetAddress, p, !p || wb);
    }

    /// <summary>A5.5 (the media space): the extends (with and without add), REV/REV16/REVSH/RBIT, UBFX/SBFX/BFI/BFC.</summary>
    void Media(uint w)
    {
        int rd = (int)((w >> 12) & 0xF), rn = (int)((w >> 16) & 0xF), rm = (int)(w & 0xF);
        int op1 = (int)((w >> 20) & 0x1F), op2 = (int)((w >> 5) & 7);
        if ((op1 & 0x18) == 0x08 && op2 == 3)
        {
            // SXTAB/SXTB 01010, SXTAH/SXTH 01011, UXTAB/UXTB 01110, UXTAH/UXTH 01111
            int kind = op1 & 7;
            if (kind is not (0b010 or 0b011 or 0b110 or 0b111)) throw Halt("SXTB16/UXTB16 (not implemented)");
            uint value = Extend(kind, Rotated(R[rm], (int)((w >> 10) & 3) * 8));
            SetReg(rd, rn == Pc ? value : R[rn] + value);
            return;
        }
        if ((w & 0x0FFF0FF0) == 0x06BF0F30) { SetReg(rd, System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(R[rm])); return; }
        if ((w & 0x0FFF0FF0) == 0x06BF0FB0) { SetReg(rd, Rev16(R[rm])); return; }
        if ((w & 0x0FFF0FF0) == 0x06FF0FB0) { SetReg(rd, RevSh(R[rm])); return; }
        if ((w & 0x0FFF0FF0) == 0x06FF0F30) { SetReg(rd, Rbit(R[rm])); return; }
        int lsb = (int)((w >> 7) & 0x1F), field = (int)((w >> 16) & 0x1F);
        if ((op1 & 0x1E) == 0x1A && (op2 & 3) == 2)
        {
            int width = field + 1;
            if (lsb + width > 32) throw Halt("SBFX past bit 31");
            SetReg(rd, (uint)((int)(R[rm] << (32 - lsb - width)) >> (32 - width)));
            return;
        }
        if ((op1 & 0x1E) == 0x1E && (op2 & 3) == 2)
        {
            int width = field + 1;
            if (lsb + width > 32) throw Halt("UBFX past bit 31");
            SetReg(rd, (R[rm] >> lsb) & BitMask(width));
            return;
        }
        if ((op1 & 0x1E) == 0x1C && (op2 & 3) == 0)
        {
            int msb = field;
            if (msb < lsb) throw Halt("BFI/BFC with msb below lsb");
            uint mask = BitMask(msb - lsb + 1) << lsb;
            uint source = rm == Pc ? 0 : R[rm] << lsb;
            SetReg(rd, (R[rd] & ~mask) | (source & mask));
            return;
        }
        throw Halt("media instruction not implemented");
    }

    /// <summary>A5.5 block data transfer: LDM/STM in the four modes (IA, IB, DA, DB) with write-back; the user-register forms halt.</summary>
    void BlockTransfer(uint w)
    {
        bool p = (w & 0x01000000) != 0, u = (w & 0x00800000) != 0, userRegisters = (w & 0x00400000) != 0;
        bool wb = (w & 0x00200000) != 0, load = (w & 0x00100000) != 0;
        int rn = (int)((w >> 16) & 0xF);
        int list = (int)(w & 0xFFFF);
        if (userRegisters) throw Halt("LDM/STM of the user registers (system: not implemented)");
        if (rn == Pc) throw Halt("LDM/STM based on PC");
        uint size = 4u * (uint)Count(list);
        uint baseValue = R[rn];
        uint start = (p, u) switch
        {
            (false, true) => baseValue,
            (true, true) => baseValue + 4,
            (false, false) => baseValue - size + 4,
            _ => baseValue - size,
        };
        Multiple(load, rn, list, start, wb, u ? baseValue + size : baseValue - size);
    }
}
