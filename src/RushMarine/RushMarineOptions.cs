using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The options the game's OPTIONS screens gain (the maintainer: a "full screen" mode "right after
/// rotated in the menu", and a speed option; more speeds, a damage factor, death on collision),
/// with no byte of the game's code changed: the screen's rows are records the game's own code reads (docs/findings, "The
/// options' rows"), so the phone's side writes them as the game finishes setting the screen up, and the game moves
/// through them, draws them and turns its screen with its own routines.
/// <list type="bullet">
/// <item>ORIENTATION takes a third value, FULL SCREEN: the standard screen, as wide as <see cref="FullWidth"/>. The
/// game's turn 0x1815C swaps its width and height, makes its offscreen picture again and flips its rotated byte, so
/// each move is that turn run from the fields that land it on the screen wanted (<see cref="Turn"/>).</item>
/// <item>A row SPEED after ORIENTATION: its cursor is the phone's clock's speed (<see cref="Speed"/>).</item>
/// <item>A row DAMAGE after SPEED: what a hit's damage on Mega Man is multiplied by (<see cref="DamageIndex"/>,
/// <see cref="Hit"/>).</item>
/// <item>A row DEATH ON COLLISION after DAMAGE: whether solid terrain kills him as he touches it
/// (<see cref="DeathOnTouch"/>, <see cref="Walked"/>).</item>
/// </list>
/// It also answers the game's first question, "Enable Sound?", with YES for a run that asks it
/// (<see cref="AnswerSound"/>). The values are in docs/invented-values.md, "The options".
/// </summary>
public sealed class RushMarineOptions
{
    /// <summary>The screen the game is laid out for.</summary>
    public enum ScreenMode { Standard, Rotated, Full }

    static Core.Log.Logger Log => Core.Log.Log.For(RushMarineGame.Game);

    /// <summary>The instructions the phone's side steps in at, and the words they are in 1.0.7. The game has two
    /// OPTIONS screens: the title's (menu 2, set up at 0x1584C-0x158E0: SOUND, ORIENTATION, Clear Data, BACK) and the
    /// pause's (menu 16, 0x157C8-0x15848: SOUND, ORIENTATION, BACK). For each, the branch that ends its set-up, and
    /// the first instruction of its check of the ORIENTATION cursor against the rotated byte (0x1731C, 0x172D4),
    /// which every tick of its input reaches.</summary>
    public const uint SetUpEnd = 0x15848, SetUpEndWord = 0xEA000101, TurnCheck = 0x172D4, TurnCheckWord = 0xE5D4E4AC;
    public const uint TitleSetUpEnd = 0x158E0, TitleSetUpEndWord = 0xEA0000DB, TitleTurnCheck = 0x1731C, TitleTurnCheckWord = 0xE5D4E4AC;

    /// <summary>In Mega Man's damage routine 0x8FC4, <c>sub r1, r1, r6</c>: his health (+0x10C) in r1, less the hit's
    /// damage in r6, stored at 0x9044. It is reached only by a hit that counts (more than 0, not within 1500 ms of the
    /// last, not while dying: 0x8FE0-0x9028), and lr still holds the routine's return there.</summary>
    public const uint HitTaken = 0x9038, HitTakenWord = 0xE0411006;

    /// <summary>The five calls of the damage routine, by which a hit's record names what hit: a shot of an enemy's (in
    /// the shots' loop 0x1EA4, the shot in r2); a blast (0x87B0, what lies in a box around a point); the body of the enemy
    /// of kind 46, which blows up on it; the body of any other enemy (0x22064-0x22128, its box on Mega Man's, its damage
    /// by kind at 0x268C9); the scenery that stops him while the screen pushes him on (0x23690-0x2381C).</summary>
    public const uint ShotHits = 0x3A0C, BlastHits = 0x88E4, Body46Hits = 0x1C8F4, BodyHits = 0x22128, SceneryHits = 0x2381C;

