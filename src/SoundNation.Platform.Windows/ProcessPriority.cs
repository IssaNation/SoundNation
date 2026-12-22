using System.ComponentModel;
using System.Diagnostics;

namespace SoundNation.Platform.Windows;

/// <summary>
/// Puts this program before the games and other programs that use all of the processor.
/// </summary>
/// <remarks>
/// For a garbage collection, .NET stops every thread, also the ones that fill the audio buffers, and waits
/// until each has reached a safe point. A thread that gets no processor time does not reach one. With
/// normal priority on a PC whose processor was busy, that took up to four seconds, and the sound was gone
/// that long. This program needs little processor time, so going first costs the others next to nothing.
/// </remarks>
public static class ProcessPriority
{
    /// <summary>
    /// Raises the priority of this process to "above normal". Programs it starts do not inherit that.
    /// </summary>
    /// <returns>Whether Windows allowed it. The program works without it.</returns>
    public static bool Raise()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            process.PriorityClass = ProcessPriorityClass.AboveNormal;
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
