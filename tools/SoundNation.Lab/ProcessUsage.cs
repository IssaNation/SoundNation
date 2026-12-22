using System.Diagnostics;
using System.Globalization;

namespace SoundNation.Lab;

/// <summary>What the Lab process uses at one moment, to see what grows during a soak.</summary>
internal readonly record struct ProcessUsage(long PrivateBytes, int Threads, int Handles)
{
    public static ProcessUsage Read()
    {
        using var process = Process.GetCurrentProcess();
        return new(process.PrivateMemorySize64, process.Threads.Count, process.HandleCount);
    }

    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"{PrivateBytes / (double)(1 << 20):0.0} MB private, {Threads} threads, {Handles} handles");
}
