using Core.Display;
using Godot;

namespace Game;

/// <summary>
/// The own app's picture: the game's view draws 1:1 into a frame, and the part of it that is the
/// phone's screen (<see cref="Fill"/>) fills the window, as big as its shape allows, centred on black, at the window's
/// own pixels. It is scaled as megaman-engine's play view scales a game with no filter, "sharp bilinear": whole pixels,
/// and only the last fraction of a step blended.
/// </summary>
public partial class AppScreen : Node2D
{
    const string ShaderCode = """
        shader_type canvas_item;
        uniform vec2 prescale = vec2(1.0);
        uniform vec4 shown = vec4(0.0, 0.0, 1.0, 1.0);   // the frame's pixels drawn: x0, y0, x1, y1

        void fragment() {
            vec2 size = 1.0 / TEXTURE_PIXEL_SIZE;
            vec2 texel = UV * size;
            vec2 region = 0.5 - 0.5 / prescale;
            vec2 d = fract(texel) - 0.5;
            vec2 at = floor(texel) + 0.5 + (d - clamp(d, -region, region)) * prescale;
            at = clamp(at, shown.xy + 0.5, shown.zw - 0.5);
            // the texture's own linear filter does the last fractional step
            COLOR = texture(TEXTURE, at / size);
        }
        """;

    // a SubViewport does not take the project's 2D settings: nearest and pixel snapping given here
    readonly SubViewport _frame = new()
    {
        RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        CanvasItemDefaultTextureFilter = Viewport.DefaultCanvasItemTextureFilter.Nearest,
        Snap2DTransformsToPixel = true,
        Snap2DVerticesToPixel = true,
    };
    readonly ShaderMaterial _sharp = new() { Shader = new Shader { Code = ShaderCode } };
    FramePicture _picture;
    CrtFit _fit;

    /// <summary>Called once, before it enters the tree: <paramref name="view"/>, the game's, draws into a frame of
    /// <paramref name="width"/> columns and the kit's 240 lines.</summary>
    public void Open(Node view, int width)
    {
        _frame.Size = new Vector2I(width, CrtFit.FrameHeight);
        _frame.AddChild(view);
        AddChild(_frame);
        Material = _sharp;
        TextureFilter = TextureFilterEnum.Linear;
    }

    /// <summary>The part of the frame the window shows from now on: the game's ORIENTATION and FULL SCREEN change it.</summary>
    public void Fill(FramePicture picture)
    {
        _picture = picture;
        if (IsInsideTree()) Fit();
    }

    public override void _EnterTree()
    {
        // the bars, and the frame before the phone's first picture
        RenderingServer.SetDefaultClearColor(Colors.Black);
        var window = GetWindow();
        window.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        window.SizeChanged += Fit;
        Fit();
    }

    public override void _ExitTree() => GetWindow().SizeChanged -= Fit;

    void Fit()
    {
        var window = GetWindow().Size;
        _fit = CrtFit.Of(window.X, window.Y, _picture);
        _sharp.SetUniform("prescale", new Vector2(_fit.PrescaleX, _fit.PrescaleY));
        _sharp.SetUniform("shown", new Vector4(_picture.X, _picture.Y, _picture.X + _picture.Width, _picture.Y + _picture.Lines));
        QueueRedraw();
    }

    public override void _Draw() => DrawTextureRectRegion(_frame.GetTexture(), new Rect2(_fit.X, _fit.Y, _fit.Width, _fit.Height),
        new Rect2(_picture.X, _picture.Y, _picture.Width, _picture.Lines));

    // what this node owns goes on the main thread when it is freed, never to the finalizer (GodotDisposal)
    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) GodotDisposal.DisposeMaterial(_sharp);
    }
}
