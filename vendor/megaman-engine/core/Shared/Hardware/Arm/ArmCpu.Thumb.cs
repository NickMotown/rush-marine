namespace Core.Armv7;

/// <summary>
/// The Thumb-2 instruction set (ARM ARM chapter A6, the encodings of A8): the 16-bit encodings (A6.2) and the 32-bit
/// ones (A6.3) a compiler emits for integer code — data processing (modified and plain immediates, shifted and
/// register-shifted registers), every load and store width with its addressing forms, LDRD/STRD, LDM/STM/PUSH/POP,
/// TBB/TBH, CBZ/CBNZ, IT, B/BL/BLX/BX, the multiplies (MUL, MLA, MLS, SMMUL/SMMLA, UMULL, SMULL, UMLAL, SMLAL), the
/// extends, REV/REV16/REVSH/RBIT/CLZ and the bit fields (UBFX, SBFX, BFI, BFC). The coprocessor space: ArmCpu.Vfp.cs.
/// </summary>
public sealed partial class ArmCpu
{
    bool _inIt;

    void StepThumb()
    {
        _hw1 = Mem.Read16(_cia);
        bool wide = IsWide(_hw1);
        _hw2 = wide ? Mem.Read16(_cia + 2) : (ushort)0;
        _next = _cia + (wide ? 4u : 2u);
        _inIt = (ItState & 0xF) != 0;
        if (!wide && (_hw1 & 0xFF00) == 0xBF00 && (_hw1 & 0xF) != 0)
        {
            It();
            return;
        }
        int cond = _inIt ? ItState >> 4 : 14;
        if (Passed(cond))
        {
            if (wide) Thumb32();
            else Thumb16();
        }
        if (_inIt) ItAdvance();
    }

    /// <summary>IT (A8.8.54): ITSTATE = firstcond:mask; not allowed inside another IT block.</summary>
    void It()
    {
        if (_inIt) throw Halt("IT inside an IT block");
        int firstCond = (_hw1 >> 4) & 0xF;
        if (firstCond == 0xF) throw Halt("IT with condition 1111");
        ItState = _hw1 & 0xFF;
    }

    /// <summary>ITAdvance (A2.5.2).</summary>
    void ItAdvance()
    {
        if ((ItState & 7) == 0) ItState = 0;
        else ItState = (ItState & 0xE0) | ((ItState << 1) & 0x1F);
    }

    /// <summary>The 16-bit encodings' "setflags = !InITBlock()".</summary>
    bool OutsideIt => !_inIt;

    // ---------------- 16-bit (A6.2) ----------------

    void Thumb16()
    {
        int h = _hw1;
        int op = h >> 10;
        if ((op & 0x30) == 0x00) { ShiftAddSubMoveCompare(h); return; }
        if (op == 0x10) { DataProcessing16(h); return; }
        if (op == 0x11) { SpecialAndBranchExchange(h); return; }
        if ((op & 0x3E) == 0x12)
        {
            // LDR (literal) T1
            Single(true, Size.Word, (h >> 8) & 7, Pc, AlignedPc + (uint)((h & 0xFF) << 2), true, false);
            return;
        }
        if ((op & 0x3C) == 0x14 || (op & 0x38) == 0x18 || (op & 0x38) == 0x20) { LoadStore16(h); return; }
        if ((op & 0x3E) == 0x28)
        {
            // ADR T1
            R[(h >> 8) & 7] = AlignedPc + (uint)((h & 0xFF) << 2);
            return;
        }
        if ((op & 0x3E) == 0x2A)
        {
            // ADD (SP plus immediate) T1
            R[(h >> 8) & 7] = R[Sp] + (uint)((h & 0xFF) << 2);
            return;
        }
        if ((op & 0x3C) == 0x2C) { Miscellaneous16(h); return; }
        if ((op & 0x3E) == 0x30)
        {
            // STM T1: always writes back
            int rn = (h >> 8) & 7, list = h & 0xFF;
            Multiple(false, rn, list, R[rn], true, R[rn] + 4u * (uint)Count(list));
            return;
        }
        if ((op & 0x3E) == 0x32)
        {
            // LDM T1: writes back unless the base is in the list
            int rn = (h >> 8) & 7, list = h & 0xFF;
            bool wb = (list & (1 << rn)) == 0;
            Multiple(true, rn, list, R[rn], wb, R[rn] + 4u * (uint)Count(list));
            return;
        }
        if ((op & 0x3C) == 0x34)
        {
            int cond = (h >> 8) & 0xF;
            if (cond == 0xE) throw Halt("UDF (a trap)");
            if (cond == 0xF) throw Halt($"SVC #{h & 0xFF}");
            if (_inIt) throw Halt("conditional branch inside an IT block");
            if (Passed(cond)) BranchTo(Reg(Pc) + (uint)((sbyte)(h & 0xFF) << 1));
            return;
        }
        if ((op & 0x3E) == 0x38)
        {
            // B T2
            int imm11 = h & 0x7FF;
            int offset = (imm11 << 21) >> 20; // sign-extended imm11:'0'
            BranchTo(Reg(Pc) + (uint)offset);
            return;
        }
        throw Halt("unknown 16-bit Thumb encoding");
    }

