namespace Core.Armv7;

/// <summary>
/// The floating-point instructions Mega Man X for iPhone's game routines use (mme-x-ios), Thumb-2 encodings (ARM ARM A7): the VFP
/// register file (S0-S63 as 32 D registers), VLDR/VSTR, VPUSH/VPOP and VLDM/VSTM, VMOV between core and single registers
/// and two core registers and a double, VMOV immediate and register, VADD/VSUB/VMUL/VNMUL/VDIV/VNEG/VABS, VCMP/VCMPE with
/// VMRS APSR_nzcv, VCVT between ints, singles and doubles; and the Advanced SIMD (NEON) float ops Apple's compiler
/// emits on D registers for scalar work: VADD/VSUB/VMUL/VMIN/VMAX/VNEG (F32), VORR (register), VCVT between F32 and 32-bit
/// ints. NEON always flushes denormals to zero and returns the default NaN (A2.7.4, "Advanced SIMD and floating-point
/// … Standard FPSCR value"): those ops do. VFP's FZ/DN come from FPSCR, which the OS sets and the game never writes
/// (no <c>vmsr</c>): a VFP op that meets a denormal or a NaN halts, as mme-x-ios's port's <c>Vfp</c> does. Rounding is to nearest
/// everywhere but the conversions to integer (toward zero). Everything else in the coprocessor space halts.
/// </summary>
public sealed partial class ArmCpu
{
    /// <summary>The extension register file as words: S<i>n</i> is word <i>n</i>, D<i>n</i> words 2n (low) and 2n+1.</summary>
    public readonly uint[] S = new uint[64];
    /// <summary>FPSCR's condition flags (VCMP), copied to APSR by VMRS.</summary>
    public bool FpN, FpZ, FpC, FpV;

    float Sf(int i) => BitConverter.UInt32BitsToSingle(S[i]);
    void SetSf(int i, float v) => S[i] = BitConverter.SingleToUInt32Bits(v);
    double Df(int i) => BitConverter.UInt64BitsToDouble(S[2 * i] | (ulong)S[2 * i + 1] << 32);
    void SetDf(int i, double v)
    {
        ulong bits = BitConverter.DoubleToUInt64Bits(v);
        S[2 * i] = (uint)bits;
        S[2 * i + 1] = (uint)(bits >> 32);
    }

    // VFP's FPSCR.FZ/DN are not established for iOS: halt where they would decide
    float VfpChecked(float v, string op)
    {
        if (float.IsNaN(v) || (v != 0 && float.IsSubnormal(v))) throw Halt($"{op} met {(float.IsNaN(v) ? "a NaN" : "a denormal")} (FPSCR.FZ/DN not established)");
        return v;
    }

    double VfpChecked(double v, string op)
    {
        if (double.IsNaN(v) || (v != 0 && double.IsSubnormal(v))) throw Halt($"{op} met {(double.IsNaN(v) ? "a NaN" : "a denormal")} (FPSCR.FZ/DN not established)");
        return v;
    }

    // NEON's standard FPSCR: denormals in and out are zero (of the same sign), NaNs the default NaN
    static float Flush(float v) => float.IsNaN(v) ? BitConverter.UInt32BitsToSingle(0x7FC00000)
        : v != 0 && float.IsSubnormal(v) ? (v < 0 ? -0f : 0f) : v;

    /// <summary>A coprocessor-space instruction (A6.3.18): VFP, NEON data processing, the extension loads and stores.</summary>
    void Coprocessor(int h1, int h2)
    {
        // Advanced SIMD data processing: 111U 1111 xxxx xxxx
        if ((h1 & 0xEF00) == 0xEF00) { NeonDataProcessing(h1, h2); return; }
        int coproc = (h2 >> 8) & 0xF;
        if ((coproc & 0xE) != 0xA) throw Halt($"coprocessor {coproc} instruction");
        int op1 = (h1 >> 4) & 0x3F;
        if ((op1 & 0x3E) == 0x04) { VmovTwo(h1, h2); return; }
        if ((op1 & 0x20) == 0) { ExtensionLoadStore(h1, h2); return; }
        if ((op1 & 0x30) == 0x20 && (h2 & 0x10) == 0) { VfpDataProcessing(h1, h2); return; }
        if ((op1 & 0x30) == 0x20 && (h2 & 0x10) != 0) { VfpTransfer(h1, h2); return; }
        throw Halt("coprocessor instruction (not implemented)");
    }

