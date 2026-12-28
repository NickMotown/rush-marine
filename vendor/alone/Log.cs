namespace Core.Log;

// The kit's logger for this repository built alone: the calls the code here makes to
// megaman-engine's core/Shared/Log/LogHub.cs, writing no file and keeping no record. Errors and warnings still reach the
// console. Compiled in place of that file, into vendor/megaman-engine's Core.Shared, by Directory.Build.targets; inside a
// megaman-engine checkout the main app's own logger is compiled, and this file is not.

public enum Level { Trace, Debug, Info, Warn, Error }

public sealed class LogHub
{
    Action<Level, string>? _mirror;

    /// <summary>The lowest level told: Warn at the least, since nothing here keeps the others.</summary>
    public Level MinLevel { get; set; } = Level.Warn;

    /// <summary><paramref name="mirror"/> gets each line told, in place of the error output. There is no
    /// <paramref name="sink"/> here: only null is taken.</summary>
    public void Configure(object? sink, Action<Level, string>? mirror)
    {
        if (sink is not null) throw new ArgumentException("this build writes no log file", nameof(sink));
        _mirror = mirror;
    }

    public Logger For(string module) => new(this, module);

    public bool Enabled(Level level) => level >= Level.Warn && level >= MinLevel;

    internal void Tell(Level level, string module, string evt, object? data)
    {
        if (!Enabled(level)) return;
        string line = $"{module}: {evt} {data}";
        if (_mirror is { } mirror) mirror(level, line);
        else Console.Error.WriteLine($"{level}: {line}");
    }
}

public sealed class Logger
{
    readonly LogHub _hub;
    internal Logger(LogHub hub, string module) { _hub = hub; Module = module; }

    public string Module { get; }
    public bool Enabled(Level level) => _hub.Enabled(level);
    public bool TraceOn => false;
    public void Trace(string evt, object? data = null) { }
    public void Debug(string evt, object? data = null) { }
    public void Info(string evt, object? data = null) { }
    public void Warn(string evt, object? data = null) => _hub.Tell(Level.Warn, Module, evt, data);
    public void Error(string evt, object? data = null) => _hub.Tell(Level.Error, Module, evt, data);
    public void Error(string evt, Exception e, object? data = null) => _hub.Tell(Level.Error, Module, evt, $"{data} {e}");
}

public static class Log
{
    public static LogHub Hub { get; } = new();
    public static Logger For(string module) => Hub.For(module);
}