    /// <summary>A6.2.1: shift (immediate), add, subtract, move and compare.</summary>
    void ShiftAddSubMoveCompare(int h)
    {
        int opcode = (h >> 9) & 0x1F;
        int rd = h & 7, rn = (h >> 3) & 7;
        switch (opcode >> 2)
        {
            case 0:
            case 1:
            case 2:
                {
                    // LSL/LSR/ASR (immediate) T1; LSL #0 is MOVS Rd, Rm (MOV register T2)
                    var (type, amount) = DecodeImmShift(opcode >> 2, (h >> 6) & 0x1F);
                    var (r, c) = ShiftC(R[rn], type, amount, C);
                    DataProcessing(OpMov, rd, 0, r, c, OutsideIt);
                    return;
                }
            case 3:
                {
                    uint b = (opcode & 2) != 0 ? (uint)((h >> 6) & 7) : R[(h >> 6) & 7];
                    DataProcessing((opcode & 1) != 0 ? OpSub : OpAdd, rd, R[rn], b, C, OutsideIt);
                    return;
                }
        }
        int rdn = (h >> 8) & 7;
        uint imm8 = (uint)(h & 0xFF);
        switch (opcode >> 2)
        {
            case 4: DataProcessing(OpMov, rdn, 0, imm8, C, OutsideIt); return;
            case 5: DataProcessing(OpCmp, rdn, R[rdn], imm8, C, true); return;
            case 6: DataProcessing(OpAdd, rdn, R[rdn], imm8, C, OutsideIt); return;
            default: DataProcessing(OpSub, rdn, R[rdn], imm8, C, OutsideIt); return;
        }
    }

    /// <summary>A6.2.2: data processing on two low registers.</summary>
    void DataProcessing16(int h)
    {
        int opcode = (h >> 6) & 0xF;
        int rdn = h & 7, rm = (h >> 3) & 7;
        uint a = R[rdn], b = R[rm];
        switch (opcode)
        {
            case 0x0: DataProcessing(OpAnd, rdn, a, b, C, OutsideIt); return;
            case 0x1: DataProcessing(OpEor, rdn, a, b, C, OutsideIt); return;
            case 0x2: ShiftByRegister(Lsl, rdn, a, b, OutsideIt); return;
            case 0x3: ShiftByRegister(Lsr, rdn, a, b, OutsideIt); return;
            case 0x4: ShiftByRegister(Asr, rdn, a, b, OutsideIt); return;
            case 0x5: DataProcessing(OpAdc, rdn, a, b, C, OutsideIt); return;
            case 0x6: DataProcessing(OpSbc, rdn, a, b, C, OutsideIt); return;
            case 0x7: ShiftByRegister(Ror, rdn, a, b, OutsideIt); return;
            case 0x8: DataProcessing(OpTst, rdn, a, b, C, true); return;
            case 0x9: DataProcessing(OpRsb, rdn, b, 0, C, OutsideIt); return; // RSB Rd, Rn, #0 (Rn is the bits 5:3)
            case 0xA: DataProcessing(OpCmp, rdn, a, b, C, true); return;
            case 0xB: DataProcessing(OpCmn, rdn, a, b, C, true); return;
            case 0xC: DataProcessing(OpOrr, rdn, a, b, C, OutsideIt); return;
            case 0xD:
                {
                    // MUL T1: Rdm = Rn * Rdm; N and Z only
                    uint r = a * b;
                    R[rdn] = r;
                    if (OutsideIt) SetNz(r);
                    return;
                }
            case 0xE: DataProcessing(OpBic, rdn, a, b, C, OutsideIt); return;
            default: DataProcessing(OpMvn, rdn, 0, b, C, OutsideIt); return;
        }
    }

