namespace Core.Sim;

/// <summary>
/// One of the weapon wheel's eight squares: <see cref="Direction"/> 0-7 clockwise from up (<see cref="WeaponWheel"/>),
/// its weapon's label as the game's own pause-menu tile numbers (one or two), and whether the weapon is owned and is the
/// current one, and optionally Mega Man's two colours with that weapon (NES palette indices): <see cref="Costume"/>, his body
/// colour, the square's fill, and <see cref="Light"/>, his light colour, which the label's white pixels take
/// (white where a game gives none), and <see cref="Weapon"/>, the weapon's own number in its game (the weapon
/// catalogue's, <c>Core.Select.WeaponId</c>), which names the Mega Man Maker icon the square shows, and
/// <see cref="Guest"/>, the mixing guest the square plays ("mm4-6", its donor game and weapon: the loadout's pick it
/// answers), null for the game's own weapon. Drawing data, never hashed.
/// </summary>
public readonly record struct WheelSlot(int Direction, byte[] LetterTiles, bool Owned, bool Current, byte? Costume = null, byte? Light = null,
    int? Weapon = null, string? Guest = null);

/// <summary>
/// A weapon's label as its game's pause menu shows it, read from the game's pack with no sim running (the stage select's
/// weapon pick): its tiles' patterns left to right (64 colour indices 0-3 each, <c>PatternPixels</c>),
/// Mega Man's body colour (<see cref="Costume"/>, the square's fill) and light colour (<see cref="Light"/>, the letter's)
/// wearing it, and the tiles' indices of the window's background and of the letter (as <see cref="IWeaponWheel.WheelBackground"/>
/// and <see cref="IWeaponWheel.WheelLetterIndex"/>). The same data the wheel's squares draw.
/// </summary>
public sealed record WeaponLabel(IReadOnlyList<byte[]> Tiles, byte Costume, byte Light, int Background, int Letter);

/// <summary>
/// A sim the weapon wheel changes weapons in (docs/decisions/2026-11-19-input-weapon-wheel.md): it names its eight
/// squares for the overlay and reads the chosen one from the mask's <see cref="Buttons.WheelField"/>
/// (<see cref="WeaponWheel.Chosen"/>), changing weapon as its L1/R1 step does. A sim without this interface never sees
/// the bits (<see cref="GameSession.Step"/> strips them).
/// </summary>
public interface IWeaponWheel
{
    /// <summary>The sheet pattern number of the pause menu's tile 0 (the pack's sheet, 64 patterns a 1 KB bank), the base
    /// <see cref="WheelSlot.LetterTiles"/> count from.</summary>
    int WheelLetterBase { get; }

    /// <summary>The pause menu's own four colours for the labels (NES palette indices, 0 the window's background): the
    /// tiles are drawn with them as the menu draws them.</summary>
    IReadOnlyList<byte> WheelPalette { get; }

    /// <summary>The colour index (0-3) the menu's window fills a label tile's background with: the square's fill takes
    /// its place. 0 for most games; MM3's window is index 3, its index 0 the letters' black shadow.</summary>
    int WheelBackground => 0;

    /// <summary>The colour index (0-3) of the letter itself in the label tiles: it takes the weapon's light colour, and
    /// every index but this one and <see cref="WheelBackground"/> is drawn black. 1 for most games (read on their
    /// tiles); MM2's letters are index 2, their shading 1.</summary>
    int WheelLetterIndex => 1;

    /// <summary>The eight squares, one per direction 0-7, those the game has no weapon for omitted.</summary>
    IReadOnlyList<WheelSlot> WheelSlots { get; }

    /// <summary>The squares off the eight directions (docs/decisions/2026-12-03-weapon-pick-every-slot-plays.md):
    /// the game's own utilities' entries and the mixing guests sharing an entry with another, each
    /// <see cref="WheelSlot.Direction"/> its choice <see cref="WeaponWheel.FirstOffWheel"/> and up, which the mask's field
    /// carries. Shown only where a loadout places them (<c>Core.Select.StickWheels</c>); none for a game that has none.</summary>
    IReadOnlyList<WheelSlot> OffWheelSlots => [];

