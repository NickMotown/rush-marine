namespace Core.Audio;

/// <summary>
/// A game's sound as rendered samples (MM9's wave sounds): the shell steps it once per simulation tick that ran,
/// then asks it for that tick's samples at its own rate. The NES games' APU path stays <c>IAudioSource</c>.
/// </summary>
public interface ISampleSource
{
    /// <summary>The rate the samples are rendered at.</summary>
    int SampleRate { get; }

    /// <summary>Takes the tick's sound requests (once per stepped tick, before its samples).</summary>
    void Step();

    /// <summary>Renders the next <c>output.Length</c> mono samples, in −1-1.</summary>
    void Render(Span<float> output);
}

/// <summary>
/// A sample source that can also render its two sides apart (the Game Boy's NR51 routes each channel left or
/// right): the shell plays <see cref="RenderStereo"/> while <see cref="Stereo"/> is set, else
/// <see cref="ISampleSource.Render"/>'s mono mix.
/// </summary>
public interface IStereoSampleSource : ISampleSource
{
    /// <summary>Whether the shell plays the two sides apart (the player's choice, set before the first tick).</summary>
    bool Stereo { get; set; }

    /// <summary>Renders the next <c>left.Length</c> samples of each side, in −1-1 (<paramref name="right"/> the same
    /// length), in <see cref="ISampleSource.Render"/>'s place for a tick.</summary>
    void RenderStereo(Span<float> left, Span<float> right);
}

/// <summary>A simulation whose sound needs nothing but itself to render as samples (the DOS games' PC speaker,
/// the DOS family library's speaker samples): the shell plays what <see cref="CreateSamples"/> gives through the same
/// <see cref="ISampleSource"/> path as MM9's.</summary>
public interface ISampleSim
{
    /// <summary>A renderer of this sim's sound, created once when its session starts.</summary>
    ISampleSource CreateSamples();
}
