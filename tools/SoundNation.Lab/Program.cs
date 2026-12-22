using SoundNation.Platform.Windows;

namespace SoundNation.Lab;

internal static class Program
{
    public static int Main(string[] args)
    {
        // As the app does, so that what is measured here holds for the app.
        ProcessPriority.Raise();
        return LabCommandLine.Run(args, Console.Out, Console.Error);
    }
}
