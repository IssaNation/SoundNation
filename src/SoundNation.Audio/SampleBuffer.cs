using System.Runtime.InteropServices;

namespace SoundNation.Audio;

/// <summary>
/// The samples of a sound, in memory the garbage collector does not manage.
/// </summary>
/// <remarks>
/// <para>A library is hundreds of megabytes. As arrays, that made the program keep three to four times as
/// much after a few reloads.</para>
/// <para>The memory is freed once nothing refers to this object any more, and by no call: an audio thread
/// that was given up on can wake up and read it at any time later. So whoever reads <see cref="Span"/> must
/// keep this object, or the clip that has it, alive until done: with <see cref="GC.KeepAlive"/>, unless
/// it is used afterwards anyway.</para>
/// </remarks>
internal sealed unsafe class SampleBuffer
{
    private float* _samples;
    private int _capacity;

    /// <summary>Creates a buffer without samples, with memory for as many as given.</summary>
    public SampleBuffer(int capacity) => Resize(capacity);

    ~SampleBuffer() => Resize(0);

    /// <summary>Gets the number of samples.</summary>
    public int Length { get; private set; }

    /// <summary>Gets the samples. Valid only while this object is alive.</summary>
    public ReadOnlySpan<float> Span => new(_samples, Length);

    /// <summary>Adds samples at the end, and memory if needed. Not while anyone reads.</summary>
    public void Append(ReadOnlySpan<float> samples)
    {
        var length = checked(Length + samples.Length);
        if (length > _capacity)
        {
            Resize((int)Math.Clamp(_capacity * 3L / 2, length, Array.MaxLength));
        }

        samples.CopyTo(new Span<float>(_samples + Length, samples.Length));
        Length = length;
        GC.KeepAlive(this);
    }

    /// <summary>Gives back the memory that no sample uses. Not while anyone reads.</summary>
    public void Trim()
    {
        Resize(Length);
        GC.KeepAlive(this);
    }

    private void Resize(int capacity)
    {
        if (capacity == _capacity)
        {
            return;
        }

        if (capacity == 0)
        {
            NativeMemory.Free(_samples);
            _samples = null;
        }
        else
        {
            _samples = (float*)NativeMemory.Realloc(_samples, (nuint)capacity * sizeof(float));
        }

        // Tells the collector how much this small object holds, or it would see no reason to look for unused ones.
        var added = ((long)capacity - _capacity) * sizeof(float);
        _capacity = capacity;
        if (added > 0)
        {
            GC.AddMemoryPressure(added);
        }
        else
        {
            GC.RemoveMemoryPressure(-added);
        }
    }
}