    // A7.8: VMOV/VMRS between core and extension registers (8-, 16- and 32-bit)
    void VfpTransfer(int h1, int h2)
    {
        int rt = (h2 >> 12) & 0xF;
        if ((h1 & 0xFFFF) == 0xEEF1 && (h2 & 0xFFF) == 0xA10)
        {
            // VMRS: APSR_nzcv (Rt = 15) from FPSCR's flags
            if (rt != Pc) throw Halt("VMRS to a core register (FPSCR's value is not modelled)");
            (N, Z, C, V) = (FpN, FpZ, FpC, FpV);
            return;
        }
        if ((h1 & 0xFFE0) == 0xEE00 && (h2 & 0xF7F) == 0xA10)
        {
            int sn = ((h1 & 0xF) << 1) | ((h2 >> 7) & 1);
            if ((h1 & 0x10) != 0) WriteReg(rt, S[sn]);
            else S[sn] = R[rt];
            return;
        }
        throw Halt("VFP register transfer (not implemented)");
    }

    void WriteReg(int d, uint value)
    {
        if (d == Pc || d == Sp) throw Halt("VMOV to SP or PC");
        R[d] = value;
    }

    // A7.8: VMOV between two core registers and a doubleword register (or two singles)
    void VmovTwo(int h1, int h2)
    {
        int rt = (h2 >> 12) & 0xF, rt2 = h1 & 0xF;
        bool toCore = (h1 & 0x10) != 0;
        int m = h2 & 0xF, mBit = (h2 >> 5) & 1;
        if (((h2 >> 8) & 1) == 1)
        {
            int dm = (mBit << 4) | m;
            if (toCore)
            {
                WriteReg(rt, S[2 * dm]);
                WriteReg(rt2, S[2 * dm + 1]);
            }
            else
            {
                S[2 * dm] = R[rt];
                S[2 * dm + 1] = R[rt2];
            }
            return;
        }
        int sm = (m << 1) | mBit;
        if (sm == 31) throw Halt("VMOV of S31 and S32 (UNPREDICTABLE)");
        if (toCore)
        {
            WriteReg(rt, S[sm]);
            WriteReg(rt2, S[sm + 1]);
        }
        else
        {
            S[sm] = R[rt];
            S[sm + 1] = R[rt2];
        }
    }

    // A7.6: VLDR/VSTR, VLDM/VSTM (VPUSH, VPOP)
    void ExtensionLoadStore(int h1, int h2)
    {
        int opcode = (h1 >> 4) & 0x1F;
        int rn = h1 & 0xF;
        bool dbl = ((h2 >> 8) & 1) != 0;
        int vd = (h2 >> 12) & 0xF, dBit = (h1 >> 6) & 1;
        uint imm8 = (uint)(h2 & 0xFF);
        bool load = (opcode & 1) != 0;
        if ((opcode & 0x12) == 0x10)
        {
            // VLDR/VSTR: [Rn, #±imm8·4] (PC aligned)
            bool add = (opcode & 0x08) != 0;
            uint b = rn == Pc ? Reg(Pc) & ~3u : R[rn];
            uint address = add ? b + (imm8 << 2) : b - (imm8 << 2);
            if (dbl)
            {
                int d = (dBit << 4) | vd;
                if (load)
                {
                    S[2 * d] = Mem.Read32(address);
                    S[2 * d + 1] = Mem.Read32(address + 4);
                }
                else
                {
                    Mem.Write32(address, S[2 * d]);
                    Mem.Write32(address + 4, S[2 * d + 1]);
                }
            }
            else
            {
                int s = (vd << 1) | dBit;
                if (load) S[s] = Mem.Read32(address);
                else Mem.Write32(address, S[s]);
            }
            return;
        }
        // VLDM/VSTM: P U W (opcode bits 4:2 after the 1), increment after or decrement before
        bool p = (opcode & 0x10) != 0, u = (opcode & 0x08) != 0, w = (opcode & 0x02) != 0;
        if (p == u) throw Halt("VLDM/VSTM addressing (not implemented)");
        if (rn == Pc) throw Halt("VLDM/VSTM based on PC");
        int words = (int)imm8;
        int first = dbl ? 2 * ((dBit << 4) | vd) : (vd << 1) | dBit;
        if (dbl && (words & 1) != 0) throw Halt("FLDMX/FSTMX");
        uint start = p ? R[rn] - 4u * (uint)words : R[rn];
        for (int i = 0; i < words; i++)
        {
            uint a = start + 4u * (uint)i;
            if (first + i >= S.Length) throw Halt("VLDM/VSTM past D31");
            if (load) S[first + i] = Mem.Read32(a);
            else Mem.Write32(a, S[first + i]);
        }
        if (w) R[rn] = p ? start : R[rn] + 4u * (uint)words;
    }

