using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// What happened in the game since the last tick, as the sounds we play for it: the 1.0.7 code
/// loads none of its seven sounds, so nothing in it asks for one; each event is read here from the applet's record,
/// once a tick, by comparing its fields with the tick before (docs/findings/rushmarine-2026-12.md, "The events";
/// which sound for which event: docs/invented-values.md, "The effects"). As the pause menu opens, the sounds in
/// flight are cut. It reads the run and changes nothing of it,
/// and is no part of the run's state: the first tick read only records the fields.
/// </summary>
public sealed class RushMarineEvents
{
    static Core.Log.Logger Log => Core.Log.Log.For(RushMarineGame.Game);

    /// <summary>The sounds, in the order of <see cref="Ids"/>: the raw resources 0x12232B to 0x122331.</summary>
    public const int Shot = 0, Refill = 1, Life = 2, Damage = 3, Change = 4, Pause = 5, Clink = 6;

    /// <summary>The seven QCP resources of the game's .bar (docs/findings, "The sounds").</summary>
    public static readonly IReadOnlyList<uint> Ids = [0x12232B, 0x12232C, 0x12232D, 0x12232E, 0x12232F, 0x122330, 0x122331];

    // the applet's fields (docs/findings, "The events"): each with the code that writes it
    const uint Health = 0x10C;                  // halfword, 100 at most; a hit stores it at 0x9044
    const uint Lives = 0x10E;                   // halfword; the extra life's item adds one at 0x24AEC
    const uint BusterTime = 0xE0, WeaponTime = 0xE8;    // the clock at the player's last shot, stamped at 0x10FE8, 0x11068
    const uint Weapon = 0x384;                  // halfword, 0 the buster; set by 0xEC38
    const uint Menu = 0x414;                    // the menu open; 0x1537C writes it
    const uint Cursor = 0xE24;                  // the menu's cursor; moved at 0x17028, 0x1708C, 0x1719C
    const uint Pending = 0x490;                 // three halfwords: health, ammo, the boss's bar still to fill (0x11530)
    const uint SoundOn = 0xF89;                 // byte: the options' SOUND row (0x17354-0x1736C); the music reads it at 0x16488
    const uint Shots = 0x464, Enemies = 0x470;  // pointers to the two tables, 30 records each
    const int Records = 30;
    const uint ShotSize = 204, ShotLive = 0x30, ShotDeflected = 0x32;       // 0x10FC8 sets live; 0x8C40 sets deflected
    const uint EnemySize = 236, EnemyKind = 0xC8, EnemyHealth = 0xD0;       // 0x8D58 stores the health after a hit
    const int MenuPause = 14, MenuStages = 22, ScreenMenus = 2;

    readonly BrewRuntime _runtime;
    readonly List<BrewEffectRequest> _asked = [];
    readonly bool[] _deflected = new bool[Records];
    readonly (int Kind, int Health)[] _enemies = new (int, int)[Records];
    bool _read;
    int _screen, _health, _lives, _weapon, _menu, _cursor;
    ulong _shotTime;
    bool _filling, _refilling, _sound;

    public RushMarineEvents(BrewRuntime runtime) => _runtime = runtime;