    /// <summary>A shift by the bottom byte of a register (LSL/LSR/ASR/ROR register).</summary>
    void ShiftByRegister(int type, int rd, uint value, uint amountRegister, bool setFlags)
    {
        var (r, c) = ShiftC(value, type, (int)(amountRegister & 0xFF), C);
        DataProcessing(OpMov, rd, 0, r, c, setFlags);
    }

    /// <summary>A6.2.3: ADD, CMP and MOV on any registers; BX and BLX (register).</summary>
    void SpecialAndBranchExchange(int h)
    {
        int opcode = (h >> 6) & 0xF;
        int rdn = ((h >> 4) & 8) | (h & 7), rm = (h >> 3) & 0xF;
        switch (opcode >> 2)
        {
            case 0:
                {
                    uint r = Reg(rdn) + Reg(rm);
                    if (rdn == Pc) AluWritePc(r);
                    else R[rdn] = r;
                    return;
                }
            case 1: DataProcessing(OpCmp, rdn, Reg(rdn), Reg(rm), C, true); return;
            case 2:
                {
                    uint r = Reg(rm);
                    if (rdn == Pc) AluWritePc(r);
                    else R[rdn] = r;
                    return;
                }
            default:
                {
                    uint target = Reg(rm);
                    if ((h & 0x80) != 0)
                    {
                        if (rm == Pc) throw Halt("BLX PC");
                        R[Lr] = (_next) | 1;
                    }
                    BxTo(target);
                    return;
                }
        }
    }

    /// <summary>A6.2.4: load/store single data item.</summary>
    void LoadStore16(int h)
    {
        int opA = h >> 12, opB = (h >> 9) & 7;
        int rt = h & 7, rn = (h >> 3) & 7;
        if (opA == 0x5)
        {
            uint address = R[rn] + R[(h >> 6) & 7];
            switch (opB)
            {
                case 0: Single(false, Size.Word, rt, rn, address, true, false); return;
                case 1: Single(false, Size.Half, rt, rn, address, true, false); return;
                case 2: Single(false, Size.Byte, rt, rn, address, true, false); return;
                case 3: Single(true, Size.SignedByte, rt, rn, address, true, false); return;
                case 4: Single(true, Size.Word, rt, rn, address, true, false); return;
                case 5: Single(true, Size.Half, rt, rn, address, true, false); return;
                case 6: Single(true, Size.Byte, rt, rn, address, true, false); return;
                default: Single(true, Size.SignedHalf, rt, rn, address, true, false); return;
            }
        }
        uint imm5 = (uint)((h >> 6) & 0x1F);
        bool load = (h & 0x800) != 0;
        switch (opA)
        {
            case 0x6: Single(load, Size.Word, rt, rn, R[rn] + (imm5 << 2), true, false); return;
            case 0x7: Single(load, Size.Byte, rt, rn, R[rn] + imm5, true, false); return;
            case 0x8: Single(load, Size.Half, rt, rn, R[rn] + (imm5 << 1), true, false); return;
            default:
                {
                    // STR/LDR (SP plus immediate) T2
                    int rtSp = (h >> 8) & 7;
                    Single(load, Size.Word, rtSp, Sp, R[Sp] + (uint)((h & 0xFF) << 2), true, false);
                    return;
                }
        }
    }