    /// <summary>In the walls' routine 0x12478, which answers how much of a way is free of solid tiles, the check after each
    /// of its two scans of the tiles the box would enter, <c>cmp r8, #0</c>: across (0x12A30) and up and down (0x12D90). r8
    /// is the pixels free before the nearest solid tile (a tile whose byte in the table A+0x650 is not 0, 0x12844 and
    /// 0x12BD4), or -1 when the scan met none; r11 is the applet, and the routine's return lies 0x84 up the stack. The
    /// level's own ends are cut off before the scans (0x12538-0x125F8, 0x12630-0x12694) and never come here as a
    /// tile.</summary>
    public const uint ScannedAcross = 0x12A30, ScannedUp = 0x12D90, ScannedWord = 0xE3580000;

    /// <summary>The play's two calls of the walls' routine for the submarine's own step, across (its way there the velocity's,
    /// or the screen's push at its left edge) and up or down; and the instruction each returns to, r0 and r1 the free way:
    /// <c>str r0, [sp, #0x40]</c> and <c>mov r3, r1</c>. The play's two other calls (0x23714, 0x237C0) try places he is not
    /// at, 24 pixels up and down, for a way out of a crush.</summary>
    public const uint StepAcross = 0x2368C, StepUp = 0x23DEC, WalkedAcross = 0x23690, WalkedAcrossWord = 0xE58D0040, WalkedUp = 0x23DF0, WalkedUpWord = 0xE1A03001;

    /// <summary>Mega Man's damage routine (r0 the applet, r1 the damage, r2 the shot or 0) and its check of the 1500 ms since
    /// his last hit: <c>bge 0x91E0</c>, out, over <see cref="PastSpared"/>, the hit.</summary>
    public const uint TakeHit = 0x8FC4, Spared = 0x9028, SparedWord = 0xAA00006C, PastSpared = 0x902C;

    /// <summary>In the game's init, the instruction after the two calls that show "Enable Sound?" (0x13474: menu 19
    /// set up by 0x1537C; 0x13480: the screen state 2 by 0x14F04): <c>mov r0, r4</c>, r4 the applet.</summary>
    public const uint SoundAsked = 0x13484, SoundAskedWord = 0xE1A00004;

    // the menus' set-up (r0 the applet, r1 the menu) and the screen state's setter (r0 the applet, r1 the state)
    const uint OpenMenu = 0x1537C, SetScreen = 0x14F04;

    // every instruction stepped in at, and the two calls of the walls' routine told apart by their return, with its word
    static readonly (uint Offset, uint Word)[] Read =
    [
        (SetUpEnd, SetUpEndWord), (TurnCheck, TurnCheckWord), (TitleSetUpEnd, TitleSetUpEndWord), (TitleTurnCheck, TitleTurnCheckWord),
        (HitTaken, HitTakenWord), (Spared, SparedWord), (ScannedAcross, ScannedWord), (ScannedUp, ScannedWord),
        (WalkedAcross, WalkedAcrossWord), (WalkedUp, WalkedUpWord), (SoundAsked, SoundAskedWord),
        (StepAcross, 0xEBFFBB79), (StepUp, 0xEBFFB9A1),
    ];

    // the applet's fields (docs/findings): the rows' count and their 56-byte records (a row's count of values, its
    // label, the screen SELECT goes to, its cursor; its values' strings lie from 0x678 + 56 × row), the text every
    // string is an offset into, the screen's width and height, the menu shown
    const uint Rows = 0xE20, Records = 0x6A0, RecordBytes = 56, Label = 4, Target = 8, Cursor = 0xC, Values = 0x678;
    const uint Text = 0x41C, Width = 0x488, Height = 0x48C, Menu = 0x414;
    // Mega Man's health, a halfword; the walls' routine's return in its frame; in the play's frame, its second argument, 0
    // while the player holds Mega Man (docs/findings, "The submarine's movement")
    const uint Health = 0x10C, WallsReturn = 0x84, NotHeld = 0xB0;
    const int PauseOptionsMenu = 16, TitleOptionsMenu = 2, SoundMenu = 19, PauseRows = 3, TitleRows = 4, RowOrientation = 1;

