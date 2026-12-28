namespace Core.Display;

/// <summary>
/// Where the play view goes in a window, as a CRT showed the NES: the 256×240 frame cropped to its middle 224
/// lines (a TV's overscan hid about 8 lines top and bottom), each pixel 8:7 wide (the NTSC pixel aspect, so 256×224
/// shows at ~292.6×224, ~1.31:1), as big as the window allows and centred, the rest black bars. The picture is drawn
/// "sharp bilinear": scaled by an integer per axis with nearest (<see cref="PrescaleX"/>, <see cref="PrescaleY"/>, the
/// largest that fits), then the last fractional step blended, so every pixel column and row is the same size — a
/// nearest scale by a fraction makes some columns one screen pixel wider, which shimmers as the screen scrolls.
/// Display only: the simulation, the replays and the 256×240 render are unchanged.
/// </summary>
public readonly record struct CrtFit(int X, int Y, int Width, int Height, int PrescaleX, int PrescaleY)
{
    public const int FrameWidth = 256, FrameHeight = 240;
    /// <summary>The first line shown and the count: lines 8–231.</summary>
    public const int CropTop = 8, Lines = 224;
    /// <summary>The NTSC pixel aspect, width : height.</summary>
    public const int AspectWide = 8, AspectTall = 7;

    // the picture's own shape is (256 × 8/7) : 224 = 2048 : 1568
    /// <summary>The NES picture in a window of <paramref name="windowWidth"/> × <paramref name="windowHeight"/> pixels.</summary>
    public static CrtFit Of(int windowWidth, int windowHeight) => Of(windowWidth, windowHeight, FramePicture.Nes);

    /// <summary>The part of the frame <paramref name="picture"/> names, at its pixels' shape, in a window of
    /// <paramref name="windowWidth"/> × <paramref name="windowHeight"/> pixels (a Game Boy run's 160 × 144).</summary>
    public static CrtFit Of(int windowWidth, int windowHeight, FramePicture picture) =>
        Fit(windowWidth, windowHeight, (long)picture.Width * picture.AspectWide, (long)picture.Lines * picture.AspectTall, picture.Width, picture.Lines);

    /// <summary>A picture of shape <paramref name="wide"/> : <paramref name="tall"/>, drawn from
    /// <paramref name="sourceWidth"/> × <paramref name="sourceLines"/> pixels, as big as the window allows and centred, its
    /// prescale per axis the largest integer that fits (the emulated systems' pictures too). Integer math, rounded
    /// to the nearest pixel.</summary>
    public static CrtFit Fit(int windowWidth, int windowHeight, long wide, long tall, int sourceWidth, int sourceLines)
    {
        if (windowWidth <= 0 || windowHeight <= 0 || wide <= 0 || tall <= 0 || sourceWidth <= 0 || sourceLines <= 0) return new(0, 0, 0, 0, 1, 1);
        int w, h;
        if (windowWidth * tall <= windowHeight * wide)
        {
            w = windowWidth;
            h = (int)((2 * windowWidth * tall + wide) / (2 * wide));
        }
        else
        {
            h = windowHeight;
            w = (int)((2 * windowHeight * wide + tall) / (2 * tall));
        }
        return new((windowWidth - w) / 2, (windowHeight - h) / 2, w, h, Math.Max(1, w / sourceWidth), Math.Max(1, h / sourceLines));
    }
}

/// <summary>
/// The part of the 256 × 240 frame the play view shows, and the shape of its pixels: columns
/// <see cref="X"/> to <see cref="X"/> + <see cref="Width"/>, lines <see cref="Y"/> to <see cref="Y"/> + <see cref="Lines"/>,
/// each pixel <see cref="AspectWide"/> : <see cref="AspectTall"/>. The frame itself, and every picture saved from it
/// (--shot, the bug report, --write-movie), is the same for every game. A family's own picture is its part's (the Game
/// Boy's: mme-world-gb's <c>GbLine.Picture</c>).
/// </summary>
public readonly record struct FramePicture(int X, int Y, int Width, int Lines, int AspectWide, int AspectTall)
{
    /// <summary>A NES game's: lines 8–231 of the whole frame, at the NTSC 8:7.</summary>
    public static FramePicture Nes => new(0, CrtFit.CropTop, CrtFit.FrameWidth, CrtFit.Lines, CrtFit.AspectWide, CrtFit.AspectTall);

    /// <summary>The whole width of the frame: the side bands and the extra columns are drawn beside it only then.</summary>
    public bool WholeWidth => X == 0 && Width == CrtFit.FrameWidth;
}