    /// <summary>A6.2.5: miscellaneous 16-bit instructions.</summary>
    void Miscellaneous16(int h)
    {
        if ((h & 0xFF00) == 0xB000)
        {
            uint imm = (uint)((h & 0x7F) << 2);
            R[Sp] = (h & 0x80) != 0 ? R[Sp] - imm : R[Sp] + imm;
            return;
        }
        if ((h & 0xF500) == 0xB100)
        {
            // CBZ/CBNZ
            if (_inIt) throw Halt("CBZ/CBNZ inside an IT block");
            int rn = h & 7;
            uint imm = (uint)((((h >> 9) & 1) << 6) | (((h >> 3) & 0x1F) << 1));
            bool nonZero = (h & 0x800) != 0;
            if ((R[rn] == 0) != nonZero) BranchTo(Reg(Pc) + imm);
            return;
        }
        if ((h & 0xFF00) == 0xB200)
        {
            int rd = h & 7, rm = (h >> 3) & 7;
            int kind = ((h >> 6) & 3) switch { 0 => 0b011, 1 => 0b010, 2 => 0b111, _ => 0b110 }; // SXTH SXTB UXTH UXTB
            R[rd] = Extend(kind, R[rm]);
            return;
        }
        if ((h & 0xFE00) == 0xB400)
        {
            int list = (h & 0xFF) | ((h & 0x100) != 0 ? 1 << Lr : 0);
            uint start = R[Sp] - 4u * (uint)Count(list);
            Multiple(false, Sp, list, start, true, start);
            return;
        }
        if ((h & 0xFE00) == 0xBC00)
        {
            int list = (h & 0xFF) | ((h & 0x100) != 0 ? 1 << Pc : 0);
            Multiple(true, Sp, list, R[Sp], true, R[Sp] + 4u * (uint)Count(list));
            return;
        }
        if ((h & 0xFF00) == 0xBA00)
        {
            int rd = h & 7;
            uint v = R[(h >> 3) & 7];
            switch ((h >> 6) & 3)
            {
                case 0: R[rd] = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(v); return;
                case 1: R[rd] = Rev16(v); return;
                case 3: R[rd] = RevSh(v); return;
            }
        }
        if (h == 0xBF00) return; // NOP
        if ((h & 0xFF00) == 0xBE00) throw Halt($"BKPT #{h & 0xFF}");
        throw Halt("unknown miscellaneous 16-bit Thumb encoding");
    }

    // ---------------- 32-bit (A6.3) ----------------

    void Thumb32()
    {
        int h1 = _hw1, h2 = _hw2;
        int op1 = (h1 >> 11) & 3, op2 = (h1 >> 4) & 0x7F;
        switch (op1)
        {
            case 1:
                if ((op2 & 0x64) == 0x00) { LoadStoreMultiple32(h1, h2); return; }
                if ((op2 & 0x64) == 0x04) { LoadStoreDualOrTable(h1, h2); return; }
                if ((op2 & 0x60) == 0x20) { DataProcessingShiftedRegister(h1, h2); return; }
                Coprocessor(h1, h2);
                return;
            case 2:
                if ((h2 & 0x8000) != 0) { BranchesAndMisc(h1, h2); return; }
                if ((op2 & 0x20) == 0) { DataProcessingModifiedImmediate(h1, h2); return; }
                DataProcessingPlainImmediate(h1, h2);
                return;
            default:
                if ((op2 & 0x40) != 0) { Coprocessor(h1, h2); return; }
                if ((op2 & 0x71) == 0x10) throw Halt("Advanced SIMD element or structure load/store (not implemented)");
                if ((op2 & 0x70) == 0x20) { DataProcessingRegister(h1, h2); return; }
                if ((op2 & 0x78) == 0x30) { Multiply32(h1, h2); return; }
                if ((op2 & 0x78) == 0x38) { LongMultiply32(h1, h2); return; }
                LoadStoreSingle32(h1, h2);
                return;
        }
    }

    /// <summary>A6.3.5: LDM/STM (IA, DB), PUSH.W/POP.W.</summary>
    void LoadStoreMultiple32(int h1, int h2)
    {
        int op = (h1 >> 7) & 3;
        bool w = (h1 & 0x20) != 0, load = (h1 & 0x10) != 0;
        int rn = h1 & 0xF;
        int list = h2 & 0xFFFF;
        if (rn == Pc) throw Halt("LDM/STM based on PC");
        if ((list & (1 << Sp)) != 0) throw Halt("LDM/STM of SP (UNPREDICTABLE in Thumb)");
        if (!load && (list & (1 << Pc)) != 0) throw Halt("STM of PC");
        if (load && (list & (1 << Pc)) != 0 && (list & (1 << Lr)) != 0) throw Halt("LDM of both LR and PC (UNPREDICTABLE)");
        uint size = 4u * (uint)Count(list);
        switch (op)
        {
            case 1: Multiple(load, rn, list, R[rn], w, R[rn] + size); return;
            case 2: Multiple(load, rn, list, R[rn] - size, w, R[rn] - size); return;
            default: throw Halt("SRS/RFE (system instructions)");
        }
    }