    // where the rows of ours go: after SOUND and ORIENTATION, in the order of _added
    const int FirstAdded = 2;

    // "Enable Sound?": the target byte of the menus' second row, the menu YES goes to (0x176A8); the sound byte and the
    // one written with it (0x176C0-0x176C4); the screen state it leaves for (0x176E8)
    const uint SoundYesMenu = 0x6E0, SoundOn = 0xF89, SoundOnToo = 0xF8A, ScreenLogo = 1;

    // a row of ours: its label, its values and the one chosen; their strings in the heap once an OPTIONS screen opened
    sealed class AddedRow(string label, IReadOnlyList<string> values, int chosen)
    {
        public string Label { get; } = label;
        public IReadOnlyList<string> Values { get; } = values;
        public int Chosen { get; set; } = chosen;
        public uint LabelText { get; set; }
        public uint[] ValueTexts { get; } = new uint[values.Count];
    }

    readonly BrewRuntime _runtime;
    readonly AddedRow _speed, _damage, _touch;
    readonly AddedRow[] _added;
    // the speeds the SPEED row offers this run, in tenths, in its values' order
    readonly IReadOnlyList<int> _speeds;
    uint _fullText;
    // how many of the two calls that answer "Enable Sound?" were made
    int _soundCalls;
    // the walls' routine met a solid tile in the submarine's own way: set in it, taken where it returns
    bool _terrainMet;
    // the free way (r0, r1) the walls' routine answered, kept over the call of the damage routine terrain makes. Both live
    // inside one step of the play, so neither is state a tick leaves
    (uint Low, uint High)? _killing;

    /// <summary>The screen the game is laid out for.</summary>
    public ScreenMode Mode { get; private set; }

    /// <summary>The speed chosen, in tenths of the phone's clock.</summary>
    public int Speed => _speeds[_speed.Chosen];

    /// <summary>What a hit's damage on Mega Man is multiplied by, an index of <see cref="RushMarineSim.DamageFactors"/>.</summary>
    public int DamageIndex => _damage.Chosen;

    /// <summary>Whether solid terrain kills Mega Man as he touches it (<see cref="Walked"/>).</summary>
    public bool DeathOnTouch => _touch.Chosen == 1;

    /// <summary>The last hit that counted: the call that made it (one of the five, or <see cref="StepAcross"/> or
    /// <see cref="StepUp"/>, the terrain), the health before it, the game's damage and what was taken. For a report: the run
    /// reads nothing from it.</summary>
    public (uint Call, int Health, int Damage, int Taken)? LastHit { get; private set; }

    /// <summary>The full screen's width.</summary>
    public ushort FullWidth { get; }

    /// <summary>Whether the game's code is the one the steps were read in: without them the OPTIONS screens are the
    /// game's own, a hit's damage too, and "Enable Sound?" is asked.</summary>
    public bool Installed { get; }

