using System.Globalization;
using System.IO.Pipes;
using Microsoft.Win32.SafeHandles;
using SkiaSharp;
using SoundNation.App.Editor;
using SoundNation.Audio.Import.Workers;
using SoundNation.Platform.Windows.Workers;

namespace SoundNation.App.Startup;

/// <summary>
/// The program as a process that only decodes files for the app: without a window, the user's data or a log.
/// </summary>
/// <remarks>The app starts it with <see cref="DecodeWorker.Switch"/>, the kind, and the handles of its two pipes.</remarks>
internal static class DecodeWorkerMode
{
    /// <summary>
    /// Gets a value indicating whether this is such a process.
    /// </summary>
    /// <param name="args">The program's arguments.</param>
    public static bool IsIt(string[] args) => args.Length > 0 && args[0] == DecodeWorker.Switch;

    /// <summary>
    /// Does the work of such a process, if this is one.
    /// </summary>
    /// <param name="args">The program's arguments.</param>
    /// <returns>Whether it was one. Then the program must end.</returns>
    public static bool TryRun(string[] args)
    {
        if (!IsIt(args))
        {
            return false;
        }

        WorkerSide.HideErrors();
        if (args is not [_, var kind, var requests, var answers])
        {
            return true;
        }

        if (kind == DecodeWorker.Pictures)
        {
            // Loads the library while it can still be reached.
            _ = SKImageInfo.PlatformColorType;
        }

        WorkerSide.GiveBackRights();

        // Not on this thread: as the program's first it is prepared for windows, and what Windows decodes with is not
        // made for that.
        var thread = new Thread(() => Run(requests, answers)) { Name = "SoundNation decoder" };
        thread.Start();
        thread.Join();
        return true;
    }

    private static void Run(string requests, string answers)
    {
        using var input = new AnonymousPipeClientStream(PipeDirection.In, OpenPipe(requests));
        using var output = new AnonymousPipeClientStream(PipeDirection.Out, OpenPipe(answers));
        DecodeWorker.Run(input, output, WorkerSide.OpenShared, file =>
        {
            var (problem, picture) = PictureDrawing.Draw(file);
            return ((byte)problem, picture);
        });
    }

    private static SafePipeHandle OpenPipe(string handle) => new(nint.Parse(handle, CultureInfo.InvariantCulture), ownsHandle: true);
}