    /// <summary>A6.3.6: LDRD/STRD (immediate, literal), TBB/TBH; the exclusives halt.</summary>
    void LoadStoreDualOrTable(int h1, int h2)
    {
        bool p = (h1 & 0x100) != 0, u = (h1 & 0x80) != 0, w = (h1 & 0x20) != 0, load = (h1 & 0x10) != 0;
        int rn = h1 & 0xF;
        if (!p && !w)
        {
            if (u && load)
            {
                int kind = (h2 >> 4) & 0xF;
                if (kind == 0 || kind == 1)
                {
                    // TBB/TBH: a forward branch by twice the table's entry
                    uint baseAddress = Reg(rn), index = R[h2 & 0xF];
                    uint halfwords = kind == 0 ? Mem.Read8(baseAddress + index) : Mem.Read16(baseAddress + (index << 1));
                    BranchTo(Reg(Pc) + 2 * halfwords);
                    return;
                }
            }
            throw Halt("load/store exclusive (not implemented)");
        }
        int rt = (h2 >> 12) & 0xF, rt2 = (h2 >> 8) & 0xF;
        uint imm = (uint)((h2 & 0xFF) << 2);
        uint baseValue = rn == Pc ? AlignedPc : R[rn];
        if (rn == Pc && (!load || w)) throw Halt("STRD or write-back on PC");
        uint offsetAddress = u ? baseValue + imm : baseValue - imm;
        Dual(load, rt, rt2, rn, rn == Pc && !p ? baseValue : offsetAddress, p || rn == Pc, w);
    }

    /// <summary>A6.3.11: data processing (shifted register): AND/TST, BIC, ORR/MOV and the shifts, ORN/MVN, EOR/TEQ, ADD/CMN, ADC, SBC, SUB/CMP, RSB.</summary>
    void DataProcessingShiftedRegister(int h1, int h2)
    {
        int op = (h1 >> 5) & 0xF;
        bool s = (h1 & 0x10) != 0;
        int rn = h1 & 0xF, rd = (h2 >> 8) & 0xF, rm = h2 & 0xF;
        int imm5 = ((h2 >> 10) & 0x1C) | ((h2 >> 6) & 3);
        var (type, amount) = DecodeImmShift((h2 >> 4) & 3, imm5);
        var (shifted, carry) = ShiftC(R[rm], type, amount, C);
        ThumbDataProcessing(op, s, rn, rd, shifted, carry);
    }

    /// <summary>A6.3.1: data processing (modified immediate), its constant from ThumbExpandImm_C (A6.3.2).</summary>
    void DataProcessingModifiedImmediate(int h1, int h2)
    {
        int op = (h1 >> 5) & 0xF;
        bool s = (h1 & 0x10) != 0;
        int rn = h1 & 0xF, rd = (h2 >> 8) & 0xF;
        int imm12 = ((h1 >> 10) & 1) << 11 | ((h2 >> 12) & 7) << 8 | (h2 & 0xFF);
        var (imm, carry) = ThumbExpandImmC(imm12, C);
        ThumbDataProcessing(op, s, rn, rd, imm, carry);
    }

    /// <summary>ThumbExpandImm_C (A6.3.2).</summary>
    public static (uint Value, bool Carry) ThumbExpandImmC(int imm12, bool carryIn)
    {
        uint imm8 = (uint)(imm12 & 0xFF);
        if ((imm12 & 0xC00) == 0)
        {
            uint v = ((imm12 >> 8) & 3) switch
            {
                0 => imm8,
                1 => imm8 << 16 | imm8,
                2 => imm8 << 24 | imm8 << 8,
                _ => imm8 << 24 | imm8 << 16 | imm8 << 8 | imm8,
            };
            return (v, carryIn);
        }
        uint unrotated = 0x80 | (uint)(imm12 & 0x7F);
        int rotation = (imm12 >> 7) & 0x1F;
        uint value = unrotated >> rotation | unrotated << (32 - rotation);
        return (value, (value & 0x80000000) != 0);
    }