    /// <param name="speed">The run's speed at its start, in tenths: the SPEED row's values are
    /// <see cref="RushMarineSim.RowSpeeds"/> of it.</param>
    /// <param name="startsFull">The run starts on a screen <paramref name="fullWidth"/> wide: the full screen.</param>
    /// <param name="soundOn">"Enable Sound?" is answered YES in the game's init, never shown.</param>
    public RushMarineOptions(BrewRuntime runtime, ushort fullWidth, int speed, bool startsFull = false, int damageIndex = 0,
        bool deathOnTouch = false, bool soundOn = false)
    {
        _runtime = runtime;
        FullWidth = fullWidth;
        Mode = startsFull ? ScreenMode.Full : ScreenMode.Standard;
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        _speeds = RushMarineSim.RowSpeeds(speed);
        _speed = new AddedRow("SPEED:", [.. _speeds.Select(s => string.Create(invariant, $"{s / 10}.{s % 10}"))], _speeds.ToList().IndexOf(speed));
        _damage = new AddedRow("DAMAGE:", [.. RushMarineSim.DamageFactors.Select(f => f == RushMarineSim.InstantDeath ? "INSTANT DEATH" : f.ToString(invariant))], damageIndex);
        _touch = new AddedRow("DEATH ON COLLISION:", ["OFF", "ON"], deathOnTouch ? 1 : 0);
        _added = [_speed, _damage, _touch];
        var cpu = runtime.Module.Cpu;
        var other = Read.Where(r => cpu.Mem.Read32(BrewModule.Base + r.Offset) != r.Word).Select(r => $"0x{r.Offset:x}: 0x{cpu.Mem.Read32(BrewModule.Base + r.Offset):x8}").ToArray();
        Installed = other.Length == 0;
        Log.Info("rushmarine:options", new { installed = Installed, otherWords = other, fullWidth, speed, damageIndex, deathOnTouch, soundOn });
        if (!Installed) return;
        var routines = cpu.Routines ?? [];
        int cells = (int)(Read.Max(r => r.Offset) >> 2) + 1;
        if (routines.Length < cells) Array.Resize(ref routines, cells);
        routines[SetUpEnd >> 2] = c => SetUp(c, PauseRows);
        routines[TitleSetUpEnd >> 2] = c => SetUp(c, TitleRows);
        routines[TurnCheck >> 2] = Turn;
        routines[TitleTurnCheck >> 2] = Turn;
        routines[HitTaken >> 2] = Hit;
        routines[ScannedAcross >> 2] = Scanned;
        routines[ScannedUp >> 2] = Scanned;
        routines[WalkedAcross >> 2] = c => Walked(c, WalkedAcross);
        routines[WalkedUp >> 2] = c => Walked(c, WalkedUp);
        routines[Spared >> 2] = PassSpared;
        if (soundOn) routines[SoundAsked >> 2] = AnswerSound;
        cpu.RoutinesBase = BrewModule.Base;
        cpu.Routines = routines;
    }

    static uint Record(uint applet, int row) => applet + Records + RecordBytes * (uint)row;

    static uint Value(uint applet, int row, int value) => applet + Values + RecordBytes * (uint)row + 4 * (uint)value;

    // a string of ours, as the game's text holds its own: ended by '^'
    uint NewText(string text) => _runtime.HostBytes([.. System.Text.Encoding.ASCII.GetBytes(text), (byte)'^', 0]);

    /// <summary>
    /// At the end of an OPTIONS screen's set-up (0x15848, 0x158E0; r4 the applet): the game has written its
    /// <paramref name="rows"/> rows, SOUND, ORIENTATION and the rest (Clear Data on the title's, BACK). The rest's
    /// records, which hold no value, move down by our rows, ours take the third place and on with their values (ten a
    /// row at most: 40 bytes lie between a row's strings and its record) and the cursors chosen, and ORIENTATION counts
    /// three values, FULL SCREEN the third. Seven rows fit: the game's own pause list has eleven (0x159EC). The game
    /// writes its ORIENTATION cursor from its rotated byte every tick (0x16FD8-0x17008: 0 or 1), so on the full
    /// screen, where that byte is 0, the first value's string is FULL SCREEN and the third STANDARD. Answers false:
    /// the game's branch then runs.
    /// </summary>
    bool SetUp(ArmCpu cpu, int rows)
    {
        var mem = cpu.Mem;
        uint applet = cpu.R[4];
        if (applet != _runtime.Applet || mem.Read32(applet + Rows) != (uint)rows)
        {
            Log.Warn("rushmarine:options_rows", new { applet = $"0x{applet:x8}", rows = mem.Read32(applet + Rows), expected = rows, why = "not the rows read in the code: the screen stays the game's own" });
            return false;
        }
        uint text = mem.Read32(applet + Text);
        if (_fullText == 0)
        {
            _fullText = NewText("FULL SCREEN");
            foreach (var added in _added)
            {
                added.LabelText = NewText(added.Label);
                for (int v = 0; v < added.Values.Count; v++) added.ValueTexts[v] = NewText(added.Values[v]);
            }
        }
        uint orientation = Record(applet, RowOrientation);
        for (int row = rows - 1; row >= FirstAdded; row--)
        {
            uint from = Record(applet, row), to = Record(applet, row + _added.Length);
            for (uint field = 0; field <= Target; field += 4) mem.Write32(to + field, mem.Read32(from + field));
            mem.Write32(to + Cursor, 0);
        }
        for (int a = 0; a < _added.Length; a++)
        {
            var added = _added[a];
            uint record = Record(applet, FirstAdded + a);
            mem.Write32(record, (uint)added.Values.Count);
            mem.Write32(record + Label, added.LabelText - text);
            mem.Write8(record + Target, mem.Read8(orientation + Target));
            mem.Write32(record + Cursor, (uint)added.Chosen);
            for (int v = 0; v < added.Values.Count; v++) mem.Write32(Value(applet, FirstAdded + a, v), added.ValueTexts[v] - text);
        }
        mem.Write32(orientation, 3);
        uint standard = mem.Read32(Value(applet, RowOrientation, 0));
        mem.Write32(Value(applet, RowOrientation, 2), Mode == ScreenMode.Full ? standard : _fullText - text);
        if (Mode == ScreenMode.Full) mem.Write32(Value(applet, RowOrientation, 0), _fullText - text);
        mem.Write32(applet + Rows, (uint)(rows + _added.Length));
        return false;
    }

