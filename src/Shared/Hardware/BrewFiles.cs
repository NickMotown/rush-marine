namespace Core.Games.ClassicBrew;

/// <summary>
/// The applet's directory on the phone: a folder of the player's the runtime is given, its files
/// opened by name as <c>IFILEMGR_OpenFile</c> does (the SDK's <c>AEEFile.h</c>: <c>_OFM_READ</c> and
/// <c>_OFM_READWRITE</c> never create a file, <c>_OFM_CREATE</c> only one that did not exist). A file is read whole at
/// its opening and written back whole when it is closed, if it was written to.
/// </summary>
public sealed class BrewFiles
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    /// <summary>The open modes the code uses (the SDK's <c>OpenFileMode</c>).</summary>
    public const uint ModeRead = 0x1, ModeReadWrite = 0x2, ModeCreate = 0x4;

    /// <summary>The folder standing for the applet's directory.</summary>
    public string Folder { get; }

    public BrewFiles(string folder)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"the applet's folder {folder} does not exist: create it first");
        Folder = folder;
    }

    /// <summary>An open file: its bytes, the position, whether it may be written and was.</summary>
    public sealed class Open(string name, List<byte> bytes, bool writable)
    {
        public string Name { get; } = name;
        public List<byte> Bytes { get; } = bytes;
        public bool Writable { get; } = writable;
        public int Position { get; set; }
        public bool Written { get; set; }
    }

    /// <summary>Opens <paramref name="name"/> in <paramref name="mode"/>; null where the phone answers NULL.</summary>
    public Open? OpenFile(string name, uint mode)
    {
        string path = PathOf(name);
        bool exists = File.Exists(path);
        Open? open = mode switch
        {
            ModeRead => exists ? new Open(name, [.. File.ReadAllBytes(path)], false) : null,
            ModeReadWrite => exists ? new Open(name, [.. File.ReadAllBytes(path)], true) : null,
            ModeCreate => exists ? null : new Open(name, [], true) { Written = true },
            _ => throw new BrewRefusal($"OpenFile of {name} in mode 0x{mode:x}: what the phone does is not read yet (docs/findings, \"The save\")"),
        };
        Log.Info("brew:open-file", new { name, mode, exists, opened = open is not null, length = open?.Bytes.Count });
        return open;
    }

    /// <summary>Reads up to <paramref name="count"/> bytes at the position; the bytes read (none at the end).</summary>
    public static byte[] Read(Open file, uint count)
    {
        int n = (int)Math.Min(count, (uint)(file.Bytes.Count - file.Position));
        var read = file.Bytes.GetRange(file.Position, n).ToArray();
        file.Position += n;
        return read;
    }

    /// <summary>Writes <paramref name="bytes"/> at the position, growing the file; the count written (0 read-only).</summary>
    public static uint Write(Open file, byte[] bytes)
    {
        if (!file.Writable) return 0;
        for (int k = 0; k < bytes.Length; k++)
        {
            if (file.Position < file.Bytes.Count) file.Bytes[file.Position] = bytes[k];
            else file.Bytes.Add(bytes[k]);
            file.Position++;
        }
        file.Written = true;
        return (uint)bytes.Length;
    }

    /// <summary>Closes a file: written back whole if it was written to.</summary>
    public void Close(Open file)
    {
        if (!file.Written) return;
        File.WriteAllBytes(PathOf(file.Name), [.. file.Bytes]);
        Log.Info("brew:file-written", new { name = file.Name, length = file.Bytes.Count });
    }

    string PathOf(string name)
    {
        if (name.Length == 0 || name.Contains('/') || name.Contains('\\') || name.Contains("..") || name.Contains(':'))
            throw new BrewRefusal($"a file name {name}: the applet's directories are not read yet");
        return Path.Combine(Folder, name);
    }
}