    /// <summary>The sounds the tick just stepped asks for: read once a tick, after it.</summary>
    public IReadOnlyList<BrewEffectRequest> Read()
    {
        _asked.Clear();
        var mem = _runtime.Module.Cpu.Mem;
        uint a = _runtime.Applet;
        if (a == 0) return _asked;
        int screen = (short)mem.Read16(a + RushMarineGame.ScreenState), health = (short)mem.Read16(a + Health), lives = (short)mem.Read16(a + Lives);
        int weapon = (short)mem.Read16(a + Weapon), menu = (int)mem.Read32(a + Menu), cursor = (int)mem.Read32(a + Cursor);
        // the two times' low words (the phone's clock in milliseconds, the word +0x3FC): either moving is a shot
        ulong shotTime = (ulong)mem.Read32(a + BusterTime) << 32 | mem.Read32(a + WeaponTime);
        bool filling = mem.Read16(a + Pending) != 0 || mem.Read16(a + Pending + 2) != 0 || mem.Read16(a + Pending + 4) != 0;
        bool play = screen == RushMarineGame.ScreenPlay && _screen == RushMarineGame.ScreenPlay;
        if (_read)
        {
            if (play && shotTime != _shotTime) Ask(Shot, "a shot fired");
            if (play && health < _health) Ask(Damage, "Mega Man hit");
            if (play && lives == _lives + 1) Ask(Life, "an extra life");
            // a full bar's refill is cleared on its first step (0x115CC-0x115FC): the sound waits for a second tick
            // none starts in a menu: the pause cut it, and a refill the pause interrupted is asked again in the play
            if (filling && _filling && !_refilling && screen != ScreenMenus)
            {
                Ask(Refill, "a refill lasts");
                _refilling = true;
            }
            if (!filling && _refilling)
            {
                _asked.Add(new BrewEffectRequest(Refill, Stop: true));
                _refilling = false;
            }
            if (weapon != _weapon && (weapon != 0 || screen == ScreenMenus)) Ask(Change, "the weapon changed");
            if (screen == ScreenMenus && menu == MenuStages && _menu == MenuStages && cursor != _cursor) Ask(Change, "the stage's cursor moved");
            if (screen == ScreenMenus && _screen == RushMarineGame.ScreenPlay && menu == MenuPause)
            {
                Hush();
                Ask(Pause, "the pause menu opens");
            }
        }
        Tables(mem, a, play && _read);
        // the game's SOUND option off: no sound starts, and the refill's is cut
        if (mem.Read8(a + SoundOn) == 0)
        {
            _asked.RemoveAll(asked => !asked.Stop);
            if (_sound) _asked.Add(new BrewEffectRequest(Refill, Stop: true));
        }
        _sound = mem.Read8(a + SoundOn) != 0;
        (_screen, _health, _lives, _weapon, _menu, _cursor, _shotTime, _filling, _read) = (screen, health, lives, weapon, menu, cursor, shotTime, filling, true);
        return _asked;
    }

    // every sound in flight cut, the game's own music being paused by its menu's tick (0x16D1C, 0x18DE4); the
    // refill's only where it was asked, its voice the only one that would be there
    void Hush()
    {
        foreach (int sound in (ReadOnlySpan<int>)[Shot, Life, Damage, Change, Clink])
            _asked.Add(new BrewEffectRequest(sound, Stop: true));
        if (_refilling) _asked.Add(new BrewEffectRequest(Refill, Stop: true));
        _refilling = false;
    }

    // the shots and the enemies: a live shot newly deflected clinks; an enemy of the same kind with less health was hit
    void Tables(ArmMemory mem, uint a, bool compare)
    {
        uint shots = mem.Read32(a + Shots), enemies = mem.Read32(a + Enemies);
        bool clink = false, hit = false;
        for (uint k = 0; k < Records; k++)
        {
            bool deflected = shots != 0 && mem.Read8(shots + k * ShotSize + ShotLive) != 0 && mem.Read8(shots + k * ShotSize + ShotDeflected) != 0;
            clink |= deflected && !_deflected[k];
            _deflected[k] = deflected;
            var enemy = enemies == 0 ? (0, 0) : ((int)mem.Read32(enemies + k * EnemySize + EnemyKind), (int)(short)mem.Read16(enemies + k * EnemySize + EnemyHealth));
            hit |= enemy.Item1 == _enemies[k].Kind && enemy.Item2 < _enemies[k].Health && _enemies[k].Health > 0;
            _enemies[k] = enemy;
        }
        if (compare && clink) Ask(Clink, "a shot deflected");
        if (compare && hit) Ask(Damage, "an enemy hit");
    }

    void Ask(int sound, string why)
    {
        foreach (var asked in _asked)
            if (asked.Sound == sound && !asked.Stop) return;
        _asked.Add(new BrewEffectRequest(sound));
        Log.Debug("rushmarine:effect", new { sound, why, at = _runtime.UpTimeMs });
    }
}