    /// <summary>
    /// At an options screen's check of the ORIENTATION cursor (0x172D4, 0x1731C; r4 the applet), reached each tick the options read
    /// their input: the cursor rests at the rotated byte (0 or 1), so another value is a press of left or right this
    /// tick. The values go STANDARD, ROTATED, FULL SCREEN and round. Between STANDARD and ROTATED the game's own
    /// check calls its turn. For the others the fields are first written so that the check calls the turn and the
    /// turn lands on the screen wanted: the turn swaps width and height and flips the rotated byte, so the full
    /// screen (width <see cref="FullWidth"/>, the byte 0) is reached from height <see cref="FullWidth"/> with the
    /// byte 1 and the cursor 0, the standard one likewise from height 176, and the rotated one from the standard
    /// screen's fields with the cursor 1. The phone's screen takes the size first. Answers false: the game's check
    /// then runs.
    /// </summary>
    bool Turn(ArmCpu cpu)
    {
        var mem = cpu.Mem;
        uint applet = cpu.R[4];
        if (applet != _runtime.Applet || mem.Read32(Record(applet, RowOrientation)) != 3) return false;
        uint cursor = mem.Read32(Record(applet, RowOrientation) + Cursor);
        byte rotated = mem.Read8(applet + RushMarineGame.Rotated);
        if (cursor == rotated || cursor > 2) return false;
        var from = Mode;
        // the value the cursor reached, as the screen shows them: on the full screen the first is FULL SCREEN, the
        // second STANDARD (its place after FULL SCREEN, rounding), the third ROTATED
        var to = Mode == ScreenMode.Full ? cursor == 1 ? ScreenMode.Standard : ScreenMode.Rotated
            : cursor == 2 ? ScreenMode.Full : cursor == 1 ? ScreenMode.Rotated : ScreenMode.Standard;
        if (from == ScreenMode.Full || to == ScreenMode.Full)
        {
            ushort wide = to == ScreenMode.Full ? FullWidth : RushMarineGame.Width;
            if (to == ScreenMode.Rotated)
            {
                // from the full screen: the standard screen's fields, the cursor on ROTATED
                mem.Write8(applet + RushMarineGame.Rotated, 0);
                mem.Write16(applet + Width, RushMarineGame.Width);
                mem.Write16(applet + Height, RushMarineGame.Height);
                mem.Write32(Record(applet, RowOrientation) + Cursor, 1);
            }
            else
            {
                mem.Write8(applet + RushMarineGame.Rotated, 1);
                mem.Write16(applet + Width, RushMarineGame.Height);
                mem.Write16(applet + Height, wide);
                mem.Write32(Record(applet, RowOrientation) + Cursor, 0);
            }
            _runtime.ResizeScreen(wide, RushMarineGame.Height);
        }
        Mode = to;
        Log.Info("rushmarine:screen_mode", new { from = from.ToString(), to = to.ToString(), width = _runtime.ScreenWidth, cursor, rotated });
        return false;
    }

