using Core.Armv7;
using Core.Sim;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The left stick's tilt as the submarine's speed (the maintainer: analogue movement on the left
/// stick), at the game's own movement (docs/findings, "The submarine's movement"). The play's routine 0x227E8 keeps a
/// velocity on each axis: a direction held adds the step's gain to it, then caps it at that direction's top speed, a
/// product computed there each step. The phone's side steps in once a direction, right after that product, and lowers
/// it to the tilt's share: the cap, the place, the walls and the screen's edges stay the game's own instructions. A full
/// tilt, the d-pad and the keyboard leave it as computed. The steps are the kit's (<see cref="AnalogueStick"/>); how a
/// speed above a lowered top comes down is in docs/invented-values.md, "The submarine on the left stick".
/// </summary>
public sealed class RushMarineMovement
{
    static Core.Log.Logger Log => Core.Log.Log.For(RushMarineGame.Game);

    /// <summary>The instructions this steps in at, each the one after the top speed's <c>mul</c>, and the words they are
    /// in 1.0.7: right (0x230BC, <c>str r2</c>), left (0x231C8, <c>str r2</c>), up (0x2394C, <c>str r1</c>, the product in
    /// r0) and down (0x239AC, <c>rsb r0, r1, #0</c>, the product in r1).</summary>
    public const uint Right = 0x230BC, RightWord = 0xE58D20A0, Left = 0x231C8, LeftWord = 0xE58D2094,
        Up = 0x2394C, UpWord = 0xE5841120, Down = 0x239AC, DownWord = 0xE2610000;

    /// <summary>The submarine's velocity across and up, and the stage's own scroll the one across is counted from: 64
    /// bits each, 1/256 of a pixel a second (docs/findings, "The submarine's movement").</summary>
    public const uint VelocityX = 0x114, VelocityY = 0x11C, Scroll = 0x3C0;

    readonly BrewRuntime _runtime;
    // this tick's tilt in steps, right and down positive; 0 on an axis: its directions at the game's own speed
    (int X, int Y) _tilt;

    /// <summary>Whether the game's code is the one these were read in: without them the stick is the d-pad.</summary>
    public bool Installed { get; }

    public RushMarineMovement(BrewRuntime runtime)
    {
        _runtime = runtime;
        var cpu = runtime.Module.Cpu;
        uint right = cpu.Mem.Read32(BrewModule.Base + Right), left = cpu.Mem.Read32(BrewModule.Base + Left);
        uint up = cpu.Mem.Read32(BrewModule.Base + Up), down = cpu.Mem.Read32(BrewModule.Base + Down);
        Installed = right == RightWord && left == LeftWord && up == UpWord && down == DownWord;
        Log.Info("rushmarine:movement", new { installed = Installed, right = $"0x{right:x8}", left = $"0x{left:x8}", up = $"0x{up:x8}", down = $"0x{down:x8}" });
        if (!Installed) return;
        var routines = cpu.Routines ?? [];
        int cells = (int)(Down >> 2) + 1;
        if (routines.Length < cells) Array.Resize(ref routines, cells);
        routines[Right >> 2] = c => Lower(c, top: 2, VelocityX, Scroll, toward: 1, _tilt.X);
        routines[Left >> 2] = c => Lower(c, top: 2, VelocityX, Scroll, toward: -1, -_tilt.X);
        // the game's y counts up from the picture's foot, the stick's down
        routines[Up >> 2] = c => Lower(c, top: 0, VelocityY, null, toward: 1, -_tilt.Y);
        routines[Down >> 2] = c => Lower(c, top: 1, VelocityY, null, toward: -1, _tilt.Y);
        cpu.RoutinesBase = BrewModule.Base;
        cpu.Routines = routines;
    }

    /// <summary>
    /// This tick's tilt, before the applet runs, and <paramref name="input"/> with the directions it holds: in the
    /// <paramref name="play"/> a tilted stick holds each direction it has a step in, however small, in place of the
    /// mask's four, which the shell sets from half the stick's travel. Outside the play, and with the stick at rest or a
    /// direction held on the d-pad (<see cref="Buttons.StickField"/> then 0), the input is as it came.
    /// </summary>
    public uint Read(bool play, uint input)
    {
        _tilt = play && Installed ? AnalogueStick.Read(input) : (0, 0);
        if (_tilt == (0, 0)) return input;
        input &= ~(uint)(Buttons.Left | Buttons.Right | Buttons.Up | Buttons.Down);
        if (_tilt.X != 0) input |= (uint)(_tilt.X > 0 ? Buttons.Right : Buttons.Left);
        if (_tilt.Y != 0) input |= (uint)(_tilt.Y > 0 ? Buttons.Down : Buttons.Up);
        return input;
    }

    // after a direction's top speed is computed (register `top`; r4 the applet, r7 and r8 the step's gain in speed), the
    // velocity already raised by that gain: the top speed at `steps` of the stick's, but no further under the speed the
    // submarine had than the gain, so a tilt eased off slows it at the rate the game slows it with nothing held
    // (0x23498-0x234EC, 0x23D54-0x23D7C). Answers false: the game's instruction, then its cap, run
    bool Lower(ArmCpu cpu, int top, uint velocity, uint? scroll, int toward, int steps)
    {
        if (steps <= 0 || steps >= AnalogueStick.Full || cpu.R[4] != _runtime.Applet) return false;
        long full = cpu.R[top];
        long gain = (long)((ulong)cpu.R[8] << 32 | cpu.R[7]);
        long speed = toward * (Read64(velocity) - (scroll is { } from ? Read64(from) : 0));
        cpu.R[top] = (uint)Math.Min(full, Math.Max(full * steps / AnalogueStick.Full, speed - 2 * gain));
        return false;
    }

    long Read64(uint field)
    {
        var mem = _runtime.Module.Cpu.Mem;
        return (long)((ulong)mem.Read32(_runtime.Applet + field + 4) << 32 | mem.Read32(_runtime.Applet + field));
    }

    /// <summary>The submarine's velocity now, across over the stage's scroll and up, 1/256 of a pixel a second.</summary>
    public (long Across, long Up) Velocity => (Read64(VelocityX) - Read64(Scroll), Read64(VelocityY));
}
