using Core.Armv7;
using Core.Sim;

namespace Core.Games.ClassicBrew;

/// <summary>
/// A run of Mega Man: Rush Marine: the applet's own ARM code on the BREW runtime, started as
/// the phone starts it (<see cref="BrewRuntime.Launch"/>), then one tick a 60th of a second of the phone's clock, its
/// timers firing in it (<see cref="BrewRuntime.RunFor"/>), the pad's keys sent at the tick's start
/// (<see cref="RushMarinePad"/>), the buster's button and the right stick's weapon wheel by the game's own code
/// (<see cref="RushMarineWeapons"/>), the left stick's tilt by the game's own movement (<see cref="RushMarineMovement"/>).
/// Its picture is the screen at the applet's last IDisplay_Update. A call the runtime
/// does not answer, a refusal or an instruction the CPU does not run halts the run: logged verbatim, the save written as
/// the game's close would (<see cref="RushMarineProgress"/>), then thrown, so the session stops at that tick and shows it.
/// </summary>
public sealed class RushMarineSim : ISimulation, ITriangleButton, ICircleButton, IOwnWeaponWheel, IAnalogueStick
{
    static Core.Log.Logger Log => Core.Log.Log.For(RushMarineGame.Game);

    /// <summary>The sim's name, a replay's: the game's id.</summary>
    public const string SimName = RushMarineGame.Game;

    /// <summary>The ticks a second the session steps (CLAUDE.md, determinism: 60).</summary>
    public const int TicksPerSecond = 60;

    readonly BrewRuntime _runtime;
    readonly RushMarineProgress _progress;
    long _ticks;
    int _held;
    // what Start presses while it is down, chosen as it goes down and kept until it is let go
    StartKey _start;
    // whether Circle, down, holds CLR: chosen as it goes down, as Start's key
    CircleKey _circle;
    // the reading of the pad's directions, the rotated screen's or the standard one's: it follows the game's orientation
    // only while no direction is down, so a direction held while the game turns keeps the key it pressed
    //
    bool _turned;
    // Cross, Square and Triangle: the ones down at the last tick, and of them the ones that went down in the play, which
    // keep the play's meaning until they are let go
    uint _face, _faceInPlay;
    bool _halted, _stopped;

    enum StartKey { Up, Select, Back }

    enum CircleKey { Up, Nothing, Back }

    const uint Directions = (uint)(Buttons.Up | Buttons.Down | Buttons.Left | Buttons.Right);

    /// <summary>Circle is read on every screen: the phone's back key outside the play (<see cref="RushMarinePad.Held"/>).</summary>
    public bool ReadsCircle => true;

