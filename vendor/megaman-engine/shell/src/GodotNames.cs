using Godot;

namespace Game;

/// <summary>
/// The shell's StringNames, made once and kept for the whole run. A string passed where Godot takes a
/// StringName (an action, a shader parameter, a theme item) is converted to a new <see cref="StringName"/> at each call,
/// and that temporary is released by the .NET finalizer thread, in Godot's native code, while the main thread runs the
/// engine: five headless corpus runs died in <c>StringName.Finalize</c> (signal 11), the per-frame input reads making
/// thousands a second at 50× speed. Kept until the engine shuts down, when GodotSharp disposes them on the main thread.
/// </summary>
public static class GodotNames
{
    static readonly Dictionary<string, StringName> Cache = [];

    /// <summary>The run's one StringName for <paramref name="name"/>.</summary>
    public static StringName Of(string name)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(name, out var made)) Cache[name] = made = new StringName(name);
            return made;
        }
    }

    /// <summary>StringNames made so far, logged by perf:godot_objects.</summary>
    public static int Count
    {
        get
        {
            lock (Cache) return Cache.Count;
        }
    }

    /// <summary>Sets a shader parameter with neither temporary left to the finalizer: the cached name, and the Variant
    /// (a texture's holds a reference) disposed here once the material has copied it.</summary>
    public static void SetUniform(this ShaderMaterial material, string name, Variant value)
    {
        material.SetShaderParameter(Of(name), value);
        value.Dispose();
    }
}
