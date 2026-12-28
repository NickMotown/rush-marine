namespace Core.Audio;

/// <summary>Rendered audio to a 16-bit mono PCM WAV file, streamed; the sizes are written on dispose.</summary>
public sealed class WavWriter : IDisposable
{
    readonly FileStream _file;
    readonly BinaryWriter _w;
    long _samples;
    bool _disposed;

    public WavWriter(string path, int sampleRate)
    {
        PathOnDisk = path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _file = new FileStream(path, FileMode.Create, FileAccess.Write);
        _w = new BinaryWriter(_file);
        _w.Write("RIFF"u8); _w.Write(0); _w.Write("WAVE"u8);
        _w.Write("fmt "u8); _w.Write(16); _w.Write((short)1); _w.Write((short)1);
        _w.Write(sampleRate); _w.Write(sampleRate * 2); _w.Write((short)2); _w.Write((short)16);
        _w.Write("data"u8); _w.Write(0);
    }

    public string PathOnDisk { get; }
    public long Samples => _samples;

    public void Write(ReadOnlySpan<float> samples)
    {
        foreach (var s in samples) _w.Write((short)Math.Round(Math.Clamp(s, -1f, 1f) * short.MaxValue));
        _samples += samples.Length;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var data = _samples * 2;
        _w.Seek(4, SeekOrigin.Begin); _w.Write((int)(36 + data));
        _w.Seek(40, SeekOrigin.Begin); _w.Write((int)data);
        _w.Dispose();
    }
}