    /// <summary>Where Mega Man stands in the 256×240 frame, which the wheel is drawn around; null where there is none.</summary>
    (int X, int Y)? WheelCentre { get; }

    /// <summary>Whether the left stick is the second wheel while the Lab's wheel is on (the directions then come from the
    /// D-pad only); false for a game with one wheel, where the left stick keeps moving the player (the X
    /// games, "the left stick is not a concern for now"). Read through <c>Core.Select.StickWheels.TakesLeftStick</c>.</summary>
    bool LeftStickWheel => true;

    /// <summary>Whether this wheel is the X8 demake's own circle ported (the maintainer: "if it is equivalent to our
    /// radial selection let's use it, and port it to other games"; docs/features/x/weapon-wheel.md §7): a weapon is chosen
    /// the moment the stick reaches it, not on its release (<see cref="WeaponWheel.Read"/>'s <c>onReach</c>), and the overlay
    /// draws it in the demake circle's look. False for the classic games, which keep the release; X1 and X2 answer true.</summary>
    bool DemakeCircle => false;
}

/// <summary>
/// A weapon wheel whose labels are pictures the sim cuts from its game's own sheets (RM7FC's and RM8FC's bitmaps,
/// read from the player's files at startup) rather than pattern tiles: the overlay draws <see cref="WheelPicture"/> in
/// place of <see cref="WheelSlot.LetterTiles"/>, and neither <see cref="IWeaponWheel.WheelLetterBase"/> nor
/// <see cref="IWeaponWheel.WheelPalette"/> is read.
/// </summary>
public interface IWeaponWheelPictures : IWeaponWheel
{
    /// <summary>Every label's size in frame pixels.</summary>
    (int Width, int Height) WheelPictureSize { get; }

    /// <summary>The label of the weapon in <paramref name="direction"/> (0-7), 0xAARRGGBB a pixel row by row (alpha 0
    /// see-through, the square's fill showing), fixed for the run; null where the wheel has no weapon.</summary>
    uint[]? WheelPicture(int direction);

    /// <summary>The label of <paramref name="weapon"/> (<see cref="WheelSlot.Weapon"/>), as <see cref="WheelPicture"/>
    /// (a square stands at its loadout slot's place or off the eight directions, so the shell finds its picture by
    /// the square's weapon, not its direction); null for a weapon the game has no label for.</summary>
    uint[]? WheelPictureOf(int weapon);
}

/// <summary>
/// A weapon wheel whose label tiles the sim reads itself (MM4 from a graphics set's load, MM5 from its raw CHR,
/// MM6 from the CHR-RAM its menu's requests load): the overlay draws <see cref="WheelLetter"/> in place of the pack's sheet
/// at <see cref="IWeaponWheel.WheelLetterBase"/>, which is not read.
/// </summary>
public interface IWeaponWheelPatterns : IWeaponWheel
{
    /// <summary>The pattern the pause menu shows as its tile <paramref name="tile"/>, one of
    /// <see cref="WheelSlot.LetterTiles"/>: 64 colour indices (0-3), row by row (<c>PatternPixels</c>).</summary>
    byte[] WheelLetter(byte tile);
}

/// <summary>
/// A weapon wheel with no weapon pick whose squares off the eight directions (<see cref="IWeaponWheel.OffWheelSlots"/>)
/// go on the left stick by their names (the Mega Man World games), each where the Classic games put their own
/// utility of that name (<c>Core.Select.NativeUtilityWheel</c>: Rush Coil the top centre, Rush Jet the right…), the others
/// filling the sides, then the corners.
/// </summary>
public interface INamedOffWheel : IWeaponWheel
{
    /// <summary>The name of <paramref name="square"/>, one of <see cref="IWeaponWheel.OffWheelSlots"/> ("Rush Coil").</summary>
    string OffWheelName(WheelSlot square);
}
