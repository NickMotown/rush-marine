using Core.Sim;
using Godot;

namespace Game;

/// <summary>
/// The pads' and keys' actions every shell shares (from <c>Controls</c>): the eight NES buttons as InputMap
/// actions with their default keys, the pads bound per connected device (the Sinden lightguns left out), and the reads
/// of what is held. Input goes through actions only (code.md "Input"): any keyboard or pad works, and bots bypass this
/// entirely by feeding masks to GameSession. The default bindings are built here in code, not in project.godot, so they
/// are readable and reviewable; an action already defined in project.godot wins. The main app's <c>Controls</c> adds
/// its own actions on these helpers; a part's standalone shell takes the buttons alone (<see cref="InstallAlone"/>).
/// </summary>
public static class InputActions
{
    /// <summary>The NES buttons: each one's action, its bit in the mask, its key and its pad button.</summary>
    public static readonly IReadOnlyList<(string Action, Buttons Bit, Key Key, JoyButton Pad)> Map =
    [
        ("left", Buttons.Left, Key.Left, JoyButton.DpadLeft),
        ("right", Buttons.Right, Key.Right, JoyButton.DpadRight),
        ("up", Buttons.Up, Key.Up, JoyButton.DpadUp),
        ("down", Buttons.Down, Key.Down, JoyButton.DpadDown),
        ("a", Buttons.A, Key.X, JoyButton.A),
        ("b", Buttons.B, Key.Z, JoyButton.X),
        ("start", Buttons.Start, Key.Enter, JoyButton.Start),
        ("select", Buttons.Select, Key.Shift, JoyButton.Back),
    ];

    /// <summary>The bug report's key (F8, feedback.md).</summary>
    public const string Report = "report";

    /// <summary>The way out: Esc on a keyboard (the main app's stage select; a standalone shell quits).</summary>
    public const string ToSelect = "to_select";

    /// <summary>
    /// Pads that never drive the game: the maintainer's Sinden lightguns register as
    /// pads and report D-pad Up held at rest (measured on the PC 2026-11-03:
    /// input:first_tick showed both with DpadUp and nobody playing).
    /// docs/decisions/2026-11-03-input-ignore-lightguns.md
    /// </summary>
    static readonly string[] IgnoredPadNames = ["Sinden"];

    // read at each call: a shell may touch this type before its log hub is installed (logging.md)
    static Core.Log.Logger Log => Core.Log.Log.For("input");

    static bool _watching;

    /// <summary>Adds <paramref name="action"/> (at <paramref name="deadzone"/>, else Godot's default) unless it is
    /// defined; with <paramref name="key"/>, bound to that physical key.</summary>
    public static void Define(string action, Key? key = null, float? deadzone = null)
    {
        if (InputMap.HasAction(GodotNames.Of(action))) return;
        if (deadzone is { } d) InputMap.AddAction(GodotNames.Of(action), deadzone: d);
        else InputMap.AddAction(GodotNames.Of(action));
        if (key is { } k) AddEvent(action, new InputEventKey { PhysicalKeycode = k });
    }

    /// <summary>The buttons' actions, each on its key (deadzone 0.5: a stick's half travel).</summary>
    public static void InstallButtons()
    {
        foreach (var (action, _, key, _) in Map) Define(action, key, 0.5f);
    }

    /// <summary>A part's standalone shell: the buttons, F8 and Esc, and the pads bound to the buttons alone; and the
    /// part's <paramref name="more"/> actions (mme-x-ios's Circle, shoulders and toggles: none for the others),
    /// each on its key and, when it has one, its pad button.</summary>
    public static void InstallAlone(params (string Action, Key Key, JoyButton? Pad)[] more)
    {
        InstallButtons();
        Define(Report, Key.F8);
        Define(ToSelect, Key.Escape);
        foreach (var (action, key, _) in more) Define(action, key, 0.5f);
        WatchPads(() => BindPads(Map.Select(m => m.Action).Concat(more.Where(m => m.Pad is not null).Select(m => m.Action)), device =>
        {
            BindButtons(device);
            foreach (var (action, _, pad) in more)
                if (pad is { } button) AddEvent(action, new InputEventJoypadButton { ButtonIndex = button, Device = device });
            BindStick(device);
        }));
    }