    // A7.5: VFP data processing (sz 0 single, 1 double)
    void VfpDataProcessing(int h1, int h2)
    {
        int opc1 = ((h1 >> 4) & 0xB);
        int opc2 = h1 & 0xF, opc3 = (h2 >> 6) & 3;
        bool dbl = ((h2 >> 8) & 1) != 0;
        int dBit = (h1 >> 6) & 1, vd = (h2 >> 12) & 0xF;
        int nBit = (h2 >> 7) & 1, mBit = (h2 >> 5) & 1, vm = h2 & 0xF;
        int sd = (vd << 1) | dBit, sn = (opc2 << 1) | nBit, sm = (vm << 1) | mBit;
        int dd = (dBit << 4) | vd, dn = (nBit << 4) | opc2, dm = (mBit << 4) | vm;
        bool op6 = (opc3 & 1) != 0;
        switch (opc1)
        {
            case 0x2:   // VMUL / VNMUL
            case 0x3:   // VADD / VSUB
            case 0x8:   // VDIV
                {
                    if (opc1 == 0x8 && op6) throw Halt("VFP opcode 1000 with bit 6 set");
                    string name = opc1 == 0x2 ? (op6 ? "vnmul" : "vmul") : opc1 == 0x3 ? (op6 ? "vsub" : "vadd") : "vdiv";
                    if (dbl)
                    {
                        double a = VfpChecked(Df(dn), name), b = VfpChecked(Df(dm), name);
                        double r = opc1 == 0x2 ? a * b : opc1 == 0x3 ? (op6 ? a - b : a + b) : a / b;
                        if (opc1 == 0x2 && op6) r = -r;
                        SetDf(dd, VfpChecked(r, name));
                    }
                    else
                    {
                        float a = VfpChecked(Sf(sn), name), b = VfpChecked(Sf(sm), name);
                        float r = opc1 == 0x2 ? a * b : opc1 == 0x3 ? (op6 ? a - b : a + b) : a / b;
                        if (opc1 == 0x2 && op6) r = -r;
                        SetSf(sd, VfpChecked(r, name));
                    }
                    return;
                }
            case 0xB:
                VfpOther(h1, h2, opc2, opc3, dbl, sd, sm, dd, dm);
                return;
            default:
                throw Halt($"VFP data processing opc1 {opc1} (multiply-accumulate: not implemented)");
        }
    }

