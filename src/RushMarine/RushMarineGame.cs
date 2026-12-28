using Core.Display;

namespace Core.Games.ClassicBrew;

/// <summary>
/// Mega Man: Rush Marine as the app runs it: the build it runs, 1.0.7 for the LG AX8600, its
/// files as the download names them, its applet's class and its screen (docs/findings/rushmarine-2026-12.md, "The
/// copies", "The module and the applet's creation").
/// </summary>
public static class RushMarineGame
{
    /// <summary>The game's id: its run's, its sim's and its pack folder's.</summary>
    public const string Game = "rushmarine";

    /// <summary>The program and the resource file the applet loads by this name, beside it.</summary>
    public const string ModFile = "mmassault.mod", BarFile = "mmassaultqcif.bar";

    /// <summary>The General MIDI sound bank the music is played on, in the pack when the extractor was given it
    /// (docs/decisions/2026-12-23-classic-brew-sound-bank.md).</summary>
    public const string SoundBankFile = "soundbank.sf2";

    /// <summary>The save the applet keeps in its directory (docs/findings, "The save").</summary>
    public const string SaveFile = "progress.bin";

    /// <summary>The applet's class, the MIF's: what the phone asks the module's CreateInstance for.</summary>
    public const uint ClassId = 0x01091F5D;

    /// <summary>The 1.0.7 build's handset screen, the LG AX8600's (the download's name).</summary>
    public const ushort Width = 176, Height = 220;

    /// <summary>The most instructions one call into the applet runs before it halts as a hang: the start's picture
    /// conversion runs past 10 million, as the probe bounds every call.</summary>
    public const long MaxInstructions = 200_000_000;

    /// <summary>The applet's screen state, a halfword of its record, and its value in the play, read in the back key's
    /// routine 0x17F14 (0x17F1C-0x17F30: state 3 opens the pause menu, 0x1537C with 14 then state 2;
    /// docs/findings/rushmarine-2026-12.md, "The keys").</summary>
    public const uint ScreenState = 0x474;

    /// <summary><see cref="ScreenState"/> in the play.</summary>
    public const short ScreenPlay = 3;

    /// <summary>The applet's byte for the options' ORIENTATION row, 1 for ROTATED (flipped at 0x181C0-0x181D4 with the
    /// two sizes swapped): the frame's end 0xE41C then turns the 220 × 176 picture onto the screen, and the key checks
    /// 0x122B4 and 0x15F68 read the four directions a quarter turn on (docs/findings, "The rotated screen").</summary>
    public const uint Rotated = 0x4AC;

    /// <summary>Where the phone's screen lies in the 256 × 240 frame: centred, 1:1, its pixels square (an LCD's), as the
    /// Game Boy's picture is placed (docs/invented-values.md, "The run").</summary>
    public static FramePicture Picture => new((CrtFit.FrameWidth - Width) / 2, (CrtFit.FrameHeight - Height) / 2, Width, Height, 1, 1);

    /// <summary>Where the rotated screen's picture lies, shown as the phone turned shows it (<see cref="Landscape"/>):
    /// <see cref="Height"/> wide and <see cref="Width"/> tall, centred as <see cref="Picture"/> is.</summary>
    public static FramePicture LandscapePicture => new((CrtFit.FrameWidth - Height) / 2, (CrtFit.FrameHeight - Width) / 2, Height, Width, 1, 1);

    /// <summary>The widest screen a run takes: the phone's 220 lines at 16:9, the one width the
    /// game was seen on past its own (docs/invented-values.md, "The run").</summary>
    public const ushort WidestWidth = 391;

    /// <summary>The speed a player's run starts at, in tenths (<see cref="RushMarineSim.Speeds"/>,
    /// docs/invented-values.md, "The run"): on the FULL SCREEN, its sound on, as both apps start it.</summary>
    public const int PlayerSpeed = 15;

    /// <summary>The full screen's width for a window <paramref name="windowWidth"/> by <paramref name="windowHeight"/>:
    /// the phone's <see cref="Height"/> lines at the window's shape, rounded, no narrower than the phone's own screen
    /// and no wider than <see cref="WidestWidth"/>.</summary>
    public static ushort WideWidth(int windowWidth, int windowHeight) =>
        windowHeight <= 0 ? Width : (ushort)Math.Clamp((2 * Height * windowWidth + windowHeight) / (2 * windowHeight), Width, WidestWidth);

    /// <summary>Where a screen <paramref name="width"/> wide lies in the frame: the phone's own at <see cref="Picture"/>;
    /// a wider one from the frame's left, at the same lines, the frame widened to hold it (<see cref="FrameExtra"/>).</summary>
    public static FramePicture PictureOf(ushort width) =>
        width == Width ? Picture : new(0, (CrtFit.FrameHeight - Height) / 2, width, Height, 1, 1);

    /// <summary>The columns the frame widens by for a screen <paramref name="width"/> wide: none for the phone's own.</summary>
    public static int FrameExtra(ushort width) => width == Width ? 0 : Math.Max(0, width - CrtFit.FrameWidth);

    /// <summary>
    /// The phone's screen as its holder sees it with the phone turned a quarter turn counter-clockwise, the way the
    /// rotated game is held: the game turns its picture 270 degrees counter-clockwise onto the screen (0xE4D0, where
    /// the screen's pixel (i, j) is the picture's (j, 175 - i)), so the picture's (x, y) is the screen's
    /// (<paramref name="width"/> - 1 - y, x). <paramref name="landscape"/> is <see cref="Height"/> wide, row by row;
    /// <paramref name="width"/> is the screen's, the phone's own when not given.
    /// </summary>
    public static void Landscape(ReadOnlySpan<ushort> frame, Span<ushort> landscape, int width = Width)
    {
        if (frame.Length != width * Height || landscape.Length != width * Height)
            throw new ArgumentException($"a screen of {frame.Length} pixels into {landscape.Length}: both are {width * Height}");
        for (int y = 0; y < width; y++)
            for (int x = 0; x < Height; x++)
                landscape[y * Height + x] = frame[x * width + (width - 1 - y)];
    }
}