    /// <summary>Runs <paramref name="bind"/> now and whenever a pad connects or disconnects; once a process, later
    /// calls do nothing (the main app builds Main again on the way back to the stage select).</summary>
    public static void WatchPads(Action bind)
    {
        if (_watching) return;
        _watching = true;
        bind();
        Input.Singleton.JoyConnectionChanged += (device, connected) =>
        {
            Log.Info("input:pad_connection", new { device, connected, name = Input.GetJoyName((int)device) });
            bind();
        };
    }

    static bool Ignored(int device) => IgnoredPadNames.Any(n => Input.GetJoyName(device).Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Pad events are bound per connected device (a Godot event made without a device
    /// matches device 0 only, which on the PC was a lightgun), skipping ignored pads:
    /// every pad event of <paramref name="actions"/> erased, then <paramref name="bindDevice"/> for each pad that drives
    /// the game. Run again whenever a pad connects or disconnects (<see cref="WatchPads"/>).
    /// </summary>
    public static void BindPads(IEnumerable<string> actions, Action<int> bindDevice)
    {
        foreach (var action in actions)
        {
            // the array and each event's wrapper released here, not by the finalizer thread
            // Array<T> is no IDisposable: its backing Godot array is
            var events = InputMap.ActionGetEvents(GodotNames.Of(action));
            using var eventsBacking = (Godot.Collections.Array)events;
            foreach (var e in events)
            {
                if (e is InputEventJoypadButton or InputEventJoypadMotion) InputMap.ActionEraseEvent(GodotNames.Of(action), e);
                e.Dispose();
            }
        }
        var bound = new List<object>();
        foreach (var device in ConnectedPads())
        {
            if (Ignored(device)) { bound.Add(new { device, name = Input.GetJoyName(device), ignored = true }); continue; }
            bindDevice(device);
            bound.Add(new { device, name = Input.GetJoyName(device), ignored = false });
        }
        Log.Info("input:pads_bound", new { pads = bound });
    }

    /// <summary>The buttons' pad buttons on <paramref name="device"/>.</summary>
    public static void BindButtons(int device)
    {
        foreach (var (action, _, _, pad) in Map)
            AddEvent(action, new InputEventJoypadButton { ButtonIndex = pad, Device = device });
    }

    /// <summary>The left stick as the four directions on <paramref name="device"/>.</summary>
    public static void BindStick(int device)
    {
        AddAxis("left", device, JoyAxis.LeftX, -1);
        AddAxis("right", device, JoyAxis.LeftX, 1);
        AddAxis("up", device, JoyAxis.LeftY, -1);
        AddAxis("down", device, JoyAxis.LeftY, 1);
    }

    /// <summary>A stick's or a trigger's travel toward <paramref name="direction"/> on <paramref name="device"/>.</summary>
    public static void AddAxis(string action, int device, JoyAxis axis, float direction) =>
        AddEvent(action, new InputEventJoypadMotion { Axis = axis, AxisValue = direction, Device = device });

    /// <summary>Binds <paramref name="e"/> to <paramref name="action"/>. The InputMap keeps its own reference: the
    /// wrapper goes now, on the main thread, never to the finalizer.</summary>
    public static void AddEvent(string action, InputEvent e)
    {
        InputMap.ActionAddEvent(GodotNames.Of(action), e);
        e.Dispose();
    }

    /// <summary>The connected pads' ids, the Godot array they come in released at once.</summary>
    public static int[] ConnectedPads()
    {
        var pads = Input.GetConnectedJoypads();
        using var padsBacking = (Godot.Collections.Array)pads;   // Array<T> is no IDisposable: its backing array is
        return [.. pads];
    }

    // the driving pads, kept between pad connections. The input reads ask for them several times a tick, and
    // each ask enumerated the pads through the engine and asked each its name; the list is computed at the first ask and
    // again after each JoyConnectionChanged (Godot updates its pad list before it emits the signal)
    static int[]? _drivingPads;
    static bool _padsCacheWatched;

    /// <summary>The connected pads that drive the game: every one but the ignored lightguns (<see cref="BindPads"/>).
    /// Kept until a pad connects or disconnects: an array, so a loop over it allocates nothing; never modify it.</summary>
    public static int[] Pads()
    {
        if (!_padsCacheWatched)
        {
            _padsCacheWatched = true;
            Input.Singleton.JoyConnectionChanged += (_, _) => _drivingPads = null;
        }
        return _drivingPads ??= [.. ConnectedPads().Where(d => !Ignored(d))];
    }

    /// <summary>Whether <paramref name="button"/> is held on any pad that drives the game (<see cref="Pads"/>).</summary>
    public static bool AnyPadHeld(JoyButton button)
    {
        foreach (var device in Pads())
            if (Input.IsJoyButtonPressed(device, button)) return true;
        return false;
    }

    /// <summary>The right stick of the pads that drive the game, each axis -1..1 (y down), the pad pushed furthest.</summary>
    public static (float X, float Y) RightStick()
    {
        var best = (X: 0f, Y: 0f);
        foreach (var device in Pads())
        {
            var x = Input.GetJoyAxis(device, JoyAxis.RightX);
            var y = Input.GetJoyAxis(device, JoyAxis.RightY);
            if (x * x + y * y > best.X * best.X + best.Y * best.Y) best = (x, y);
        }
        return best;
    }

    /// <summary>The action is held: read through the run's one StringName for it (<see cref="GodotNames"/>).</summary>
    public static bool Held(string action) => Input.IsActionPressed(GodotNames.Of(action));

    /// <summary>The buttons held, as a mask's bits.</summary>
    public static uint HeldButtons()
    {
        uint mask = 0;
        foreach (var (action, bit, _, _) in Map)
            if (Held(action)) mask |= (uint)bit;
        return mask;
    }

    const uint Directions = (uint)(Buttons.Left | Buttons.Right | Buttons.Up | Buttons.Down);

    /// <summary>The four directions held on the keyboard and the d-pad, never the left stick (bound to them too,
    /// <see cref="BindStick"/>).</summary>
    public static uint StickFreeDirections()
    {
        uint held = 0;
        foreach (var (_, bit, key, pad) in Map)
            if (((uint)bit & Directions) != 0 && (Input.IsPhysicalKeyPressed(key) || AnyPadHeld(pad)))
                held |= (uint)bit;
        return held;
    }

    /// <summary>The left stick of the pads that drive the game, each axis -1..1 (y down), the pad pushed furthest.</summary>
    public static (float X, float Y) LeftStick()
    {
        var best = (X: 0f, Y: 0f);
        foreach (var device in Pads())
        {
            var x = Input.GetJoyAxis(device, JoyAxis.LeftX);
            var y = Input.GetJoyAxis(device, JoyAxis.LeftY);
            if (x * x + y * y > best.X * best.X + best.Y * best.Y) best = (x, y);
        }
        return best;
    }

    /// <summary>The left stick's tilt for a sim that reads it (<see cref="IAnalogueStick"/>), as the
    /// mask's <see cref="Buttons.StickField"/>: none while a direction is held on the d-pad or the keyboard, which play
    /// as without a stick.</summary>
    public static uint StickTilt(ISimulation? playing)
    {
        if (playing is not IAnalogueStick || StickFreeDirections() != 0) return 0;
        var (x, y) = LeftStick();
        return AnalogueStick.Bits(x, y);
    }

    /// <summary>The mask bits this event holds pressed (none for a release or a key's auto-repeat; a stick past its
    /// deadzone sends one per motion, which the caller drops while the bit is held): the input-latency meter times each
    /// press from here.</summary>
    public static uint PressedBits(InputEvent e)
    {
        if (e.IsEcho()) return 0;
        uint bits = 0;
        foreach (var (action, bit, _, _) in Map)
            if (e.IsActionPressed(GodotNames.Of(action))) bits |= (uint)bit;
        return bits;
    }

    /// <summary>
    /// What every connected pad holds right now: buttons down and axes past the
    /// action deadzone, per device id and name. Logged on the first tick so an input
    /// nobody pressed (a resting stick, a lightgun reporting as a pad) is named by
    /// its device in the run log, not guessed at from the replay's masks.
    /// </summary>
    public static object HeldByPads() => ConnectedPads().Select(id => new
    {
        id,
        name = Input.GetJoyName(id),
        buttons = Enum.GetValues<JoyButton>().Where(b => b >= 0 && b < JoyButton.Max && Input.IsJoyButtonPressed(id, b)).Select(b => b.ToString()).ToArray(),
        axes = Enum.GetValues<JoyAxis>().Where(a => a >= 0 && a < JoyAxis.Max && Math.Abs(Input.GetJoyAxis(id, a)) > 0.5f)
            .Select(a => $"{a}={Input.GetJoyAxis(id, a):0.00}").ToArray(),
    }).ToArray();
}
