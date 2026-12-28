using Core.Games.ClassicBrew;
using Godot;

namespace Game;

/// <summary>
/// Rush Marine's screen: the phone's 176 × 220 picture, 565 pixels, drawn 1:1 where
/// <see cref="RushMarineGame.Picture"/> places it in the 256 × 240 frame, the part the play view then shows. One upload
/// a picture the applet updated (its update count), none for a tick it drew nothing. With the game's ORIENTATION
/// rotated the picture is shown as the turned phone shows it, 220 × 176 (<see cref="RushMarineGame.Landscape"/>), and
/// <see cref="Turned"/> tells the app, which fits the play view to it.
/// The weapon wheel lies over it (<see cref="RushMarineWheelView"/>).
/// </summary>
public partial class RushMarineView : Node2D
{
    byte[] _rgba = [];
    readonly Sprite2D _sprite = new() { Centered = false };
    // the picture's child, so it takes its place and scale and draws in the game's own pixels
    readonly RushMarineWheelView _wheel = new();
    static Core.Log.Logger Log => Core.Log.Log.For(RushMarineGame.Game);
    ushort[] _landscape = [];
    ushort _width;
    ImageTexture? _texture;
    long _shown = -1;
    bool _rotated;

    /// <summary>Told when the game's ORIENTATION turned the picture.</summary>
    public Action<bool>? Turned { get; set; }

    /// <summary>Told the picture's place in the frame each time it changes: the options'
    /// ORIENTATION names the standard, the rotated or the full screen (<see cref="RushMarineGame.PictureOf"/>,
    /// <see cref="RushMarineGame.LandscapePicture"/>), for an app that fits its view to it.</summary>
    public Action<Core.Display.FramePicture>? Fitted { get; set; }

    public RushMarineView()
    {
        var picture = RushMarineGame.Picture;
        _sprite.Position = new Vector2(picture.X, picture.Y);
        _sprite.AddChild(_wheel);
        AddChild(_sprite);
    }

    /// <summary>Shows the applet's screen when it changed since the last call.</summary>
    public void ShowTick(RushMarineSim sim)
    {
        _wheel.ShowTick(sim);
        if (sim.Updates == _shown && _texture is not null) return;
        var frame = sim.Frame;
        ushort across = sim.Runtime.ScreenWidth;
        // before the first update the phone's screen is black, as the frame's own; after a change of the screen's
        // size, the last update's picture is the old size's until the game updates again
        if (frame.Length != across * RushMarineGame.Height) return;
        _shown = sim.Updates;
        bool rotated = sim.Rotated;
        if (rotated != _rotated || across != _width)
        {
            // the pictures differ in size: a new texture, at the picture's place
            bool turned = rotated != _rotated;
            _rotated = rotated;
            _width = across;
            _rgba = new byte[4 * across * RushMarineGame.Height];
            _landscape = new ushort[across * RushMarineGame.Height];
            var picture = rotated && across == RushMarineGame.Width ? RushMarineGame.LandscapePicture : RushMarineGame.PictureOf(across);
            // a wide screen rotated (a run started wide: the options' full screen is never rotated) is shown whole
            // inside the wide picture, made smaller
            float scale = rotated && across != RushMarineGame.Width ? (float)RushMarineGame.Height / across : 1f;
            _sprite.Scale = new Vector2(scale, scale);
            _sprite.Position = scale < 1f
                ? new Vector2(picture.X + (picture.Width - RushMarineGame.Height * scale) / 2, picture.Y)
                : new Vector2(picture.X, picture.Y);
            _sprite.Texture = null;
            GodotDisposal.Dispose(_texture);
            _texture = null;
            Log.Info("rushmarine:picture", new { rotated, width = across, tick = sim.Ticks, picture = $"{picture.Width}x{picture.Lines}@{picture.X},{picture.Y}" });
            if (turned && across == RushMarineGame.Width) Turned?.Invoke(rotated);
            Fitted?.Invoke(picture);
        }
        if (rotated)
        {
            RushMarineGame.Landscape(frame, _landscape, across);
            BrewDib.ToRgba8(_landscape, _rgba);
        }
        else BrewDib.ToRgba8(frame, _rgba);
        int width = rotated ? RushMarineGame.Height : across, height = rotated ? across : RushMarineGame.Height;
        using var image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, _rgba);
        if (_texture is null)
        {
            _texture = ImageTexture.CreateFromImage(image);
            _sprite.Texture = _texture;
        }
        else _texture.Update(image);
    }

    public override void _Notification(int what)
    {
        if (what != NotificationPredelete) return;
        GodotDisposal.Dispose(_texture);
        _texture = null;
    }
}