    /// <summary>
    /// The Thumb-2 data-processing opcode (A6.3.1, A6.3.11) on Rn and the second operand: Rd = PC with S makes the
    /// test forms (TST, TEQ, CMN, CMP), Rn = PC the move forms (MOV, MVN).
    /// </summary>
    void ThumbDataProcessing(int op, bool s, int rn, int rd, uint b, bool carry)
    {
        int arm = op switch
        {
            0x0 => OpAnd,
            0x1 => OpBic,
            0x2 => rn == Pc ? OpMov : OpOrr,
            0x3 => rn == Pc ? OpMvn : OpOrn,
            0x4 => OpEor,
            0x8 => OpAdd,
            0xA => OpAdc,
            0xB => OpSbc,
            0xD => OpSub,
            0xE => OpRsb,
            _ => throw Halt($"Thumb-2 data-processing opcode {op}"),
        };
        if (rd == Pc)
        {
            if (!s) throw Halt("Thumb-2 data processing into PC");
            arm = arm switch
            {
                OpAnd => OpTst,
                OpEor => OpTeq,
                OpAdd => OpCmn,
                OpSub => OpCmp,
                _ => throw Halt("Thumb-2 data processing into PC"),
            };
        }
        uint a = (arm is OpMov or OpMvn) ? 0u : R[rn];
        if (rn == Pc && arm is not (OpMov or OpMvn)) throw Halt("Thumb-2 data processing on PC");
        DataProcessing(arm, rd, a, b, carry, s);
    }

    /// <summary>A6.3.3: data processing (plain binary immediate).</summary>
    void DataProcessingPlainImmediate(int h1, int h2)
    {
        int op = (h1 >> 4) & 0x1F;
        int rn = h1 & 0xF, rd = (h2 >> 8) & 0xF;
        uint imm12 = (uint)(((h1 >> 10) & 1) << 11 | ((h2 >> 12) & 7) << 8 | (h2 & 0xFF));
        int lsb = ((h2 >> 10) & 0x1C) | ((h2 >> 6) & 3);
        int low5 = h2 & 0x1F;
        switch (op)
        {
            case 0x00: SetReg(rd, (rn == Pc ? AlignedPc : R[rn]) + imm12); return; // ADDW, ADR
            case 0x0A: SetReg(rd, (rn == Pc ? AlignedPc : R[rn]) - imm12); return; // SUBW, ADR
            case 0x04: SetReg(rd, (uint)(h1 & 0xF) << 12 | imm12); return; // MOVW
            case 0x0C: SetReg(rd, (R[rd] & 0xFFFF) | ((uint)(h1 & 0xF) << 12 | imm12) << 16); return; // MOVT
            case 0x14:
                {
                    // SBFX
                    int width = low5 + 1;
                    if (lsb + width > 32) throw Halt("SBFX past bit 31");
                    SetReg(rd, (uint)((int)(R[rn] << (32 - lsb - width)) >> (32 - width)));
                    return;
                }
            case 0x1C:
                {
                    // UBFX
                    int width = low5 + 1;
                    if (lsb + width > 32) throw Halt("UBFX past bit 31");
                    SetReg(rd, (R[rn] >> lsb) & BitMask(width));
                    return;
                }
            case 0x16:
                {
                    // BFI (BFC when Rn is PC): bits lsb..msb of Rd from the bottom of Rn
                    int msb = low5;
                    if (msb < lsb) throw Halt("BFI/BFC with msb below lsb");
                    uint mask = BitMask(msb - lsb + 1) << lsb;
                    uint source = rn == Pc ? 0 : R[rn] << lsb;
                    SetReg(rd, (R[rd] & ~mask) | (source & mask));
                    return;
                }
            default: throw Halt($"Thumb-2 plain-immediate opcode {op} (SSAT/USAT and the rest: not implemented)");
        }
    }