    /// <summary>
    /// At the subtraction of a hit's damage from Mega Man's health (0x9038; r1 the health, r6 the damage, lr the
    /// return of the call that hit him): the damage is multiplied by the factor chosen, or takes the whole health at
    /// instant death. A multiplied damage takes no more than the health left, or than the game's own damage where that is
    /// more. Answers false: the subtraction then runs, and the game's own code finds the health at 0 and starts the death.
    /// </summary>
    bool Hit(ArmCpu cpu)
    {
        int factor = RushMarineSim.DamageFactors[DamageIndex];
        uint call = cpu.R[ArmCpu.Lr] - 4 - BrewModule.Base;
        int health = (short)cpu.R[1], damage = (int)cpu.R[6], most = Math.Max(damage, health);
        int taken = factor == RushMarineSim.InstantDeath ? most : Math.Min(damage * factor, most);
        cpu.R[6] = (uint)taken;
        LastHit = (call, health, damage, taken);
        Log.Debug("rushmarine:hit", new { call = $"0x{call:x}", by = HitBy(call), health, damage, factor, deathOnTouch = DeathOnTouch, taken });
        return false;
    }

    /// <summary>What a call of the damage routine hits with, for a record.</summary>
    public static string HitBy(uint call) => call switch
    {
        ShotHits => "a shot",
        BlastHits => "a blast",
        Body46Hits or BodyHits => "an enemy's body",
        SceneryHits => "the scenery's crush",
        StepAcross => "terrain, across",
        StepUp => "terrain, up or down",
        _ => "another call",
    };

    /// <summary>After a scan of the walls' routine (0x12A30, 0x12D90; r8 the free pixels before the nearest solid tile, -1
    /// with none; r11 the applet): with DEATH ON COLLISION on, whether the submarine's own step met one. The routine serves
    /// the enemies, the shots and the items too, so its return tells the two steps apart. Answers false: the scan's own check
    /// then runs.</summary>
    bool Scanned(ArmCpu cpu)
    {
        if (!DeathOnTouch || (int)cpu.R[8] < 0 || cpu.R[11] != _runtime.Applet) return false;
        uint call = cpu.Mem.Read32(cpu.R[ArmCpu.Sp] + WallsReturn) - 4 - BrewModule.Base;
        if (call is StepAcross or StepUp) _terrainMet = true;
        return false;
    }

    /// <summary>
    /// Where the walls' routine returns to the play's step (0x23690, 0x23DF0; r4 the applet, r0 and r1 the free way): a
    /// solid tile met in the submarine's way, while the player holds Mega Man, kills him by the game's own damage routine
    /// 0x8FC4 with his whole health for damage, as a last hit does: the health at 0, the dying time started and the hit's
    /// bytes written. The call returns to this same instruction, reached a second time with the free way put back, and the
    /// step goes on as the game's. The registers a call may change besides (r2, r3, r12, lr) are written again before they
    /// are read there.
    /// </summary>
    bool Walked(ArmCpu cpu, uint at)
    {
        if (_killing is { } way)
        {
            (cpu.R[0], cpu.R[1]) = way;
            _killing = null;
            return false;
        }
        bool met = _terrainMet;
        _terrainMet = false;
        var mem = cpu.Mem;
        uint applet = cpu.R[4];
        if (!met || applet != _runtime.Applet || mem.Read32(cpu.R[ArmCpu.Sp] + NotHeld) != 0) return false;
        int health = (short)mem.Read16(applet + Health);
        if (health <= 0) return false;
        Log.Info("rushmarine:terrain_death", new { at = $"0x{at:x}", across = at == WalkedAcross, health, x = mem.Read32(applet + 0xD0) / 256.0, y = mem.Read32(applet + 0xD8) / 256.0, clock = _runtime.UpTimeMs });
        _killing = (cpu.R[0], cpu.R[1]);
        (cpu.R[0], cpu.R[1], cpu.R[2]) = (applet, (uint)health, 0);
        cpu.R[ArmCpu.Lr] = BrewModule.Base + at;
        cpu.R[ArmCpu.Pc] = BrewModule.Base + TakeHit;
        return true;
    }