    /// <param name="files">The folder holding the game's <see cref="RushMarineGame.ModFile"/> and
    /// <see cref="RushMarineGame.BarFile"/>.</param>
    /// <param name="saves">The folder standing for the applet's directory: its save, <see cref="RushMarineGame.SaveFile"/>.</param>
    /// <param name="width">The screen the phone tells the game it has, across: the phone's own <see cref="RushMarineGame.Width"/>,
    /// or a wider one (the game lays its screens out from the size it reads, 0x12FEC-0x13014).</param>
    /// <param name="height">That screen's lines.</param>
    /// <param name="speed">The phone's clock against the session's, in tenths (one it <see cref="Takes"/>): 10 the phone's own.</param>
    /// <param name="fullWidth">The width the options' FULL SCREEN lays the game out for (<see cref="RushMarineOptions"/>).</param>
    /// <param name="damage">What a hit's damage on Mega Man is multiplied by at the start (<see cref="DamageFactors"/>).</param>
    /// <param name="deathOnTouch">Whether solid terrain kills Mega Man as he touches it, at the start.</param>
    /// <param name="soundOn">The game starts as if its "Enable Sound?" had been answered YES, never showing it.</param>
    public RushMarineSim(string files, string saves, ushort width = RushMarineGame.Width, ushort height = RushMarineGame.Height, int speed = 10,
        ushort fullWidth = RushMarineGame.WidestWidth, int damage = 1, bool deathOnTouch = false, bool soundOn = false)
    {
        if (fullWidth < RushMarineGame.Width || fullWidth > RushMarineGame.WidestWidth)
            throw new ArgumentOutOfRangeException(nameof(fullWidth), fullWidth, $"a full screen is {RushMarineGame.Width} to {RushMarineGame.WidestWidth} wide");
        _startWidth = width;
        if (!Takes(speed)) throw new ArgumentOutOfRangeException(nameof(speed), speed, $"a speed is one of {string.Join(", ", Speeds.Concat(RecordedSpeeds).Order())} tenths");
        if (!DamageFactors.Contains(damage)) throw new ArgumentOutOfRangeException(nameof(damage), damage, $"a damage factor is one of {string.Join(", ", DamageFactors)}");
        (_speed, _damage, _deathOnTouch, _soundOn) = (speed, damage, deathOnTouch, soundOn);
        string mod = Path.Combine(files, RushMarineGame.ModFile), bar = Path.Combine(files, RushMarineGame.BarFile);
        foreach (string path in new[] { mod, bar })
            if (!File.Exists(path))
                throw new FileNotFoundException($"no {Path.GetFileName(path)} in {files}: put the player's Mega Man: Rush Marine 1.0.7 (LG AX8600, 176x220) there, its {RushMarineGame.ModFile} and {RushMarineGame.BarFile}", path);
        Log.Info("rushmarine:start", new { width, height, speed, damage, deathOnTouch, soundOn, mod, modBytes = new FileInfo(mod).Length, bar, barBytes = new FileInfo(bar).Length, saves, save = File.Exists(Path.Combine(saves, RushMarineGame.SaveFile)) });
        var module = BrewModule.Load(mod);
        _runtime = BrewRuntime.Over(module, width, height);
        _runtime.AddResourceFile(RushMarineGame.BarFile, BrewResourceFile.Load(bar));
        _runtime.UseFolder(saves);
        // a run started on a wide screen is on its full screen, that wide
        bool startsFull = width != RushMarineGame.Width;
        _options = new RushMarineOptions(_runtime, startsFull ? width : fullWidth, speed, startsFull, DamageFactors.ToList().IndexOf(damage), deathOnTouch, soundOn);
        Weapons = new RushMarineWeapons(_runtime);
        Movement = new RushMarineMovement(_runtime);
        _progress = new RushMarineProgress(_runtime);
        Halts(() => _runtime.Launch(RushMarineGame.ClassId, RushMarineGame.MaxInstructions), "launch");
        Log.Info("rushmarine:launched", new { applet = $"0x{_runtime.Applet:x8}", instructions = module.Cpu.Instructions, updates = _runtime.Updates, timers = _runtime.Timers.Pending.Count });
    }

    /// <summary>The run's name, as its replay records it: <see cref="SimName"/>, then what it started with that is not
    /// the phone's: the screen's width (<c>-w391</c>), the speed (<c>-s14</c>), the FULL SCREEN's width (<c>-f352</c>;
    /// ), the damage factor (<c>-d2</c>, 0 for instant death), death on collision (<c>-c</c>) and
    /// "Enable Sound?" answered YES (<c>-y</c>).</summary>
    public string Name => NameOf(_startWidth, _speed, _options.FullWidth, _damage, _deathOnTouch, _soundOn);

    /// <summary>The name of a run on a screen <paramref name="width"/> wide at <paramref name="speed"/> tenths, its
    /// hits' damage times <paramref name="damage"/> (<see cref="DamageFactors"/>).</summary>
    public static string NameOf(ushort width, int speed, ushort fullWidth = RushMarineGame.WidestWidth, int damage = 1, bool deathOnTouch = false, bool soundOn = false) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{SimName}{(width == RushMarineGame.Width ? "" : $"-w{width}")}{(speed == Speeds[0] ? "" : $"-s{speed}")}{(fullWidth == RushMarineGame.WidestWidth ? "" : $"-f{fullWidth}")}{(damage == DamageFactors[0] ? "" : $"-d{damage}")}{(deathOnTouch ? "-c" : "")}{(soundOn ? "-y" : "")}");