    /// <summary>A6.3.4: branches (B T3/T4, BL, BLX immediate) and the hints; the rest of the system space halts.</summary>
    void BranchesAndMisc(int h1, int h2)
    {
        int op1 = (h2 >> 12) & 7;
        int s = (h1 >> 10) & 1, j1 = (h2 >> 13) & 1, j2 = (h2 >> 11) & 1;
        if ((op1 & 5) == 0)
        {
            int op = (h1 >> 4) & 0x7F;
            if ((op & 0x38) != 0x38)
            {
                // B T3 (conditional)
                if (_inIt) throw Halt("conditional B.W inside an IT block");
                int cond = (h1 >> 6) & 0xF;
                int imm = s << 20 | j2 << 19 | j1 << 18 | (h1 & 0x3F) << 12 | (h2 & 0x7FF) << 1;
                imm = (imm << 11) >> 11;
                if (Passed(cond)) BranchTo(Reg(Pc) + (uint)imm);
                return;
            }
            if (h1 == 0xF3AF && h2 == 0x8000) return; // NOP.W
            throw Halt("system instruction (MSR/MRS/CPS/hints: not implemented)");
        }
        int i1 = (~(j1 ^ s)) & 1, i2 = (~(j2 ^ s)) & 1;
        int offset = s << 24 | i1 << 23 | i2 << 22 | (h1 & 0x3FF) << 12 | (h2 & 0x7FF) << 1;
        offset = (offset << 7) >> 7;
        uint target = Reg(Pc) + (uint)offset;
        if ((op1 & 5) == 1) { BranchTo(target); return; } // B T4
        R[Lr] = _next | 1;
        if ((op1 & 5) == 5) { BranchTo(target); return; } // BL
        // BLX (immediate) T2: to ARM, from Align(PC, 4)
        if ((h2 & 1) != 0) throw Halt("BLX immediate with H set");
        BxTo((AlignedPc + (uint)offset) & ~3u);
    }

    /// <summary>A6.3.7-A6.3.10: LDR/STR of every width (immediate 12, immediate 8 with index/write-back, register, literal); PLD/PLI are hints.</summary>
    void LoadStoreSingle32(int h1, int h2)
    {
        bool signed = (h1 & 0x100) != 0, positive12 = (h1 & 0x80) != 0, load = (h1 & 0x10) != 0;
        int sizeBits = (h1 >> 5) & 3;
        int rn = h1 & 0xF, rt = (h2 >> 12) & 0xF;
        if (sizeBits == 3) throw Halt("undefined load/store size");
        if (!load && signed) throw Halt("a signed store");
        Size size = (sizeBits, signed) switch
        {
            (0, false) => Size.Byte,
            (0, true) => Size.SignedByte,
            (1, false) => Size.Half,
            (1, true) => Size.SignedHalf,
            (2, false) => Size.Word,
            _ => throw Halt("a signed word load"),
        };
        if (load && rt == Pc && size != Size.Word) return; // PLD, PLI: hints
        if (rn == Pc)
        {
            if (!load) throw Halt("a store based on PC");
            uint imm = (uint)(h2 & 0xFFF);
            Single(true, size, rt, Pc, positive12 ? AlignedPc + imm : AlignedPc - imm, true, false);
            return;
        }
        if (positive12)
        {
            Single(load, size, rt, rn, R[rn] + (uint)(h2 & 0xFFF), true, false);
            return;
        }
        if ((h2 & 0x800) != 0)
        {
            bool p = (h2 & 0x400) != 0, u = (h2 & 0x200) != 0, w = (h2 & 0x100) != 0;
            if (!p && !w) throw Halt("undefined load/store immediate form");
            if (p && u && !w) throw Halt("LDRT/STRT (unprivileged: not implemented)");
            uint imm8 = (uint)(h2 & 0xFF);
            uint offsetAddress = u ? R[rn] + imm8 : R[rn] - imm8;
            Single(load, size, rt, rn, offsetAddress, p, w);
            return;
        }
        if ((h2 & 0xFC0) == 0)
        {
            int rm = h2 & 0xF, shift = (h2 >> 4) & 3;
            if (rm is Sp or Pc) throw Halt("register offset of SP or PC");
            Single(load, size, rt, rn, R[rn] + (R[rm] << shift), true, false);
            return;
        }
        throw Halt("undefined load/store encoding");
    }