    /// <summary>At the damage routine's way out within 1500 ms of the last hit (0x9028): the terrain's hit goes on to
    /// 0x902C, any other takes the game's branch.</summary>
    bool PassSpared(ArmCpu cpu)
    {
        if (_killing is null) return false;
        cpu.R[ArmCpu.Pc] = BrewModule.Base + PastSpared;
        return true;
    }

    /// <summary>
    /// In the game's init, once "Enable Sound?" is set up and before it was ever drawn (0x13484; r4 the applet): the
    /// three things a YES there does (0x176A8-0x176F0), by the game's own routines and in its order: 0x1537C with the
    /// menu of the row's target byte, the bytes +0xF89 and +0xF8A set to 1, 0x14F04 with the screen state 1 (the logo).
    /// Each call returns to this same instruction, reached three times: two calls, then the init goes on. The
    /// registers a call may change (r0-r3, r12, lr) hold nothing there, right after the init's own call.
    /// </summary>
    bool AnswerSound(ArmCpu cpu)
    {
        var mem = cpu.Mem;
        uint applet = cpu.R[4];
        uint call, argument;
        if (_soundCalls == 0)
        {
            uint menu = mem.Read32(applet + Menu);
            if (menu != SoundMenu)
            {
                Log.Warn("rushmarine:sound_question", new { menu, expected = SoundMenu, why = "not the question read in the code: the game goes on as its own" });
                _soundCalls = 2;
                return false;
            }
            (call, argument) = (OpenMenu, mem.Read8(applet + SoundYesMenu));
        }
        else if (_soundCalls == 1)
        {
            mem.Write8(applet + SoundOn, 1);
            mem.Write8(applet + SoundOnToo, 1);
            (call, argument) = (SetScreen, ScreenLogo);
        }
        else return false;
        _soundCalls++;
        Log.Info("rushmarine:sound_answered", new { call = $"0x{call:x}", argument });
        (cpu.R[0], cpu.R[1]) = (applet, argument);
        cpu.R[ArmCpu.Lr] = BrewModule.Base + SoundAsked;
        cpu.R[ArmCpu.Pc] = BrewModule.Base + call;
        return true;
    }

    /// <summary>After a tick: our rows' cursors, while an OPTIONS screen shows them, are the values chosen.</summary>
    public void ReadRows(long tick)
    {
        if (!Installed || _runtime.Applet == 0) return;
        var mem = _runtime.Module.Cpu.Mem;
        uint applet = _runtime.Applet;
        uint menu = mem.Read32(applet + Menu);
        int rows = menu == PauseOptionsMenu ? PauseRows : menu == TitleOptionsMenu ? TitleRows : 0;
        if (rows == 0 || mem.Read32(applet + Rows) != (uint)(rows + _added.Length)) return;
        for (int a = 0; a < _added.Length; a++)
        {
            var added = _added[a];
            uint record = Record(applet, FirstAdded + a);
            if (mem.Read32(record) != (uint)added.Values.Count) continue;
            uint cursor = mem.Read32(record + Cursor);
            if (cursor == (uint)added.Chosen || cursor >= (uint)added.Values.Count) continue;
            Log.Info("rushmarine:option", new { tick, row = added.Label, from = added.Values[added.Chosen], to = added.Values[(int)cursor] });
            added.Chosen = (int)cursor;
        }
    }
}