    /// <summary>What a recorded name says its run started with, or null when it is no run of this game's.</summary>
    public static (ushort Width, int Speed, ushort FullWidth, int Damage, bool DeathOnTouch, bool SoundOn)? ParseName(string recorded)
    {
        if (!recorded.StartsWith(SimName, StringComparison.Ordinal)) return null;
        string rest = recorded[SimName.Length..];
        // the number after a mark, taken off the rest; `without` where the mark is not next; null: a mark and no number
        int? Number(string mark, int without)
        {
            if (!rest.StartsWith(mark, StringComparison.Ordinal)) return without;
            int end = mark.Length;
            while (end < rest.Length && char.IsAsciiDigit(rest[end])) end++;
            if (!int.TryParse(rest.AsSpan(mark.Length, end - mark.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number)) return null;
            rest = rest[end..];
            return number;
        }
        bool Flag(string mark)
        {
            if (!rest.StartsWith(mark, StringComparison.Ordinal)) return false;
            rest = rest[mark.Length..];
            return true;
        }
        static bool Fits(int w) => w >= RushMarineGame.Width && w <= RushMarineGame.WidestWidth;
        if (Number("-w", RushMarineGame.Width) is not { } width || !Fits(width)) return null;
        if (Number("-s", Speeds[0]) is not { } speed || !Takes(speed)) return null;
        if (Number("-f", RushMarineGame.WidestWidth) is not { } fullWidth || !Fits(fullWidth)) return null;
        if (Number("-d", DamageFactors[0]) is not { } damage || !DamageFactors.Contains(damage)) return null;
        bool deathOnTouch = Flag("-c"), soundOn = Flag("-y");
        return rest.Length == 0 ? ((ushort)width, speed, (ushort)fullWidth, damage, deathOnTouch, soundOn) : null;
    }

    // 2: AVK_0 joined the pad's keys, so each held key's bit moved up one
    // 3: a playing medium's song clock joined the hash
    // 4: what Start presses while down joined the hash
    // 5: what Circle presses while down and the directions' reading joined the hash
    // 6: the options' screen and speed joined the hash
    // 7: the buttons held in the play, the buster's wait and the weapon wheel joined the hash
    // 8: the damage factor, death on collision and the media's clock joined the hash
    // still 8 with the speeds of an earlier change: the speed is hashed as before (Hashed). A run recorded with an
    // older speed that opened OPTIONS may diverge, the SPEED row's strings in the heap being others now
    // still 8 where DEATH ON COLLISION came to mean solid terrain: the fields are the same. A run
    // recorded with it on before that (-c, or the row turned on) may diverge, and its replay says so
    public int HashFormat => 8;

    /// <summary>The buster's button and the weapon wheel.</summary>
    public RushMarineWeapons Weapons { get; }

    /// <summary>The left stick's tilt as the submarine's speed.</summary>
    public RushMarineMovement Movement { get; }

    /// <summary>The runtime the applet runs on.</summary>
    public BrewRuntime Runtime => _runtime;

    /// <summary>The screen at the applet's last IDisplay_Update, 565 pixels row by row (empty before the first).</summary>
    public ushort[] Frame => _runtime.Frame;

    /// <summary>Whether the game's ORIENTATION is ROTATED (its byte <see cref="RushMarineGame.Rotated"/>): the screen is
    /// then shown turned (<see cref="RushMarineGame.Landscape"/>) and the pad's directions with it.</summary>
    public bool Rotated => _runtime.Applet != 0 && _runtime.Module.Cpu.Mem.Read8(_runtime.Applet + RushMarineGame.Rotated) == 1;

    /// <summary>How many times the applet updated the screen: a new count, a new picture.</summary>
    public long Updates => _runtime.Updates;

    /// <summary>The ticks stepped.</summary>
    public long Ticks => _ticks;

    /// <summary>The milliseconds of the phone's clock tick <paramref name="tick"/> (from 0) runs: the clock stands at
    /// <c>tick × 1000 / 60</c> ms, rounded down, at each tick's start, so a tick runs 16 or 17 ms and every 60 ticks
    /// exactly one second (docs/invented-values.md, "The run").</summary>
    /// <param name="speed">The clock's speed in tenths (one a run <see cref="Takes"/>): the clock then stands at
    /// <c>tick × 100 × speed / 60</c> ms, so at 12 every 60 ticks run 1200 ms.</param>
    public static uint MillisecondsOf(long tick, int speed = 10) =>
        (uint)((tick + 1) * 100 * speed / TicksPerSecond - tick * 100 * speed / TicksPerSecond);

    /// <summary>The speeds the options offer, in tenths of the phone's clock (
    /// docs/invented-values.md, "The run"). The songs keep their own tempo at each (<see cref="BrewRuntime.MediaTimeMs"/>).</summary>
    public static IReadOnlyList<int> Speeds { get; } = [10, 15, 20, 25, 30];

    /// <summary>The speeds offered before an earlier change and no longer: a run recorded at one still starts and
    /// replays at it.</summary>
    public static IReadOnlyList<int> RecordedSpeeds { get; } = [12, 14, 16, 18];

    /// <summary>Whether a run can start at <paramref name="speed"/> tenths.</summary>
    public static bool Takes(int speed) => Speeds.Contains(speed) || RecordedSpeeds.Contains(speed);

    /// <summary>The values of the SPEED row in a run started at <paramref name="start"/> tenths: <see cref="Speeds"/>,
    /// and among them in its order a start no longer offered, so left and right from it reach the offered values on
    /// each side (docs/invented-values.md, "The options").</summary>
    public static IReadOnlyList<int> RowSpeeds(int start) => [.. Speeds.Append(start).Distinct().Order()];

    // the speed as the hash takes it: the even ones by the place they had before an earlier change (12 is 1, 20 is 5;
    // 30 is 10), so a run recorded then keeps its hashes; 15 and 25, which no such run has, as they are
    static int Hashed(int speed) => speed % 2 == 0 ? (speed - 10) / 2 : speed;

    /// <summary>The damage factor by which any hit kills.</summary>
    public const int InstantDeath = 0;

    /// <summary>What a hit's damage on Mega Man is multiplied by (docs/invented-values.md, "The
    /// options"): the game's own first, <see cref="InstantDeath"/> last.</summary>
    public static IReadOnlyList<int> DamageFactors { get; } = [1, 2, 3, InstantDeath];

    /// <summary>The run's speed now, in tenths: the one it started with until the options' SPEED row names another
    /// (<see cref="RushMarineOptions"/>).</summary>
    public int Speed => _options.Speed;

    /// <summary>The options the phone's side adds to the game's own screen, and the screen they chose.</summary>
    public RushMarineOptions Options => _options;

    /// <summary>What a hit's damage is multiplied by now, of <see cref="DamageFactors"/>: the one the run started with
    /// until the options' DAMAGE row names another.</summary>
    public int Damage => DamageFactors[_options.DamageIndex];

    readonly int _speed, _damage;
    readonly bool _deathOnTouch, _soundOn;
    readonly ushort _startWidth;
    readonly RushMarineOptions _options;

    /// <summary>The instructions for each update of the screen past which a step is recorded as long
    /// (<c>rushmarine:long_step</c>), a step with no update counted as one: a step of the title's idle screen runs far
    /// fewer. By the update, since a faster clock holds up to three in a tick
    /// </summary>
    public const long LongStep = 2_000_000;

    /// <summary>The game closed itself: it called the shell's CloseApplet, its back key on the
    /// title or its EXIT (docs/findings, "The game closes itself"), and was told to stop at the end of that tick, its
    /// save written. No code of its runs in a tick after that one; the app leaves the run.</summary>
    public bool Closed { get; private set; }

    public void Step(uint input)
    {
        if (Closed)
        {
            _ticks++;
            return;
        }
        bool play = (short)_runtime.Module.Cpu.Mem.Read16(_runtime.Applet + RushMarineGame.ScreenState) == RushMarineGame.ScreenPlay;
        input = Movement.Read(play, input);
        // Start pauses: it presses CLR when it goes down in the play (the screen state +0x474 at 3, where the back
        // key's routine 0x17F14 opens the pause menu), SELECT on every other screen, PAUSED's RESUME included; a hold
        // keeps its key, or the pause it opened would take the held Start as SELECT and close at once
        if ((input & (uint)Buttons.Start) == 0) _start = StartKey.Up;
        else if (_start == StartKey.Up)
        {
            short screen = (short)_runtime.Module.Cpu.Mem.Read16(_runtime.Applet + RushMarineGame.ScreenState);
            _start = screen == RushMarineGame.ScreenPlay ? StartKey.Back : StartKey.Select;
            Log.Debug("rushmarine:start_key", new { tick = _ticks, screen, presses = _start.ToString() });
        }
        // Circle leaves a menu: CLR when it goes down on any screen but the play, where CLR pauses and Start has it
        if ((input & (uint)Buttons.Circle) == 0) _circle = CircleKey.Up;
        else if (_circle == CircleKey.Up)
        {
            short shown = (short)_runtime.Module.Cpu.Mem.Read16(_runtime.Applet + RushMarineGame.ScreenState);
            _circle = shown == RushMarineGame.ScreenPlay ? CircleKey.Nothing : CircleKey.Back;
            Log.Debug("rushmarine:circle_key", new { tick = _ticks, screen = shown, presses = _circle.ToString() });
        }
        // the options turn the screen on a press of right or left: that button, still down, would become another key
        // under the turned reading, a press the player never made (the maintainer's run: SOUND went off with it)
        if ((input & Directions) == 0 && _turned != Rotated)
        {
            _turned = Rotated;
            Log.Debug("rushmarine:pad_turned", new { tick = _ticks, turned = _turned });
        }
        // Cross, Square and Triangle mean one thing in the play and another in the menus: each keeps the one it went
        // down with, so the Cross that starts a level does not turn auto-fire on, nor a held Square fire
        uint face = input & RushMarinePad.PlayButtons, pressed = face & ~_face;
        _faceInPlay = (_faceInPlay & face) | (play ? pressed : 0);
        _face = face;
        if (pressed != 0) Log.Debug("rushmarine:face", new { tick = _ticks, play, pressed, inPlay = _faceInPlay });
        if (play && (pressed & (uint)Buttons.B) != 0) Weapons.FireBuster();
        int? weapon = Weapons.Read(play, input);
        int held = RushMarinePad.Held(input, _start == StartKey.Back, _turned, _circle == CircleKey.Back, _faceInPlay);
        long before = _runtime.Module.Cpu.Instructions;
        long updates = _runtime.Updates;
        Halts(() =>
        {
            // the weapon the wheel chose, before the keys, so a shot pressed with it is that weapon's
            if (weapon is { } chosen) Weapons.Set(chosen, _ticks);
            var keys = RushMarinePad.Keys;
            // the keys let go first, then the ones pressed, each in the pad's order
            for (int k = 0; k < keys.Count; k++)
                if ((_held & 1 << k) != 0 && (held & 1 << k) == 0) _runtime.ReleaseKey(keys[k], RushMarineGame.MaxInstructions);
            for (int k = 0; k < keys.Count; k++)
                if ((_held & 1 << k) == 0 && (held & 1 << k) != 0) _runtime.PressKey(keys[k], RushMarineGame.MaxInstructions);
            _held = held;
            // the speed is the game's alone: its songs run a tick's own milliseconds
            _runtime.RunFor(MillisecondsOf(_ticks, Speed), RushMarineGame.MaxInstructions, MillisecondsOf(_ticks));
            return 0u;
        }, "step");
        // a long step, by the applet's own work: its instructions, to set against the step's time in perf:hitch
        long ran = _runtime.Module.Cpu.Instructions - before;
        long drawn = _runtime.Updates - updates;
        if (ran >= LongStep * Math.Max(1, drawn))
            Log.Info("rushmarine:long_step", new { tick = _ticks, instructions = ran, updates = drawn, clock = _runtime.UpTimeMs, timers = _runtime.Timers.Pending.Count });
        _options.ReadRows(_ticks);
        if (_runtime.CloseAsked)
        {
            Closed = true;
            Log.Info("rushmarine:closed", new { tick = _ticks, clock = _runtime.UpTimeMs });
            Stop();
        }
        _ticks++;
    }

    /// <summary>The applet told to stop as the phone does when it closes it (EVT_APP_STOP: the game writes its save,
    /// 0x183F8); a halt there is logged, never thrown, the run being over. Once: a game that closed itself
    /// (<see cref="Closed"/>) was told already when the app ends its run.</summary>
    public void Stop()
    {
        if (_stopped)
        {
            Log.Info("rushmarine:stop_skipped", new { tick = _ticks, why = Closed ? "the game closed itself" : "already stopped" });
            return;
        }
        _stopped = true;
        // a halt stopped the applet inside a call: it is told nothing more, its save dealt with at the halt (Halts)
        if (_halted)
        {
            Log.Info("rushmarine:stop_skipped", new { tick = _ticks, why = "the run halted, its save dealt with then" });
            return;
        }
        try
        {
            bool handled = _runtime.SendEvent(BrewRuntime.EventAppStop, 0, 0, RushMarineGame.MaxInstructions);
            Log.Info("rushmarine:stop", new { handled, tick = _ticks, clock = _runtime.UpTimeMs });
        }
        catch (Exception e) when (e is BrewCall or BrewRefusal or ArmHalt or InvalidOperationException)
        {
            Log.Error("rushmarine:stop_halt", e, HaltRecord(e));
        }
    }

    public ulong StateHash()
    {
        var h = new StateHasher();
        h = h.Add(_ticks).Add(_held).Add((int)_start).Add((int)_circle).Add(_turned ? 1 : 0).Add((int)_options.Mode).Add(Hashed(Speed))
            .Add((int)_face).Add((int)_faceInPlay).Add(Weapons.StateBits)
            .Add(_options.DamageIndex).Add(_options.DeathOnTouch ? 1 : 0);
        _runtime.Hash(ref h);
        // only once closed, so the hashes of the runs recorded before keep their values
        if (Closed) h = h.Add(1);
        return h.Value;
    }

    public object Snapshot() => new { ticks = _ticks, held = _held, start = _start.ToString(), circle = _circle.ToString(), turned = _turned, face = _face, faceInPlay = _faceInPlay, weapons = Weapons.StateBits, weapon = Weapons.Weapon, screen = _options.Mode.ToString(), speed = Speed, damage = Damage, deathOnTouch = _options.DeathOnTouch, closed = Closed, runtime = _runtime.Snapshot() };

    // a halt's record: what stopped, where the CPU was and its last instructions, the clock
    object HaltRecord(Exception e) => new
    {
        tick = _ticks,
        halt = e.GetType().Name,
        message = e.Message,
        call = e is BrewCall call ? $"{call.Table}[{call.Slot}] from 0x{call.ReturnAddress:x8}" : null,
        clock = _runtime.UpTimeMs,
        instructions = _runtime.Module.Cpu.Instructions,
        recent = _runtime.Module.Cpu.RecentTrace(),
        cpu = _runtime.Module.RegistersAndStack(),
    };

    void Halts(Func<uint> run, string during)
    {
        try
        {
            run();
        }
        catch (Exception e) when (e is BrewCall or BrewRefusal or ArmHalt or InvalidOperationException)
        {
            _halted = true;
            Log.Error($"rushmarine:halt_{during}", e, HaltRecord(e));
            // after the record, which names the registers the halt left
            _progress.SaveAtHalt(_ticks);
            throw;
        }
    }
}
