using System.Collections.Concurrent;

namespace SoundNation.App.Tests.Updates;

/// <summary>
/// Records progress reports as they arrive (unlike <see cref="Progress{T}"/>, which posts them later).
/// </summary>
internal sealed class RecordingProgress : IProgress<int>
{
    private readonly ConcurrentQueue<int> _values = new();

    public IReadOnlyList<int> Values => [.. _values];

    public void Report(int value) => _values.Enqueue(value);
}
