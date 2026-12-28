using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The phone, as far as the applet has asked it so far: the calls whose meaning the applet's
/// own code shows, each answered here; any other call still stops the run as a <see cref="BrewCall"/>, the next one to
/// read. It loads the module, runs its entry, then asks the module for the applet as the phone does
/// (docs/findings/rushmarine-2026-12.md, "The start-up", "The module").
/// </summary>
public sealed partial class BrewRuntime
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    /// <summary>The helper table's allocation and its release: the start-up asks slot 26 for its module's bytes and
    /// tests the result for null (ENOMEMORY), the module's Release hands slot 27 the same pointer.</summary>
    public const int HelperMalloc = 26, HelperFree = 27;

    /// <summary>The helper table's GetUpTimeMS: the slot the init calls at 0x12FBC, named by the same table in mrpoid's
    /// <c>mr.h</c>, whose slots 26 and 27 are malloc and free as the code shows (docs/findings, "The helper table").</summary>
    public const int HelperGetUpTimeMs = 44;

    /// <summary>The helper table's GetRand(pDest, nSize) (AEEStdLib.h, slot 42): Rush Marine's every random byte comes
    /// from it, a pool of 256 refilled when its index wraps (0x12DD0-0x12E30).</summary>
    public const int HelperGetRand = 42;

    /// <summary>The helper table's SPRINTF(dest, format, ...) (AEEStdLib.h, slot 8 by mrpoid's <c>mr.h</c>): Rush
    /// Marine calls it at 0xCC18 with its text <c>x%i</c> and the lives, drawing the pause menu
    /// </summary>
    public const int HelperSprintf = 8;

    // GetRand's generator: SplitMix64 from the run's seed (docs/invented-values.md, "The runtime")
    ulong _random, _randomSeed;

    /// <summary>The seed GetRand's bytes come from; 0 unless the run sets another, so a run is a pure function of its
    /// inputs.</summary>
    public ulong RandomSeed
    {
        get => _randomSeed;
        set => _random = _randomSeed = value;
    }

    /// <summary>The shell's AddRef and Release: the start-up calls slot 0 with the shell it keeps, the module's
    /// Release calls slot 1 with it.</summary>
    public const int ShellAddRef = 0, ShellRelease = 1;

    /// <summary>The shell's CreateInstance: the applet's creation (0xA3C-0xB28) hands slot 2 the shell, a class id and
    /// the place for the result, and tests that place for null (docs/findings, "The module and the applet's
    /// creation").</summary>
    public const int ShellCreateInstance = 2;

    /// <summary>The shell's GetDeviceInfo: the game's init (0x12E6C) hands slot 4 the applet's +0x20, then reads its
    /// +0 and +2 as the screen's width and height (0x12FEC-0x13014: docs/findings, "The game's init").</summary>
    public const int ShellGetDeviceInfo = 4;

    /// <summary>The shell's CloseApplet(pIShell, bReturnToIdle) (the SDK's <c>AEEShell.h</c>: after CreateInstance 2,
    /// QueryClass, GetDeviceInfo 4 and StartApplet): Rush Marine calls slot 6 with 0 at each of its ways out
    /// (docs/findings, "The game closes itself").</summary>
    public const int ShellCloseApplet = 6;

    /// <summary>The applet asked the phone to close it (<see cref="ShellCloseApplet"/>). The call returns and the
    /// applet's code runs on to its own return; from there no timer or medium's event reaches it
    /// (<see cref="RunFor"/>), and who runs the phone sends it <see cref="EventAppStop"/>
    /// (docs/invented-values.md, "The runtime").</summary>
    public bool CloseAsked { get; private set; }

    /// <summary>The shell's FreeResData, LoadResDataEx and GetDeviceInfoEx (the SDK's <c>AEEShell.h</c>, the order the
    /// code's calls fit: docs/findings, "The resources and the ringer mode").</summary>
    public const int ShellFreeResData = 20, ShellLoadResDataEx = 41, ShellGetDeviceInfoEx = 44;

    /// <summary>GetDeviceInfoEx's item the init asks for: the SDK's <c>AEE_DEVICEITEM_MANNER_MODE</c>, a uint32.</summary>
    public const uint DeviceItemMannerMode = 24;

    /// <summary>The ringer mode answered: <c>AEE_MANNER_MODE_NORMAL</c> (docs/invented-values.md, "The runtime").</summary>
    public const uint MannerModeNormal = 0;

    /// <summary>LoadResDataEx's buffer that asks for the size alone.</summary>
    const uint SizeOnly = 0xFFFFFFFF;

    /// <summary>The display's class (the SDK's <c>AEECLSID_DISPLAY</c>, by wie-brew's <c>sdk.rs</c>): the applet's
    /// creation asks for it first (docs/findings, "The display").</summary>
    public const uint ClassDisplay = 0x01001001;

    /// <summary>Every object's AddRef and Release, the first two slots of each vtable.</summary>
    public const int ObjectAddRef = 0, ObjectRelease = 1;

    /// <summary>The display's GetDestination: the init's 0x3EE0 calls slot 15 and uses the result as a picture.</summary>
    public const int DisplayGetDestination = 15;

    /// <summary>The picture's CreateCompatibleBitmap: 0x3EE0 calls slot 13 with the place for the new picture, a width and
    /// a height.</summary>
    public const int BitmapCreateCompatible = 13;

    /// <summary>The pictures' calls of the image loader 0x1680C (docs/findings, "The pictures"; the orders of the SDK's
    /// <c>AEEIBitmap.h</c>, <c>AEEIDisplay.h</c>, <c>AEEIImage.h</c>, <c>AEEShell.h</c>).</summary>
    public const int BitmapQueryInterface = 2, BitmapRgbToNative = 3, BitmapNativeToRgb = 4, BitmapFillRect = 9,
        BitmapSetTransparencyColor = 14;

    /// <summary>The SDK's <c>AEERasterOp.h</c>: the operations FillRect reads.</summary>
    public const uint RasterXor = 1, RasterCopy = 2, RasterTransparent = 7;

    /// <summary>The SDK's <c>AEEIDisplay.h</c> DrawRect flags, and <c>AEERGBVAL.h</c>'s RGB_NONE.</summary>
    public const uint RectFrame = 1, RectFill = 2, RectInvert = 4, RgbNone = 0xFFFFFFFF;

    public const int DisplayDrawRect = 5, DisplayBitBlt = 6, DisplayUpdate = 7, DisplayCreateDibitmap = 13, DisplaySetDestination = 14, DisplaySetClipRect = 18,
        DisplayGetClipRect = 19;

    public const int ShellLoadResObject = 19, ImageDraw = 2, ImageGetInfo = 4;

    /// <summary>The shell's SetTimer and CancelTimer (the SDK's <c>AEEShell.h</c>): the image loader ends with slot 11
    /// for 20 ms and the game's frame step 0x181E4 (docs/findings, "The phone's loop").</summary>
    public const int ShellSetTimer = 11, ShellCancelTimer = 12;

    /// <summary>The applet's HandleEvent, the third entry of its vtable (0xA3C writes three: AddRef, Release,
    /// HandleEvent), and the events the phone sends it (the SDK's <c>AEE.h</c>, wie-brew's <c>sdk.rs</c>).</summary>
    public const int AppletHandleEvent = 2;

    public const ushort EventAppStart = 0x0000, EventAppStop = 0x0001;

    /// <summary>The SDK's key events (<c>AEE.h</c>) and the keys the game reads (<c>AEEVCodes.h</c>; its HandleEvent
    /// 0x17854 and key handler 0x161C8, docs/findings, "The keys").</summary>
    public const ushort EventKey = 0x100, EventKeyPress = 0x101, EventKeyRelease = 0x102;

    public const ushort AvkUp = 0xE031, AvkDown = 0xE032, AvkLeft = 0xE033, AvkRight = 0xE034, AvkSelect = 0xE035;

    /// <summary>The key before AVK_UP in <c>AEEVCodes.h</c>'s order, AVK_CLR: the game takes it at 0x162F0 and calls
    /// 0x17F14, which acts by the screen it is on (docs/findings, "The keys").</summary>
    public const ushort AvkClr = 0xE030;

    /// <summary>AVK_0, the keypad's 0 (the SDK's AEEVCodes.h): the first of the digits, AVK_1-AVK_9 following.</summary>
    public const ushort Avk0 = 0xE021;

    /// <summary>The events a key going down sends, in order: the press, then the key event the game adds to its held
    /// keys (docs/invented-values.md, "The runtime").</summary>
    public static readonly IReadOnlyList<ushort> KeyDownEvents = [EventKeyPress, EventKey];

    /// <summary>The events a key going up sends: the release the game takes out of its held keys.</summary>
    public static readonly IReadOnlyList<ushort> KeyUpEvents = [EventKeyRelease];

    /// <summary>The SDK's <c>AEEAppStart</c>: error, clsApp, pDisplay, rc (four int16), pszArgs.</summary>
    const uint AppStartSize = 0x18;

    public const string ImageTable = "IImage";

    /// <summary>The DIB's interface the converter 0x1030 asks a bitmap for: the SDK's <c>AEECLSID_DIB_20</c>
    /// (<c>AEECLSID_CORE</c> + 44, "value of AEECLSID_DIB in 2.0").</summary>
    public const uint ClassDib20 = 0x0100102C;

    /// <summary>The DIB's interface by its later id, <c>AEEIDIB.h</c>'s <c>AEEIID_IDIB</c> (<c>AEECLSID_DIB</c>,
    /// <c>AEECLSID_CORE</c> + 69): the same IDIB, which the game asks a bitmap for at 0xAEC4.</summary>
    public const uint ClassDib = 0x01001045;

    /// <summary>A bitmap's transform interface, <c>AEETransform.h</c>'s <c>AEECLSID_TRANSFORM</c>
    /// (<c>AEECLSID_CORE</c> + 41): the game's frame end 0xE41C asks the display's destination for it when the screen
    /// is rotated.</summary>
    public const uint ClassTransform = 0x01001029;

    /// <summary>The transform's table, and its TransformBltSimple (slot 3, after AddRef, Release and QueryInterface:
    /// <c>AEETransform.h</c>'s vtable; called at 0xE500).</summary>
    public const string TransformTable = "ITransform";
    public const int TransformBltSimple = 3;

    /// <summary><c>TRANSFORM_ROTATE_270</c>, "Rotate 270 degrees counter-clockwise", and <c>COMPOSITE_OPAQUE</c>
    /// (<c>AEETransform.h</c>): the one transform and composite the game passes (0xE4CC-0xE4D0).</summary>
    public const ushort TransformRotate270 = 3;
    public const byte CompositeOpaque = 0xFF;

    /// <summary>LoadResObject's class for a picture: the SDK's <c>HTYPE_VIEWER</c>, as <c>ISHELL_LoadResImage</c> passes.</summary>
    public const uint HtypeViewer = 0;

    /// <summary>Where the bitmaps' pixels live, apart from the applet's heap (docs/invented-values.md, "The runtime").</summary>
    public const uint PixelsBase = 0x03000000, PixelsSize = 0x01000000;

    /// <summary>The tables of the objects the runtime knows by their class.</summary>
    public const string DisplayTable = "IDisplay", BitmapTable = "IBitmap", HeapTable = "IHeap", GraphicsTable = "IGraphics";

    /// <summary>The heap's and the graphics' classes (the SDK's <c>AEECLSID_HEAP</c>, <c>AEECLSID_GRAPHICS</c>): the init
    /// asks for both after the display.</summary>
    public const uint ClassHeap = 0x01001002, ClassGraphics = 0x01002001;

    /// <summary>The file manager's class (the SDK's <c>AEECLSID_FILEMGR</c>, <c>AEECLSID_CORE</c> + 3): the save's
    /// reading (0x16674) and writing (0x183F8) ask for it (docs/findings, "The save").</summary>
    public const uint ClassFileMgr = 0x01001003;

    /// <summary>AEEClassIDs.h's AEECLSID_MEDIAMIDI (AEECLSID_MULTIMEDIA + 1), the class Rush Marine's music is made
    /// of (0x1659C), and its table.</summary>
    public const uint ClassMediaMidi = 0x01005501;
    public const string MediaTable = "IMedia";

    /// <summary>The media objects, silent.</summary>
    public BrewMedia Media { get; } = new();

    public const string FileMgrTable = "IFileMgr", FileTable = "IFile";

    /// <summary>The file manager's OpenFile, the file's Read and Write (the SDK's <c>AEEFile.h</c>: IFile is an IAStream,
    /// AddRef, Release, Readable, Read, Cancel, then Write).</summary>
    public const int FileMgrOpenFile = 2, FileRead = 3, FileWrite = 5;

    /// <summary>The module's vtable entry the phone calls for an applet: CreateInstance (offset 8).</summary>
    public const int ModuleCreateInstance = 2;

    /// <summary>The heap the allocations come from (docs/invented-values.md, "Load addresses").</summary>
    public const uint HeapBase = 0x02000000, HeapSize = 0x01000000;

    /// <summary>The size bit that asks MALLOC not to zero the block (BREW's ALLOC_NO_ZMEM): its value is not read
    /// yet, so a size with the top bit set halts rather than being guessed at.</summary>
    const uint SizeTopBit = 0x80000000;

    /// <summary>Where the applet's pointer is written by CreateInstance.</summary>
    public const uint AppletSlot = BrewModule.ModuleSlot + 4;

    public BrewModule Module { get; }

    /// <summary>The handset's screen, in pixels: each build of the game is made for one (1.0.7's LG AX8600: 176x220).</summary>
    public ushort ScreenWidth { get; private set; }
    public ushort ScreenHeight { get; private set; }

    /// <summary>The handset's screen given another size (Rush Marine's options lay the game out
    /// for a wider screen): the screen's picture stays the object the applet knows, with the pixels of the
    /// new size (black the first time, kept for the size's next turn); its clip rectangle goes
    /// when it is the destination. <see cref="Frame"/> keeps the last update's until the next.</summary>
    readonly Dictionary<(ushort Width, ushort Height), uint> _screenPixels = new();

    public void ResizeScreen(ushort width, ushort height)
    {
        if (width == 0 || height == 0) throw new ArgumentException($"a {width}x{height} screen");
        if (width == ScreenWidth && height == ScreenHeight) return;
        (ushort oldWidth, ushort oldHeight) = (ScreenWidth, ScreenHeight);
        ScreenWidth = width;
        ScreenHeight = height;
        if (Screen != 0)
        {
            // each size's pixels are kept for its next turn: a screen turned back and forth takes no more memory
            var mem = Module.Cpu.Mem;
            _screenPixels[(oldWidth, oldHeight)] = mem.Read32(Screen + BrewDib.Pixels);
            if (!_screenPixels.TryGetValue((width, height), out uint pixels))
            {
                uint bytes = BrewDib.RowBytes(width, BrewDib.NativeDepth) * height;
                if (_pixelsNext + bytes > PixelsBase + PixelsSize)
                    throw new BrewRefusal($"a {width}x{height} screen runs past the pixels' 0x{PixelsSize:x} bytes");
                pixels = _pixelsNext;
                _pixelsNext += bytes;
            }
            _bitmaps[Screen] = (width, height);
            BrewDib.Write(Module.Cpu.Mem, Screen, pixels, width, height, BrewDib.NativeDepth, BrewDib.Scheme565);
            if (Destination == Screen) _clip = null;
        }
        Log.Info("brew:screen", new { from = $"{oldWidth}x{oldHeight}", to = $"{width}x{height}", screen = $"0x{Screen:x8}" });
    }

    /// <summary>A block of the heap holding <paramref name="bytes"/>, for data the phone's side gives the applet.</summary>
    public uint HostBytes(ReadOnlySpan<byte> bytes)
    {
        uint address = Malloc((uint)bytes.Length);
        Module.Cpu.Mem.WriteBytes(address, bytes);
        return address;
    }

    /// <summary>The phone's uptime in milliseconds: the runtime's own clock, never the wall clock, advanced only by
    /// <see cref="Advance"/> (docs/invented-values.md, "The runtime").</summary>
    public uint UpTimeMs { get; private set; }

    /// <summary>Moves the phone's clock on by <paramref name="milliseconds"/>.</summary>
    public void Advance(uint milliseconds) => UpTimeMs += milliseconds;

    // the media's clock: it stood at _mediaBase when the phone's stood at _mediaFrom, and runs _mediaRun of its
    // milliseconds while the phone's runs _phoneRun
    long _mediaBase, _mediaFrom;
    uint _mediaRun = 1, _phoneRun = 1;

    /// <summary>The clock the media play by, in milliseconds: the phone's own, unless <see cref="RunFor"/> is told
    /// another pace for them (a game run faster than the phone, its songs at their own tempo).</summary>
    public long MediaTimeMs => _mediaBase + (UpTimeMs - _mediaFrom) * _mediaRun / _phoneRun;

    /// <summary>The shell's reference count: 1, the phone's own, before the module adds its.</summary>
    public int ShellReferences { get; private set; } = 1;

    /// <summary>Every block handed out, in order: address and size (the freed ones too, flagged).</summary>
    public IReadOnlyList<(uint Address, uint Size, bool Freed)> Blocks => _blocks;

    readonly List<(uint Address, uint Size, bool Freed)> _blocks = [];
    readonly Dictionary<uint, int> _references = new();
    readonly Dictionary<string, BrewResourceFile> _resourceFiles = new(StringComparer.Ordinal);
    readonly HashSet<uint> _resourceData = new();
    readonly Dictionary<uint, BrewFiles.Open> _openFiles = new();

    /// <summary>The applet's directory, once <see cref="UseFolder"/> named it.</summary>
    public BrewFiles? Files { get; private set; }

    /// <summary>Names the player's folder standing for the applet's directory on the phone (its save, progress.bin).</summary>
    public void UseFolder(string folder) => Files = new BrewFiles(folder);

    /// <summary>Gives the runtime a resource file the applet loads by <paramref name="name"/> (as its code spells it,
    /// <c>mmassaultqcif.bar</c>).</summary>
    public void AddResourceFile(string name, BrewResourceFile file) => _resourceFiles.Add(name, file);
    readonly Dictionary<uint, (ushort Width, ushort Height)> _bitmaps = new();

    // each transform handed out and the bitmap it draws into, which it holds a reference of
    readonly Dictionary<uint, uint> _transforms = new();

    /// <summary>The pictures handed out, by address: each one's size (the screen's first).</summary>
    public IReadOnlyDictionary<uint, (ushort Width, ushort Height)> Bitmaps => _bitmaps;

    /// <summary>The screen's picture, once a display exists (0 before).</summary>
    public uint Screen { get; private set; }

    /// <summary>The display's destination: the screen's picture unless SetDestination named another.</summary>
    public uint Destination { get; private set; }

    readonly Dictionary<uint, BrewPng.Picture> _images = new();

    /// <summary>The screen as the phone last showed it, at the applet's latest IDisplay_Update (empty before the
    /// first): 565 pixels, row by row from the top.</summary>
    public ushort[] Frame { get; private set; } = [];

    /// <summary>How many times the applet called IDisplay_Update.</summary>
    public long Updates { get; private set; }

    /// <summary>The rectangle SetClipRect named (x, y, width, height), null for none: the destination's bounds
    /// (AEEIDisplay.h). A new destination has none (<see cref="SetDestination"/>).</summary>
    (int X, int Y, int Width, int Height)? _clip;

    /// <summary>The display's clip rectangle as GetClipRect returns it: the rectangle set, within the destination
    /// (AEEIDisplay.h: the empty rectangle 0, 0, 0, 0 where they do not meet, or for a width or height of 0 or less);
    /// the destination's bounds when none is set.</summary>
    public (int X, int Y, int Width, int Height) Clip
    {
        get
        {
            var mem = Module.Cpu.Mem;
            int width = mem.Read16(Destination + BrewDib.Width), height = mem.Read16(Destination + BrewDib.Height);
            if (_clip is not { } set) return (0, 0, width, height);
            int left = Math.Max(0, set.X), top = Math.Max(0, set.Y);
            int right = Math.Min(width, set.X + set.Width), bottom = Math.Min(height, set.Y + set.Height);
            return set.Width <= 0 || set.Height <= 0 || right <= left || bottom <= top ? (0, 0, 0, 0) : (left, top, right - left, bottom - top);
        }
    }

    /// <summary>The shell's pending timers.</summary>
    public BrewTimers Timers { get; } = new();

    /// <summary>The applet, once <see cref="StartApplet"/> made it (0 before).</summary>
    public uint Applet { get; private set; }

    /// <summary>The pictures LoadResObject handed out and not yet released, by address.</summary>
    public IReadOnlyDictionary<uint, BrewPng.Picture> Images => _images;
    uint _pixelsNext = PixelsBase;

    /// <summary>An object's reference count (its AddRef and Release).</summary>
    public int References(uint obj) => _references.TryGetValue(obj, out int count) ? count : throw new ArgumentException($"0x{obj:x8} is no object of the runtime's");
    uint _heapNext = HeapBase;

    BrewRuntime(BrewModule module, ushort screenWidth, ushort screenHeight)
    {
        if (screenWidth == 0 || screenHeight == 0) throw new ArgumentException($"a {screenWidth}x{screenHeight} screen: give the build's own (its download names it)");
        Module = module;
        ScreenWidth = screenWidth;
        ScreenHeight = screenHeight;
        // a fresh page is zero, and the heap never reuses a block, so every block starts zeroed as MALLOC's do
        module.Cpu.Mem.Map(HeapBase, HeapSize);
        module.Cpu.Mem.Map(PixelsBase, PixelsSize);
        module.Answer = Answer;
    }

    /// <summary>A runtime over a loaded module, for the handset whose screen the build was made for.</summary>
    public static BrewRuntime Over(BrewModule module, ushort screenWidth, ushort screenHeight) => new(module, screenWidth, screenHeight);

    /// <summary>
    /// Runs the entry, then the module's CreateInstance with <paramref name="classId"/> (the MIF's), as the phone
    /// does to start the applet. Returns the applet's pointer; throws <see cref="BrewCall"/> at the first call not
    /// answered here, <see cref="ArmHalt"/> at an instruction the CPU does not run, and <see cref="BrewRefusal"/> when
    /// the module's own code reports a failure.
    /// </summary>
    public uint StartApplet(uint classId, long maxInstructions)
    {
        uint result = Module.CallEntry(maxInstructions);
        if (result != 0) throw new BrewRefusal($"the module's entry returned {result} (not SUCCESS)");
        var mem = Module.Cpu.Mem;
        uint module = mem.Read32(BrewModule.ModuleSlot);
        Log.Info("brew:module", new { module = $"0x{module:x8}", shellRefs = ShellReferences, blocks = _blocks.Count });
        uint createInstance = mem.Read32(mem.Read32(module) + 4 * ModuleCreateInstance);
        result = Module.Call(createInstance, maxInstructions, module, BrewModule.Shell, classId, AppletSlot);
        if (result != 0) throw new BrewRefusal($"CreateInstance for class 0x{classId:x8} returned {result} (not SUCCESS)");
        uint applet = mem.Read32(AppletSlot);
        Applet = applet;
        Log.Info("brew:applet", new { applet = $"0x{applet:x8}", classId = $"0x{classId:x8}", blocks = _blocks.Count });
        return applet;
    }

    /// <summary>
    /// Starts the applet as the phone does: <see cref="StartApplet"/>, then EVT_APP_START to its HandleEvent with an
    /// <c>AEEAppStart</c> naming the class, the applet's display (+0x14) and the whole screen (wie-brew's
    /// <c>lib.rs</c>; docs/invented-values.md, "The runtime"). An applet answering FALSE refused to start.
    /// </summary>
    public uint Launch(uint classId, long maxInstructions)
    {
        uint applet = StartApplet(classId, maxInstructions);
        var mem = Module.Cpu.Mem;
        uint start = Malloc(AppStartSize);
        mem.Write32(start + 4, classId);
        mem.Write32(start + 8, mem.Read32(applet + 0x14));
        mem.Write16(start + 0x10, ScreenWidth);
        mem.Write16(start + 0x12, ScreenHeight);
        bool handled = SendEvent(EventAppStart, 0, start, maxInstructions);
        uint error = mem.Read32(start);
        Free(start);
        Log.Info("brew:app-start", new { handled, error });
        if (!handled) throw new BrewRefusal($"the applet answered EVT_APP_START with FALSE (its error field {error})");
        return applet;
    }

    /// <summary>An event to the applet's HandleEvent (vtable entry 2: the applet, the event, wParam, dwParam); whether
    /// it handled it.</summary>
    /// <summary>A key of the phone's going down (<paramref name="key"/> an <c>AVK_</c> code).</summary>
    public void PressKey(ushort key, long maxInstructions)
    {
        foreach (ushort evt in KeyDownEvents) SendEvent(evt, key, 0, maxInstructions);
        Log.Debug("brew:key-down", new { key = $"0x{key:x4}", at = UpTimeMs });
    }

    /// <summary>A key of the phone's going up.</summary>
    public void ReleaseKey(ushort key, long maxInstructions)
    {
        foreach (ushort evt in KeyUpEvents) SendEvent(evt, key, 0, maxInstructions);
        Log.Debug("brew:key-up", new { key = $"0x{key:x4}", at = UpTimeMs });
    }

    public bool SendEvent(ushort evt, ushort wParam, uint dwParam, long maxInstructions)
    {
        if (Applet == 0) throw new InvalidOperationException("an event before the applet exists: StartApplet first");
        var mem = Module.Cpu.Mem;
        uint handleEvent = mem.Read32(mem.Read32(Applet) + 4 * AppletHandleEvent);
        return Module.Call(handleEvent, maxInstructions, Applet, evt, wParam, dwParam) != 0;
    }

    /// <summary>
    /// Runs the phone for <paramref name="milliseconds"/> of its clock: each timer expiring in that time fires in turn
    /// (its callback called with its user data, the clock at its expiry), those it sets included, and each event a
    /// playing medium owes in that time is sent to its callback, a timer first when both come at
    /// one time (docs/invented-values.md, "The runtime"); the clock then stands at the end. Returns how many timers
    /// fired. Once the applet asked to be closed (<see cref="CloseAsked"/>) nothing more is sent to it.
    /// </summary>
    /// <param name="mediaMilliseconds">What the media's clock runs in that time (<see cref="MediaTimeMs"/>); the same
    /// as the phone's when not given.</param>
    public int RunFor(uint milliseconds, long maxInstructionsPerCall, uint? mediaMilliseconds = null)
    {
        uint media = mediaMilliseconds ?? milliseconds;
        if ((media == 0) != (milliseconds == 0))
            throw new ArgumentException($"the media's clock runs {media} ms while the phone's runs {milliseconds}: one of them stands still", nameof(mediaMilliseconds));
        long until = (long)UpTimeMs + milliseconds, mediaUntil = MediaTimeMs + media;
        (_mediaBase, _mediaFrom, _mediaRun, _phoneRun) = (MediaTimeMs, UpTimeMs, Math.Max(media, 1), Math.Max(milliseconds, 1));
        int fired = 0;
        while (!CloseAsked)
        {
            var timer = Timers.Peek(until);
            var notice = Media.Peek(mediaUntil);
            if (timer is not null && (notice is null || timer.Due <= PhoneTimeOf(notice.Value.At)))
            {
                Timers.TakeDue(until);
                UpTimeMs = (uint)Math.Max(timer.Due, UpTimeMs);
                if (Log.TraceOn) Log.Trace("brew:timer", new { callback = $"0x{timer.Callback:x8}", user = $"0x{timer.User:x8}", at = UpTimeMs });
                Module.Call(timer.Callback, maxInstructionsPerCall, timer.User);
                fired++;
            }
            else if (notice is not null)
            {
                var owed = notice.Value;
                Media.Take(owed);
                UpTimeMs = (uint)Math.Max(PhoneTimeOf(owed.At), UpTimeMs);
                if (owed.Notify != 0) SendMediaNotice(owed, maxInstructionsPerCall);
            }
            else break;
        }
        UpTimeMs = (uint)until;
        // between two runs the two clocks go together again (Advance)
        (_mediaBase, _mediaFrom, _mediaRun, _phoneRun) = (mediaUntil, until, 1, 1);
        return fired;
    }

    // the first millisecond of the phone's clock at which the media's clock stands at or past `at`, in the current run
    long PhoneTimeOf(long at)
    {
        long ahead = at - _mediaBase;
        return ahead <= 0 ? _mediaFrom + ahead : _mediaFrom + (ahead * _phoneRun + _mediaRun - 1) / _mediaRun;
    }

    /// <summary>AEEIMedia.h's <c>AEEMediaCmdNotify</c>: clsMedia, pIMedia, nCmd, nSubCmd, nStatus, pCmdData, dwSize.</summary>
    const uint MediaNoticeSize = 28;

    uint _mediaNotice;   // the block every AEEMediaCmdNotify is written in, MALLOC'd at the first (0: none yet)

    // a medium's Play event to its callback (PFNMEDIANOTIFY: the user data, the AEEMediaCmdNotify)
    void SendMediaNotice(BrewMedia.Notice owed, long maxInstructions)
    {
        var mem = Module.Cpu.Mem;
        if (_mediaNotice == 0) _mediaNotice = Malloc(MediaNoticeSize);
        mem.Write32(_mediaNotice, ClassMediaMidi);
        mem.Write32(_mediaNotice + 4, owed.Obj);
        mem.Write32(_mediaNotice + 8, BrewMedia.CmdPlay);
        mem.Write32(_mediaNotice + 0xC, 0);
        mem.Write32(_mediaNotice + 0x10, owed.Status);
        mem.Write32(_mediaNotice + 0x14, 0);
        mem.Write32(_mediaNotice + 0x18, 0);
        if (Log.TraceOn) Log.Trace("brew:media-notice", new { obj = $"0x{owed.Obj:x8}", status = owed.Status, at = UpTimeMs });
        Module.Call(owed.Notify, maxInstructions, owed.User, _mediaNotice);
    }

    bool Answer(string table, int slot, ArmCpu cpu)
    {
        switch (table, slot)
        {
            case ("helpers", HelperMalloc):
                cpu.R[0] = Malloc(cpu.R[0]);
                return true;
            case ("helpers", HelperFree):
                Free(cpu.R[0]);
                return true;
            case ("helpers", HelperGetUpTimeMs):
                cpu.R[0] = UpTimeMs;
                return true;
            case ("helpers", HelperSprintf):
                // the arguments past the format: r2, r3, then the stack's words (the ARM procedure call standard)
                cpu.R[0] = (uint)Sprintf(cpu.R[0], cpu.R[1], k => k < 2 ? cpu.R[2 + k] : cpu.Mem.Read32(cpu.R[ArmCpu.Sp] + (uint)(k - 2) * 4));
                return true;
            case ("helpers", HelperGetRand):
                GetRand(cpu.R[0], (int)cpu.R[1]);
                return true;
            case ("IShell", ShellAddRef):
                cpu.R[0] = (uint)++ShellReferences;
                return true;
            case ("IShell", ShellRelease):
                cpu.R[0] = (uint)--ShellReferences;
                return true;
            case ("IShell", ShellCreateInstance):
                cpu.R[0] = CreateInstance(cpu.R[1], cpu.R[2]);
                return true;
            case ("IShell", ShellGetDeviceInfo):
                GetDeviceInfo(cpu.R[1]);
                return true;
            case ("IShell", ShellCloseApplet):
                CloseAsked = true;
                Log.Info("brew:close-applet", new { returnToIdle = cpu.R[1] != 0, from = $"0x{cpu.R[ArmCpu.Lr]:x8}", at = UpTimeMs });
                cpu.R[0] = 0;
                return true;
            case ("IShell", ShellGetDeviceInfoEx):
                return GetDeviceInfoEx(cpu);
            case ("IShell", ShellLoadResDataEx):
                cpu.R[0] = LoadResDataEx(cpu);
                return true;
            case ("IShell", ShellFreeResData):
                FreeResData(cpu.R[1]);
                return true;
            case (not ("helpers" or "IShell" or "host"), ObjectAddRef):
                cpu.R[0] = (uint)Reference(cpu.R[0], +1);
                return true;
            case (not ("helpers" or "IShell" or "host"), ObjectRelease):
                cpu.R[0] = Release(cpu.R[0]);
                return true;
            case (MediaTable, >= BrewMedia.RegisterNotify):
                return Media.Answer(slot, cpu, MediaTimeMs);
            case (FileMgrTable, FileMgrOpenFile):
                cpu.R[0] = OpenFile(ReadString(cpu.R[1]), cpu.R[2]);
                return true;
            case (FileTable, FileRead):
                cpu.R[0] = ReadFile(cpu.R[0], cpu.R[1], cpu.R[2]);
                return true;
            case (FileTable, FileWrite):
                cpu.R[0] = WriteFile(cpu.R[0], cpu.R[1], cpu.R[2]);
                return true;
            case (DisplayTable, DisplaySetClipRect):
                SetClipRect(cpu.R[1]);
                return true;
            case (DisplayTable, DisplayGetClipRect):
                GetClipRect(cpu.R[1]);
                return true;
            case (DisplayTable, DisplayDrawRect):
                DrawRect(cpu.R[1], cpu.R[2], cpu.R[3], Module.Cpu.Mem.Read32(cpu.R[ArmCpu.Sp]));
                return true;
            case (DisplayTable, DisplayBitBlt):
                {
                    var mem = Module.Cpu.Mem;
                    uint sp = cpu.R[ArmCpu.Sp];
                    BitBlt((int)cpu.R[1], (int)cpu.R[2], (int)cpu.R[3], (int)mem.Read32(sp), mem.Read32(sp + 4), (int)mem.Read32(sp + 8), (int)mem.Read32(sp + 12), mem.Read32(sp + 16));
                    return true;
                }
            case (DisplayTable, DisplayUpdate):
                Update(cpu.R[1] != 0);
                return true;
            case (TransformTable, TransformBltSimple):
                {
                    var memory = Module.Cpu.Mem;
                    uint stack = cpu.R[ArmCpu.Sp];
                    cpu.R[0] = TransformBlt(cpu.R[0], (int)cpu.R[1], (int)cpu.R[2], cpu.R[3], (int)memory.Read32(stack), (int)memory.Read32(stack + 4),
                        (int)memory.Read32(stack + 8), (int)memory.Read32(stack + 12), (ushort)memory.Read32(stack + 16), (byte)memory.Read32(stack + 20));
                    return true;
                }
            case (DisplayTable, DisplayGetDestination):
                Reference(Destination, +1);
                cpu.R[0] = Destination;
                return true;
            case (DisplayTable, DisplaySetDestination):
                cpu.R[0] = SetDestination(cpu.R[1]);
                return true;
            case (DisplayTable, DisplayCreateDibitmap):
                cpu.R[0] = CreateDibitmap(cpu.R[1], (byte)cpu.R[2], (ushort)cpu.R[3], (ushort)Module.Cpu.Mem.Read32(cpu.R[ArmCpu.Sp]));
                return true;
            case (BitmapTable, BitmapQueryInterface):
                return QueryInterface(cpu);
            case (BitmapTable, BitmapRgbToNative):
                cpu.R[0] = BrewDib.Native(cpu.R[1]);
                return true;
            case (BitmapTable, BitmapFillRect):
                cpu.R[0] = FillRect(cpu.R[0], cpu.R[1], (ushort)cpu.R[2], cpu.R[3]);
                return true;
            case (BitmapTable, BitmapNativeToRgb):
                cpu.R[0] = BrewDib.Rgb((ushort)cpu.R[1]);
                return true;
            case (BitmapTable, BitmapSetTransparencyColor):
                Module.Cpu.Mem.Write32(cpu.R[0] + BrewDib.Transparent, cpu.R[1]);
                cpu.R[0] = 0;
                return true;
            case ("IShell", ShellSetTimer):
                Timers.Set(UpTimeMs, (int)cpu.R[1], cpu.R[2], cpu.R[3]);
                cpu.R[0] = 0;
                return true;
            case ("IShell", ShellCancelTimer):
                Timers.Cancel(cpu.R[1], cpu.R[2]);
                cpu.R[0] = 0;
                return true;
            case ("IShell", ShellLoadResObject):
                cpu.R[0] = LoadResObject(ReadString(cpu.R[1]), (ushort)cpu.R[2], cpu.R[3]);
                return true;
            case (ImageTable, ImageGetInfo):
                GetImageInfo(cpu.R[0], cpu.R[1]);
                return true;
            case (ImageTable, ImageDraw):
                DrawImage(cpu.R[0], (int)cpu.R[1], (int)cpu.R[2]);
                return true;
            case (BitmapTable, BitmapCreateCompatible):
                cpu.R[0] = CreateCompatibleBitmap(cpu.R[1], (ushort)cpu.R[2], (ushort)cpu.R[3]);
                return true;
            default:
                return false;
        }
    }

    /// <summary>A phone object for <paramref name="classId"/>, its calls a table of their own named by the class: the
    /// first one the applet makes on it stops the run, naming what the class has to answer next.</summary>
    internal uint CreateInstance(uint classId, uint result)
    {
        uint obj = classId switch
        {
            ClassDisplay => NewDisplay(),
            ClassHeap => NewObject(HeapTable),
            ClassGraphics => NewObject(GraphicsTable),
            ClassFileMgr => NewObject(FileMgrTable),
            ClassMediaMidi => NewMedia(),
            _ => NewObject(ClassTable(classId)),
        };
        Module.Cpu.Mem.Write32(result, obj);
        Log.Info("brew:create", new { classId = $"0x{classId:x8}", obj = $"0x{obj:x8}" });
        return 0;
    }

    /// <summary>A media object, its reference count 1, silent.</summary>
    uint NewMedia()
    {
        uint medium = NewObject(MediaTable);
        Media.Add(medium);
        return medium;
    }

    /// <summary>A display, its reference count 1; the first one makes the screen's picture, the size of the screen.</summary>
    uint NewDisplay()
    {
        uint display = NewObject(DisplayTable);
        if (Screen == 0) Destination = Screen = NewBitmap(ScreenWidth, ScreenHeight, BrewDib.NativeDepth, BrewDib.Scheme565);
        return display;
    }

    /// <summary>An object's Release; a file's last one closes it, writing it back if it was written to. The last one
    /// frees the object, but the screen's picture, which is the display's.</summary>
    uint Release(uint obj)
    {
        int left = Reference(obj, -1);
        if (left == 0 && _openFiles.Remove(obj, out var file)) Files!.Close(file);
        // a transform is its bitmap's own interface (OEMBitmap_generic.h's m_ITransform): its last release gives back
        // the reference its QueryInterface took
        if (left == 0 && _transforms.Remove(obj, out uint drawn)) Release(drawn);
        if (left == 0 && obj != Screen) FreeObject(obj);
        return (uint)left;
    }

    /// <summary>Forgets what the runtime kept of <paramref name="obj"/> and frees its slot for the next object.</summary>
    void FreeObject(uint obj)
    {
        string table = Module.ObjectTables[(int)((obj - BrewModule.Objects) / BrewModule.ObjectSize)];
        _references.Remove(obj);
        _images.Remove(obj);
        _bitmaps.Remove(obj);
        Media.Remove(obj);
        Module.FreeObject(obj);
        Log.Debug("brew:freed", new { obj = $"0x{obj:x8}", table, live = Module.LiveObjects });
    }

    /// <summary>SetDestination (0x1680C): the display draws into <paramref name="bitmap"/>, the screen's picture for
    /// NULL; the new one AddRef'd, the old one released; SUCCESS.</summary>
    // the clip rectangle goes back to the new destination's bounds (docs/invented-values.md, "The runtime": the game
    // sets back the 176 x 220 rectangle it read on the standard screen, 0xAC5C-0xAD20, and never NULL, so a clip
    // kept across destinations cut its rotated 220 x 176 picture at column 176)
    internal uint SetDestination(uint bitmap)
    {
        if (bitmap == 0) bitmap = Screen;
        if (!_bitmaps.ContainsKey(bitmap)) throw new BrewRefusal($"SetDestination to 0x{bitmap:x8}, no bitmap of the runtime's");
        Reference(bitmap, +1);
        Release(Destination);
        Destination = bitmap;
        _clip = null;
        if (Log.TraceOn) Log.Trace("brew:destination", new { bitmap = $"0x{bitmap:x8}" });
        return 0;
    }

    /// <summary>
    /// CreateDIBitmap (display slot 13: the place for it, depth, width, height on the stack): the loader 0x1680C asks
    /// for one of depth 0 and 0x0, which 0x1030 then fills itself; a sized one is the phone's 16-bit kind. SUCCESS.
    /// </summary>
    uint CreateDibitmap(uint result, byte depth, ushort width, ushort height)
    {
        uint dib;
        if (width == 0 || height == 0) dib = NewBitmap(width, height, depth, 0);
        else if (depth == BrewDib.NativeDepth) dib = NewBitmap(width, height, depth, BrewDib.Scheme565);
        else throw new BrewRefusal($"CreateDIBitmap of {width}x{height} at depth {depth}: what the phone makes is not read yet");
        Module.Cpu.Mem.Write32(result, dib);
        return 0;
    }

    /// <summary>A bitmap's QueryInterface (slot 2: the id, the place for the answer): for the DIB, by either id
    /// (the converter 0x1030 asks AEEIID_DIB_20, 0xAEC4 AEEIID_IDIB), the bitmap itself, AddRef'd, SUCCESS; for
    /// AEECLSID_TRANSFORM (0xE49C) a transform drawing into the bitmap, which it holds a reference of. Another id
    /// stops the run as a <see cref="BrewCall"/>.</summary>
    internal bool QueryInterface(ArmCpu cpu)
    {
        if (cpu.R[1] == ClassTransform)
        {
            uint asked = cpu.R[0];
            if (!_bitmaps.ContainsKey(asked)) throw new BrewRefusal($"a transform asked of 0x{asked:x8}, no bitmap of the runtime's");
            uint transform = NewObject(TransformTable);
            _transforms[transform] = asked;
            Reference(asked, +1);
            Module.Cpu.Mem.Write32(cpu.R[2], transform);
            cpu.R[0] = 0;
            Log.Debug("brew:transform", new { transform = $"0x{transform:x8}", bitmap = $"0x{asked:x8}" });
            return true;
        }
        if (cpu.R[1] is not (ClassDib20 or ClassDib)) return false;
        Reference(cpu.R[0], +1);
        Module.Cpu.Mem.Write32(cpu.R[2], cpu.R[0]);
        cpu.R[0] = 0;
        return true;
    }

    /// <summary>LoadResObject as <c>ISHELL_LoadResImage</c> calls it (0x16844): the PNG picture of that id, an image
    /// object, its count 1; NULL when the file holds none.</summary>
    uint LoadResObject(string name, ushort id, uint classId)
    {
        if (classId != HtypeViewer) throw new BrewRefusal($"LoadResObject of {name} {id:x4} for class 0x{classId:x8}: only pictures are read yet");
        if (!_resourceFiles.TryGetValue(name, out var file))
            throw new BrewRefusal($"LoadResObject of {name}, a file the runtime was not given (AddResourceFile)");
        var found = file.Resources.Where(r => r.Type == BrewResourceFile.TypeImage && (ushort)r.Id == id).ToList();
        if (found.Count > 1) throw new BrewRefusal($"{name} holds {found.Count} pictures whose id ends 0x{id:x4}");
        if (found.Count == 0)
        {
            Log.Warn("brew:picture-missing", new { name, id });
            return 0;
        }
        var (mime, data) = file.Image(found[0]);
        if (mime != "image/png") throw new BrewRefusal($"picture {id:x4} of {name} is {mime}: only PNG is read yet");
        var picture = BrewPng.Decode(data);
        uint image = NewObject(ImageTable);
        _images[image] = picture;
        Log.Debug("brew:picture", new { name, id, width = picture.Width, height = picture.Height, image = $"0x{image:x8}" });
        return image;
    }

    /// <summary>GetInfo (image slot 4): the width and height into the <c>AEEImageInfo</c>'s first two halfwords, the
    /// fields the loader reads (docs/invented-values.md, "The runtime").</summary>
    void GetImageInfo(uint image, uint info)
    {
        var picture = PictureOf(image);
        Module.Cpu.Mem.Write16(info, (ushort)picture.Width);
        Module.Cpu.Mem.Write16(info + 2, (ushort)picture.Height);
    }

    /// <summary>Draw (image slot 2): the picture into the display's destination at x, y, within the display's clip
    /// rectangle; a pixel whose alpha is 0 is not drawn (docs/invented-values.md, "The runtime").</summary>
    void DrawImage(uint image, int x, int y)
    {
        var picture = PictureOf(image);
        var mem = Module.Cpu.Mem;
        uint dib = Destination;
        if (mem.Read8(dib + BrewDib.Depth) != BrewDib.NativeDepth) throw new BrewRefusal($"Draw into a bitmap of depth {mem.Read8(dib + BrewDib.Depth)}: only the phone's 16 bits are read yet");
        uint pixels = mem.Read32(dib + BrewDib.Pixels);
        int pitch = (short)mem.Read16(dib + BrewDib.Pitch);
        var clip = Clip;
        int left = clip.X, top = clip.Y, right = clip.X + clip.Width, bottom = clip.Y + clip.Height;
        for (int row = 0; row < picture.Height; row++)
        {
            int ty = y + row;
            if (ty < top || ty >= bottom) continue;
            for (int column = 0; column < picture.Width; column++)
            {
                int tx = x + column;
                if (tx < left || tx >= right) continue;
                uint argb = picture.Argb[row * picture.Width + column];
                uint alpha = argb >> 24;
                if (alpha == 0) continue;
                if (alpha != 0xFF) throw new BrewRefusal($"a picture pixel of alpha {alpha}: blending is not read yet (none of the game's has one)");
                mem.Write16(pixels + (uint)(ty * pitch + 2 * tx), BrewDib.FromArgb(argb));
            }
        }
        Log.Debug("brew:draw", new { image = $"0x{image:x8}", x, y, into = $"0x{dib:x8}" });
    }

    BrewPng.Picture PictureOf(uint image) =>
        _images.TryGetValue(image, out var picture) ? picture : throw new BrewRefusal($"an image call on 0x{image:x8}, no picture of the runtime's");

    /// <summary>OpenFile (0x16674, 0x183F8): a file object, or NULL as the phone answers (docs/findings, "The save").</summary>
    uint OpenFile(string name, uint mode)
    {
        if (Files is null) throw new BrewRefusal($"OpenFile of {name} before the runtime was given the applet's folder (UseFolder)");
        var open = Files.OpenFile(name, mode);
        if (open is null) return 0;
        uint file = NewObject(FileTable);
        _openFiles[file] = open;
        return file;
    }

    uint ReadFile(uint file, uint buffer, uint count)
    {
        byte[] read = BrewFiles.Read(OpenOf(file), count);
        for (int k = 0; k < read.Length; k++) Module.Cpu.Mem.Write8(buffer + (uint)k, read[k]);
        return (uint)read.Length;
    }

    uint WriteFile(uint file, uint buffer, uint count)
    {
        var bytes = new byte[count];
        for (uint k = 0; k < count; k++) bytes[k] = Module.Cpu.Mem.Read8(buffer + k);
        return BrewFiles.Write(OpenOf(file), bytes);
    }

    BrewFiles.Open OpenOf(uint file) =>
        _openFiles.TryGetValue(file, out var open) ? open : throw new BrewRefusal($"a file call on 0x{file:x8}, no open file of the runtime's");

    uint NewObject(string table)
    {
        uint obj = Module.NewObject(table);
        _references[obj] = 1;
        return obj;
    }

    /// <summary>
    /// GetDeviceInfoEx (shell slot 44: item, buffer, the size's place): the ringer mode, a uint32, when the buffer
    /// holds 4 bytes; SUCCESS (0). Another item stops the run as a <see cref="BrewCall"/>, naming it in r1.
    /// </summary>
    bool GetDeviceInfoEx(ArmCpu cpu)
    {
        uint item = cpu.R[1], buffer = cpu.R[2], sizePlace = cpu.R[3];
        if (item != DeviceItemMannerMode) return false;
        var mem = Module.Cpu.Mem;
        if (sizePlace == 0) throw new BrewRefusal("GetDeviceInfoEx with no size: what the phone answers is not read yet");
        if (buffer != 0)
        {
            uint size = mem.Read32(sizePlace);
            if (size < 4) throw new BrewRefusal($"GetDeviceInfoEx of the ringer mode into {size} bytes: what the phone answers is not read yet");
            mem.Write32(buffer, MannerModeNormal);
        }
        mem.Write32(sizePlace, 4);
        Log.Info("brew:device-info-ex", new { item, value = MannerModeNormal });
        cpu.R[0] = 0;
        return true;
    }

    /// <summary>
    /// LoadResDataEx (shell slot 41: file, id, type, buffer, the length's place, the last two on the stack): the
    /// resource's raw bytes, in a block of the runtime's when the buffer is null (freed by FreeResData), the size
    /// alone when it is -1, else into the buffer if it holds them; the length written; NULL when the file has no such
    /// resource or the buffer is too small (the SDK's <c>AEEShell.h</c>).
    /// </summary>
    uint LoadResDataEx(ArmCpu cpu)
    {
        var mem = Module.Cpu.Mem;
        string name = ReadString(cpu.R[1]);
        ushort id = (ushort)cpu.R[2];
        ushort type = (ushort)cpu.R[3];
        uint sp = cpu.R[ArmCpu.Sp];
        uint buffer = mem.Read32(sp), lengthPlace = mem.Read32(sp + 4);
        if (!_resourceFiles.TryGetValue(name, out var file))
            throw new BrewRefusal($"LoadResDataEx of {name}, a file the runtime was not given (AddResourceFile)");
        var found = file.Resources.Where(r => r.Type == type && (ushort)r.Id == id).ToList();
        if (found.Count > 1) throw new BrewRefusal($"{name} holds {found.Count} resources of type 0x{type:x} whose id ends 0x{id:x4}");
        if (found.Count == 0)
        {
            Log.Warn("brew:resource-missing", new { name, id, type });
            return 0;
        }
        var bytes = file.Bytes(found[0]);
        uint length = (uint)bytes.Length;
        if (buffer == SizeOnly)
        {
            mem.Write32(lengthPlace, length);
            return SizeOnly;
        }
        if (buffer != 0 && mem.Read32(lengthPlace) < length) return 0;
        uint target = buffer != 0 ? buffer : Malloc(length);
        if (buffer == 0) _resourceData.Add(target);
        for (int k = 0; k < bytes.Length; k++) mem.Write8(target + (uint)k, bytes[k]);
        mem.Write32(lengthPlace, length);
        Log.Debug("brew:resource", new { name, id, type, length, at = $"0x{target:x8}" });
        return target;
    }

    void FreeResData(uint data)
    {
        if (data == 0) return;
        if (!_resourceData.Remove(data)) throw new BrewRefusal($"FreeResData of 0x{data:x8}, which LoadResDataEx did not allocate");
        Free(data);
    }

    /// <summary>
    /// SPRINTF: the text at <paramref name="format"/> written at <paramref name="dest"/> with its NUL, each
    /// conversion taking the next of the call's arguments (<paramref name="argument"/>, from 0); the characters
    /// written, the NUL apart, are returned, as C's sprintf. The conversions answered are the ones the module's two
    /// format texts hold (<c>x%i</c>, <c>EARNED:%i/%i^</c>) and their plain kin: %i and %d (signed decimal), %u, %c, %s
    /// and %%; any other, a flag, a width or a precision is refused, not guessed.
    /// </summary>
    public int Sprintf(uint dest, uint format, Func<int, uint> argument)
    {
        var mem = Module.Cpu.Mem;
        string text = ReadString(format);
        var made = new System.Text.StringBuilder();
        int taken = 0;
        for (int at = 0; at < text.Length; at++)
        {
            if (text[at] != '%')
            {
                made.Append(text[at]);
                continue;
            }
            char conversion = ++at < text.Length ? text[at] : '\0';
            switch (conversion)
            {
                case 'i' or 'd': made.Append((int)argument(taken++)); break;
                case 'u': made.Append(argument(taken++)); break;
                case 'c': made.Append((char)(argument(taken++) & 0xFF)); break;
                case 's': made.Append(ReadString(argument(taken++))); break;
                case '%': made.Append('%'); break;
                default: throw new BrewRefusal($"SPRINTF of \"{text}\": the conversion %{conversion} is not answered (BrewRuntime.Sprintf)");
            }
        }
        for (int k = 0; k < made.Length; k++) mem.Write8(dest + (uint)k, (byte)made[k]);
        mem.Write8(dest + (uint)made.Length, 0);
        Log.Debug("brew:sprintf", new { format = text, made = made.ToString(), arguments = taken, at = UpTimeMs });
        return made.Length;
    }

    /// <summary>A NUL-ended byte string of the applet's: a file name.</summary>
    string ReadString(uint address)
    {
        var text = new System.Text.StringBuilder();
        for (uint k = 0; k < 256; k++)
        {
            byte b = Module.Cpu.Mem.Read8(address + k);
            if (b == 0) return text.ToString();
            text.Append((char)b);
        }
        throw new BrewRefusal($"a string at 0x{address:x8} longer than 256 bytes");
    }

    /// <summary>A bitmap, its count 1: an IDIB in its object's memory, its pixels zeroed in the pixels' region.</summary>
    // SetClipRect, GetClipRect (AEEIDisplay.h): an AEERect, four int16 (x, y, dx, dy); the game saves the clip, sets
    // its own around a draw and sets the saved one back (0xAC5C-0xAD20)
    internal void SetClipRect(uint rect)
    {
        var mem = Module.Cpu.Mem;
        _clip = rect == 0 ? null : ((short)mem.Read16(rect), (short)mem.Read16(rect + 2), (short)mem.Read16(rect + 4), (short)mem.Read16(rect + 6));
        var clip = Clip;
        if (Log.TraceOn) Log.Trace("brew:clip", new { clip.X, clip.Y, clip.Width, clip.Height });
    }

    internal void GetClipRect(uint rect)
    {
        var mem = Module.Cpu.Mem;
        var clip = Clip;
        mem.Write16(rect, (ushort)clip.X);
        mem.Write16(rect + 2, (ushort)clip.Y);
        mem.Write16(rect + 4, (ushort)clip.Width);
        mem.Write16(rect + 6, (ushort)clip.Height);
    }

    // IBitmap_FillRect (AEEIBitmap.h): AEE_RO_COPY and AEE_RO_XOR fill, the part outside the bitmap ignored; colour 0
    // with AEE_RO_TRANSPARENT is IBitmap_Invalidate, which widens the phone's dirty rectangle and draws nothing: the
    // runtime takes the whole screen at each Update (the converter 0x1030 calls it at 0x1798 after writing pixels)
    internal uint FillRect(uint bitmap, uint rect, ushort colour, uint rop)
    {
        var mem = Module.Cpu.Mem;
        int x = (short)mem.Read16(rect), y = (short)mem.Read16(rect + 2), dx = (short)mem.Read16(rect + 4), dy = (short)mem.Read16(rect + 6);
        if (rop == RasterTransparent)
        {
            if (Log.TraceOn) Log.Trace("brew:invalidate", new { bitmap = $"0x{bitmap:x8}", x, y, dx, dy });
            return 0;
        }
        if (rop != RasterCopy && rop != RasterXor) throw new BrewRefusal($"FillRect with raster op {rop}: only copy, xor and the transparent Invalidate are read");
        Paint(bitmap, x, y, x + dx, y + dy, colour, rop == RasterXor);
        if (Log.TraceOn) Log.Trace("brew:fill", new { bitmap = $"0x{bitmap:x8}", x, y, dx, dy, colour, rop });
        return 0;
    }

    // IDisplay_DrawRect (AEEIDisplay.h): into the destination within the clip rectangle; IDF_RECT_FILL fills with
    // clrFill, IDF_RECT_FRAME draws the outer border in clrFrame, a NULL rectangle with IDF_RECT_FILL is the whole
    // clip and without it an empty rectangle (the game fills its backgrounds so, 0xE278-0xE2A0)
    internal void DrawRect(uint rect, uint frame, uint fill, uint flags)
    {
        if ((flags & RectInvert) != 0) throw new BrewRefusal("DrawRect with IDF_RECT_INVERT: not read yet");
        var mem = Module.Cpu.Mem;
        var clip = Clip;
        int x, y, dx, dy;
        if (rect != 0) (x, y, dx, dy) = ((short)mem.Read16(rect), (short)mem.Read16(rect + 2), (short)mem.Read16(rect + 4), (short)mem.Read16(rect + 6));
        else if ((flags & RectFill) != 0) (x, y, dx, dy) = clip;
        else return;
        int left = Math.Max(x, clip.X), top = Math.Max(y, clip.Y);
        int right = Math.Min(x + dx, clip.X + clip.Width), bottom = Math.Min(y + dy, clip.Y + clip.Height);
        if ((flags & RectFill) != 0) Paint(Destination, left, top, right, bottom, BrewDib.Native(fill), false);
        if ((flags & RectFrame) != 0 && dx > 0 && dy > 0)
        {
            ushort colour = BrewDib.Native(frame);
            // the four sides, each kept within the clip
            Paint(Destination, left, Math.Max(top, y), right, Math.Min(bottom, y + 1), colour, false);
            Paint(Destination, left, Math.Max(top, y + dy - 1), right, Math.Min(bottom, y + dy), colour, false);
            Paint(Destination, Math.Max(left, x), top, Math.Min(right, x + 1), bottom, colour, false);
            Paint(Destination, Math.Max(left, x + dx - 1), top, Math.Min(right, x + dx), bottom, colour, false);
        }
        if (Log.TraceOn) Log.Trace("brew:rect", new { x, y, dx, dy, frame = $"0x{frame:x8}", fill = $"0x{fill:x8}", flags });
    }

    /// <summary>The IDisplay_BitBlt calls handed a NULL source, each answered by drawing nothing: a count for the
    /// log and the tests, no part of the run's state.</summary>
    public long NullBlits { get; private set; }

    readonly BrewRows _rows = new();

    // IDisplay_BitBlt (AEEIDisplay.h): the source's rectangle at xSrc, ySrc, its size cut to the source's, into the
    // destination at x, y within the clip; AEE_RO_TRANSPARENT leaves the pixels whose raw value is the source's
    // ncTransparent (AEEIDIB.h); the game's helper 0x1880 calls it (0x18D0)
    internal void BitBlt(int x, int y, int width, int height, uint source, int xSource, int ySource, uint rop)
    {
        var mem = Module.Cpu.Mem;
        if (source == 0)
        {
            // a NULL source draws nothing (docs/invented-values.md, "The runtime"): the game's draw helper 0xC3A4
            // checks its picture record, not the record's bitmap, which its loader leaves at 0
            NullBlits++;
            if ((NullBlits & (NullBlits - 1)) == 0)    // the 1st, 2nd, 4th, 8th…: a draw a frame would flood the log
                Log.Warn("brew:blit-null", new { count = NullBlits, x, y, width, height, xSource, ySource, rop, at = UpTimeMs, cpu = Module.RegistersAndStack(), why = "IDisplay_BitBlt was handed no bitmap: nothing is drawn" });
            return;
        }
        if (!_bitmaps.ContainsKey(source)) throw new BrewRefusal($"BitBlt from 0x{source:x8}, no bitmap of the runtime's");
        if (rop != RasterCopy && rop != RasterTransparent) throw new BrewRefusal($"BitBlt with raster op {rop}: only copy and transparent are read");
        uint dib = Destination;
        if (mem.Read8(dib + BrewDib.Depth) != BrewDib.NativeDepth) throw new BrewRefusal($"BitBlt into a bitmap of depth {mem.Read8(dib + BrewDib.Depth)}: only the phone's 16 bits are read yet");
        width = Math.Min(width, mem.Read16(source + BrewDib.Width) - xSource);
        height = Math.Min(height, mem.Read16(source + BrewDib.Height) - ySource);
        uint transparent = mem.Read32(source + BrewDib.Transparent);
        var clip = Clip;
        // the rows and columns of the rectangle inside the source and the clip
        int first = Math.Max(Math.Max(0, -xSource), clip.X - x), columns = Math.Min(width, clip.X + clip.Width - x) - first;
        int top = Math.Max(Math.Max(0, -ySource), clip.Y - y), rows = Math.Min(height, clip.Y + clip.Height - y) - top;
        _rows.Blit(mem, new BrewPicture(mem, source), xSource + first, ySource + top, new BrewPicture(mem, dib), x + first, y + top, columns, rows,
            rop == RasterTransparent ? transparent : null);
        if (Log.TraceOn) Log.Trace("brew:blit", new { x, y, width, height, source = $"0x{source:x8}", xSource, ySource, rop });
    }

    /// <summary>
    /// ITRANSFORM_TransformBltSimple for the one case the game asks (0xE4A8-0xE500): the source's rectangle turned 270
    /// degrees counter-clockwise about its centre, opaque, into the transform's bitmap. As the SDK's
    /// <c>OEMTransform_generic.h</c> (case 0x03): the turned picture's corner is <paramref name="x"/> + (width - height) / 2,
    /// <paramref name="y"/> - (width - height) / 2, it is height wide and width tall, and its pixel (column, row) is the
    /// source's (row, height - 1 - column); what falls outside the bitmap is not drawn. SUCCESS (0). Another
    /// transform or composite, or a source rectangle past its bitmap (which the SDK clips in a way not read), stops the
    /// run as a <see cref="BrewRefusal"/>.
    /// </summary>
    internal uint TransformBlt(uint transform, int x, int y, uint source, int xSource, int ySource, int width, int height, ushort how, byte composite)
    {
        var mem = Module.Cpu.Mem;
        if (!_transforms.TryGetValue(transform, out uint dib)) throw new BrewRefusal($"TransformBltSimple on 0x{transform:x8}, no transform of the runtime's");
        if (!_bitmaps.ContainsKey(source)) throw new BrewRefusal($"TransformBltSimple from 0x{source:x8}, no bitmap of the runtime's");
        if (how != TransformRotate270 || composite != CompositeOpaque)
            throw new BrewRefusal($"TransformBltSimple with transform {how} and composite {composite}: only 270 degrees, opaque, is read");
        if (mem.Read8(dib + BrewDib.Depth) != BrewDib.NativeDepth) throw new BrewRefusal($"TransformBltSimple into a bitmap of depth {mem.Read8(dib + BrewDib.Depth)}: only the phone's 16 bits are read yet");
        if (xSource < 0 || ySource < 0 || width <= 0 || height <= 0 || xSource + width > mem.Read16(source + BrewDib.Width) || ySource + height > mem.Read16(source + BrewDib.Height))
            throw new BrewRefusal($"TransformBltSimple of {width}x{height} from ({xSource}, {ySource}): a rectangle past its bitmap is not read");
        int half = (width - height) / 2, left = x + half, top = y - half;
        int columns = mem.Read16(dib + BrewDib.Width), rows = mem.Read16(dib + BrewDib.Height);
        uint pixels = mem.Read32(dib + BrewDib.Pixels);
        int pitch = (short)mem.Read16(dib + BrewDib.Pitch);
        var picture = new BrewPicture(mem, source);
        for (int row = 0; row < width; row++)
        {
            int ty = top + row;
            if (ty < 0 || ty >= rows) continue;
            for (int column = 0; column < height; column++)
            {
                int tx = left + column;
                if (tx < 0 || tx >= columns) continue;
                mem.Write16(pixels + (uint)(ty * pitch + 2 * tx), picture.NativeOf(picture.Value(xSource + row, ySource + height - 1 - column)));
            }
        }
        if (Log.TraceOn) Log.Trace("brew:transform-blit", new { x, y, width, height, source = $"0x{source:x8}", into = $"0x{dib:x8}" });
        return 0;
    }

    // the pixels of [left, right) x [top, bottom), within the bitmap, set to colour or xored with it
    void Paint(uint bitmap, int left, int top, int right, int bottom, ushort colour, bool xor)
    {
        var mem = Module.Cpu.Mem;
        if (mem.Read8(bitmap + BrewDib.Depth) != BrewDib.NativeDepth) throw new BrewRefusal($"a fill into a bitmap of depth {mem.Read8(bitmap + BrewDib.Depth)}: only the phone's 16 bits are read yet");
        uint pixels = mem.Read32(bitmap + BrewDib.Pixels), pitch = mem.Read16(bitmap + BrewDib.Pitch);
        right = Math.Min(right, (int)mem.Read16(bitmap + BrewDib.Width));
        bottom = Math.Min(bottom, (int)mem.Read16(bitmap + BrewDib.Height));
        left = Math.Max(0, left);
        for (int row = Math.Max(0, top); row < bottom; row++) _rows.Fill(mem, pixels + (uint)row * pitch + (uint)left * 2, right - left, colour, xor);
    }

    // IDisplay_Update (AEEIDisplay.h): the phone shows the screen's picture; a deferred update is shown the same way,
    // the runtime having no refresh of its own to wait for (docs/invented-values.md, "The runtime")
    void Update(bool deferred)
    {
        Frame = BrewDib.ReadPixels(Module.Cpu.Mem, Screen);
        Updates++;
        if (Updates == 1) Log.Info("brew:first-frame", new { at = UpTimeMs, deferred });
        else if (Log.TraceOn) Log.Trace("brew:update", new { at = UpTimeMs, deferred, updates = Updates });
    }

    internal uint NewBitmap(ushort width, ushort height, byte depth, byte scheme)
    {
        uint bitmap = Module.NewObject(BitmapTable);
        _references[bitmap] = 1;
        _bitmaps[bitmap] = (width, height);
        uint bytes = BrewDib.RowBytes(width, depth) * height;
        uint pixels = bytes == 0 ? 0 : _pixelsNext;
        if (_pixelsNext + bytes > PixelsBase + PixelsSize)
            throw new BrewRefusal($"a {width}x{height} bitmap runs past the pixels' 0x{PixelsSize:x} bytes");
        _pixelsNext += bytes;
        BrewDib.Write(Module.Cpu.Mem, bitmap, pixels, width, height, depth, scheme);
        Log.Debug("brew:bitmap", new { bitmap = $"0x{bitmap:x8}", width, height, depth, pixels = $"0x{pixels:x8}" });
        return bitmap;
    }

    /// <summary>A new picture of <paramref name="width"/> by <paramref name="height"/> at <paramref name="result"/>,
    /// SUCCESS (0).</summary>
    uint CreateCompatibleBitmap(uint result, ushort width, ushort height)
    {
        if (width == 0 || height == 0) throw new BrewRefusal($"CreateCompatibleBitmap of {width}x{height}: what the phone answers is not read yet");
        Module.Cpu.Mem.Write32(result, NewBitmap(width, height, BrewDib.NativeDepth, BrewDib.Scheme565));
        return 0;
    }

    int Reference(uint obj, int change)
    {
        if (!_references.TryGetValue(obj, out int count)) throw new BrewRefusal($"AddRef or Release of 0x{obj:x8}, no object of the runtime's");
        if (count + change < 0) throw new BrewRefusal($"Release of 0x{obj:x8} past its last reference");
        _references[obj] = count + change;
        if (count + change == 0 && Log.TraceOn) Log.Trace("brew:released", new { obj = $"0x{obj:x8}" });
        return count + change;
    }

    /// <summary>The screen's width and height into the struct's first two halfwords, the only fields the code reads at
    /// a fixed offset so far; the rest keep what the applet put there (docs/invented-values.md, "The runtime").</summary>
    void GetDeviceInfo(uint info)
    {
        var mem = Module.Cpu.Mem;
        mem.Write16(info, ScreenWidth);
        mem.Write16(info + 2, ScreenHeight);
        Log.Info("brew:device-info", new { info = $"0x{info:x8}", width = ScreenWidth, height = ScreenHeight });
    }

    /// <summary>The table name of a class's object: its id, until the class is named from the code's use of it.</summary>
    public static string ClassTable(uint classId) => $"class 0x{classId:x8}";

    /// <summary>GetRand: <paramref name="size"/> bytes at <paramref name="dest"/>, each 8 from one SplitMix64 step
    /// taken low byte first.</summary>
    internal void GetRand(uint dest, int size)
    {
        var mem = Module.Cpu.Mem;
        for (int k = 0; k < size; k += 8)
        {
            _random += 0x9E3779B97F4A7C15;
            ulong z = _random;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
            z ^= z >> 31;
            for (int b = 0; b < 8 && k + b < size; b++) mem.Write8(dest + (uint)(k + b), (byte)(z >> (8 * b)));
        }
        if (Log.TraceOn) Log.Trace("brew:rand", new { dest = $"0x{dest:x8}", size });
    }

    uint Malloc(uint size)
    {
        if ((size & SizeTopBit) != 0)
            throw new BrewRefusal($"MALLOC of 0x{size:x8}: the top bit (ALLOC_NO_ZMEM's place?) is not read yet");
        uint address = _heapNext;
        uint next = (address + Math.Max(size, 1u) + 7) & ~7u;
        if (next > HeapBase + HeapSize || next < address)
            throw new BrewRefusal($"MALLOC of 0x{size:x} at 0x{address:x8} runs past the heap's 0x{HeapSize:x} bytes");
        _heapNext = next;
        _blocks.Add((address, size, false));
        Log.Debug("brew:malloc", new { size, address = $"0x{address:x8}" });
        return address;
    }

    void Free(uint address)
    {
        if (address == 0) return;
        for (int k = 0; k < _blocks.Count; k++)
        {
            if (_blocks[k].Address != address) continue;
            if (_blocks[k].Freed) throw new BrewRefusal($"FREE of 0x{address:x8} twice");
            _blocks[k] = (address, _blocks[k].Size, true);
            Log.Debug("brew:free", new { address = $"0x{address:x8}" });
            return;
        }
        throw new BrewRefusal($"FREE of 0x{address:x8}, which MALLOC never returned");
    }
}

/// <summary>The applet or its module reported a failure, or asked what the runtime cannot honour.</summary>
public sealed class BrewRefusal(string message) : Exception(message);