    /// <summary>A6.3.12: shifts by register, the extends (with and without add), REV/REV16/REVSH/RBIT/CLZ.</summary>
    void DataProcessingRegister(int h1, int h2)
    {
        int op1 = (h1 >> 4) & 0xF, op2 = (h2 >> 4) & 0xF;
        int rn = h1 & 0xF, rd = (h2 >> 8) & 0xF, rm = h2 & 0xF;
        if ((h2 & 0xF000) != 0xF000) throw Halt("undefined data-processing (register) encoding");
        if (op2 == 0 && (op1 & 8) == 0)
        {
            int type = op1 >> 1;
            var (r, c) = ShiftC(R[rn], type, (int)(R[rm] & 0xFF), C);
            DataProcessing(OpMov, rd, 0, r, c, (op1 & 1) != 0);
            return;
        }
        if ((op2 & 8) != 0 && (op1 & 8) == 0)
        {
            // SXTAH/SXTH 0000, UXTAH/UXTH 0001, SXTAB/SXTB 0100, UXTAB/UXTB 0101 (the 16-bit pair forms halt)
            int kind = op1 switch { 0 => 0b011, 1 => 0b111, 4 => 0b010, 5 => 0b110, _ => -1 };
            if (kind < 0) throw Halt("SXTB16/UXTB16 (not implemented)");
            uint value = Extend(kind, Rotated(R[rm], ((h2 >> 4) & 3) * 8));
            SetReg(rd, rn == Pc ? value : R[rn] + value);
            return;
        }
        if ((op1 & 0xC) == 8 && (op2 & 0xC) == 8)
        {
            uint v = R[rm];
            switch (op1 & 3, op2 & 3)
            {
                case (1, 0): SetReg(rd, System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(v)); return;
                case (1, 1): SetReg(rd, Rev16(v)); return;
                case (1, 2): SetReg(rd, Rbit(v)); return;
                case (1, 3): SetReg(rd, RevSh(v)); return;
                case (3, 0): SetReg(rd, (uint)System.Numerics.BitOperations.LeadingZeroCount(v)); return;
            }
        }
        throw Halt("data-processing (register) encoding not implemented (parallel add/sub, SEL, QADD…)");
    }

    /// <summary>A6.3.16: MUL, MLA, MLS, SMMUL/SMMLA/SMMLS (with rounding); the halfword multiplies halt.</summary>
    void Multiply32(int h1, int h2)
    {
        int op1 = (h1 >> 4) & 7, op2 = (h2 >> 4) & 3;
        int rn = h1 & 0xF, ra = (h2 >> 12) & 0xF, rd = (h2 >> 8) & 0xF, rm = h2 & 0xF;
        uint a = R[rn], b = R[rm];
        switch (op1)
        {
            case 0:
                if (op2 == 0) { SetReg(rd, ra == Pc ? a * b : a * b + R[ra]); return; }
                if (op2 == 1) { SetReg(rd, R[ra] - a * b); return; }
                break;
            case 5:
                if ((op2 & 2) == 0) { SetReg(rd, MostSignificantMultiply(a, b, ra == Pc ? 0 : R[ra], ra != Pc, false, (op2 & 1) != 0)); return; }
                break;
            case 6:
                if ((op2 & 2) == 0) { SetReg(rd, MostSignificantMultiply(a, b, R[ra], true, true, (op2 & 1) != 0)); return; }
                break;
        }
        throw Halt("multiply encoding not implemented (the halfword and dual multiplies)");
    }

    /// <summary>A6.3.17: SMULL, UMULL, SMLAL, UMLAL; SDIV/UDIV (not in ARMv7-A's Cortex-A8) halt.</summary>
    void LongMultiply32(int h1, int h2)
    {
        int op1 = (h1 >> 4) & 7, op2 = (h2 >> 4) & 0xF;
        int rn = h1 & 0xF, rdLo = (h2 >> 12) & 0xF, rdHi = (h2 >> 8) & 0xF, rm = h2 & 0xF;
        if (op2 != 0) throw Halt("long multiply/divide encoding not implemented (SDIV, UDIV, SMLALxy, UMAAL…)");
        if (rdLo == rdHi) throw Halt("long multiply with RdLo = RdHi (UNPREDICTABLE)");
        ulong product = op1 switch
        {
            0 or 4 => (ulong)((long)(int)R[rn] * (int)R[rm]),
            2 or 6 => (ulong)R[rn] * R[rm],
            _ => throw Halt("long multiply encoding not implemented"),
        };
        if (op1 >= 4) product += Unsigned64(R[rdLo], R[rdHi]);
        SetReg(rdLo, (uint)product);
        SetReg(rdHi, (uint)(product >> 32));
    }
}