    void VfpOther(int h1, int h2, int opc2, int opc3, bool dbl, int sd, int sm, int dd, int dm)
    {
        if ((opc3 & 1) == 0)
        {
            // VMOV (immediate): VFPExpandImm of imm4H:imm4L
            uint imm8 = (uint)((opc2 << 4) | (h2 & 0xF));   // unsigned: no sign-extended operand in the ORs below (CS0675)
            if (dbl)
            {
                ulong sign = (ulong)(imm8 >> 7) << 63;
                ulong exp = ((imm8 & 0x40) != 0 ? 0x3FCul : 0x400ul) | (ulong)((imm8 >> 4) & 3);
                SetDf(dd, BitConverter.UInt64BitsToDouble(sign | exp << 52 | (ulong)(imm8 & 0xF) << 48));
            }
            else
            {
                uint sign = (uint)(imm8 >> 7) << 31;
                uint exp = ((imm8 & 0x40) != 0 ? 0x7Cu : 0x80u) | (uint)((imm8 >> 4) & 3);
                S[sd] = sign | exp << 23 | (uint)(imm8 & 0xF) << 19;
            }
            return;
        }
        switch (opc2, opc3)
        {
            case (0, 1):    // VMOV register
                if (dbl) SetDf(dd, Df(dm));
                else S[sd] = S[sm];
                return;
            case (0, 3):    // VABS
                if (dbl) SetDf(dd, Math.Abs(VfpChecked(Df(dm), "vabs")));
                else SetSf(sd, MathF.Abs(VfpChecked(Sf(sm), "vabs")));
                return;
            case (1, 1):    // VNEG
                if (dbl) SetDf(dd, -VfpChecked(Df(dm), "vneg"));
                else SetSf(sd, -VfpChecked(Sf(sm), "vneg"));
                return;
            case (4, _):    // VCMP, VCMPE with a register
            case (5, _):    // with zero
                {
                    double a = dbl ? VfpChecked(Df(dd), "vcmp") : VfpChecked(Sf(sd), "vcmp");
                    double b = opc2 == 5 ? 0 : dbl ? VfpChecked(Df(dm), "vcmp") : VfpChecked(Sf(sm), "vcmp");
                    (FpN, FpZ, FpC, FpV) = a < b ? (true, false, false, false) : a == b ? (false, true, true, false) : (false, false, true, false);
                    return;
                }
        }
        if ((opc2, opc3) == (7, 3))
        {
            // VCVT between double and single: the destination is the other size
            int vd = (h2 >> 12) & 0xF, dBit = (h1 >> 6) & 1;
            if (dbl) SetSf((vd << 1) | dBit, VfpChecked((float)VfpChecked(Df(dm), "vcvt"), "vcvt"));   // F64 → F32: Sd
            else SetDf((dBit << 4) | vd, VfpChecked(Sf(sm), "vcvt"));                                // F32 → F64: Dd
            return;
        }
        if (opc2 == 8)
        {
            // VCVT from an integer in Sm (bit 7: signed) to Sd / Dd, rounded to nearest
            bool signed = ((h2 >> 7) & 1) != 0;
            double v = signed ? (int)S[sm] : S[sm];
            if (dbl) SetDf(dd, v);
            else SetSf(sd, signed ? (float)(int)S[sm] : (float)S[sm]);
            return;
        }
        if (opc2 is 0xC or 0xD)
        {
            // VCVT to an integer in Sd (opc2 bit 0: signed), toward zero when bit 7 is set (the R form rounds by FPSCR)
            if (((h2 >> 7) & 1) == 0) throw Halt("VCVTR (FPSCR rounding to integer)");
            double v = dbl ? VfpChecked(Df(dm), "vcvt") : VfpChecked(Sf(sm), "vcvt");
            int vd = (h2 >> 12) & 0xF, dBit = (h1 >> 6) & 1;
            S[(vd << 1) | dBit] = opc2 == 0xD ? (uint)SaturateSigned(v) : SaturateUnsigned(v);
            return;
        }
        throw Halt($"VFP opc2 {opc2} opc3 {opc3} (not implemented)");
    }

    static int SaturateSigned(double v) => v >= 2147483648.0 ? int.MaxValue : v <= -2147483649.0 ? int.MinValue : (int)Math.Truncate(v);
    static uint SaturateUnsigned(double v) => v >= 4294967296.0 ? uint.MaxValue : v <= -1.0 ? 0 : (uint)Math.Truncate(v);

