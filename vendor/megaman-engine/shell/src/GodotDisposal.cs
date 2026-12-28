using Godot;

namespace Game;

/// <summary>
/// Releases Godot objects on the main thread. A texture, material or shader whose last C# reference is
/// dropped is released by the .NET finalizer thread, inside Godot's instance bindings while the main thread creates
/// new ones: that race corrupted the runtime at random (runtime_interop.cpp's gchandle FATAL, "Invalid Program").
/// A node that owns such objects disposes them here when it is freed (<see cref="GodotObject.NotificationPredelete"/>).
/// </summary>
public static class GodotDisposal
{
    /// <summary>Objects disposed through here since the start, logged by perf:cpu.</summary>
    public static long Disposed { get; private set; }

    public static void Dispose(IEnumerable<GodotObject?> objects)
    {
        foreach (var o in objects)
        {
            if (o is null || !GodotObject.IsInstanceValid(o)) continue;
            o.Dispose();
            Disposed++;
        }
    }

    public static void Dispose(params GodotObject?[] objects) => Dispose((IEnumerable<GodotObject?>)objects);

    /// <summary>A material and its shader.</summary>
    public static void DisposeMaterial(Material? material)
    {
        if (material is ShaderMaterial shaded) Dispose(shaded.Shader, shaded);
        else Dispose(material);
    }
}

/// <summary>Objects several nodes share (SpriteLayer's twins, PanelView's two passes): disposed when the last user is
/// freed.</summary>
public sealed class SharedUsers
{
    int _users;

    public void Join() => _users++;

    /// <summary>True when the caller was the last user, so the shared objects go now.</summary>
    public bool Leave() => --_users == 0;
}