    // A7.4: Advanced SIMD data processing, the F32 ops and VORR on D/Q registers
    void NeonDataProcessing(int h1, int h2)
    {
        bool u = (h1 & 0x1000) != 0;
        // A7.4: A = the A32 bits 23:19 (hw1 7:3), B = bits 11:8, C = bits 7:4
        int a = (h1 >> 3) & 0x1F, b = (h2 >> 8) & 0xF, c = (h2 >> 4) & 0xF;
        int dBit = (h1 >> 6) & 1, vd = (h2 >> 12) & 0xF, nBit = (h2 >> 7) & 1, vn = h1 & 0xF;
        int mBit = (h2 >> 5) & 1, vm = h2 & 0xF;
        bool q = (h2 & 0x40) != 0;
        int d = (dBit << 4) | vd, n = (nBit << 4) | vn, m = (mBit << 4) | vm;
        int lanes = q ? 4 : 2;
        if ((a & 0x10) == 0)
        {
            // three registers of the same length
            int sz = (h1 >> 4) & 3;
            bool bit4 = (c & 1) != 0;
            if (b == 0xD && !u && !bit4 && (sz & 1) == 0) { NeonFloat(d, n, m, lanes, (sz & 2) == 0 ? 0 : 1); return; }   // VADD, VSUB
            if (b == 0xD && u && bit4 && sz == 0) { NeonFloat(d, n, m, lanes, 2); return; }                               // VMUL
            if (b == 0xF && !u && !bit4 && (sz & 1) == 0) { NeonFloat(d, n, m, lanes, (sz & 2) == 0 ? 3 : 4); return; }   // VMAX, VMIN
            if (b == 0x1 && !u && bit4 && sz == 2)
            {
                // VORR (register)
                for (int i = 0; i < lanes; i++) S[2 * d + i] = S[2 * n + i] | S[2 * m + i];
                return;
            }
            throw Halt($"Advanced SIMD three-register op A={a:x} B={b:x} C={c:x} U={(u ? 1 : 0)} (not implemented)");
        }
        // two registers, miscellaneous (A7.4.5): VCVT between F32 and 32-bit integers
        if (u && (a & 0x16) == 0x16 && ((h1 >> 2) & 3) == 2 && (h1 & 3) == 3 && (b & 0xE) == 6)
        {
            int op = (h2 >> 7) & 3;
            for (int i = 0; i < lanes; i++)
            {
                uint x = S[2 * m + i];
                S[2 * d + i] = op switch
                {
                    0 => BitConverter.SingleToUInt32Bits((float)(int)x),
                    1 => BitConverter.SingleToUInt32Bits((float)x),
                    2 => (uint)SaturateSigned(Flush(BitConverter.UInt32BitsToSingle(x)) is var f && float.IsNaN(f) ? 0 : f),
                    _ => SaturateUnsigned(Flush(BitConverter.UInt32BitsToSingle(x)) is var g && float.IsNaN(g) ? 0 : g),
                };
            }
            return;
        }
        // VNEG.F32 (two registers, miscellaneous: size 10, bits 17:16 01, bits 10:7 1111): the sign flipped, nothing
        // flushed (FPNeg); scn_OPTION_run's credits scroll (0x339C2, 0x33A0A, 0x33AE8)
        if (u && (a & 0x16) == 0x16 && ((h1 >> 2) & 3) == 2 && (h1 & 3) == 1 && ((h2 >> 7) & 0xF) == 0xF)
        {
            for (int i = 0; i < lanes; i++) S[2 * d + i] = S[2 * m + i] ^ 0x80000000u;
            return;
        }
        throw Halt($"Advanced SIMD op A={a:x} B={b:x} C={c:x} U={(u ? 1 : 0)} (not implemented)");
    }

    void NeonFloat(int d, int n, int m, int lanes, int op)
    {
        var result = new uint[lanes];
        for (int i = 0; i < lanes; i++)
        {
            float x = Flush(BitConverter.UInt32BitsToSingle(S[2 * n + i])), y = Flush(BitConverter.UInt32BitsToSingle(S[2 * m + i]));
            float r = op switch
            {
                0 => x + y,
                1 => x - y,
                2 => x * y,
                3 => x >= y ? x : y,
                _ => x <= y ? x : y,
            };
            result[i] = BitConverter.SingleToUInt32Bits(Flush(r));
        }
        for (int i = 0; i < lanes; i++) S[2 * d + i] = result[i];
    }
}
