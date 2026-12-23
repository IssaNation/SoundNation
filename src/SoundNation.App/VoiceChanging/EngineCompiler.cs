using System.ComponentModel;
using System.Diagnostics;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// Lets the Python of an engine compile the scripts in there once, which takes some seconds and saves as many at every start.
/// </summary>
/// <remarks>
/// This is the only time that Python runs outside its cage: in there it could not write. It runs none of the scripts, only what is its own,
/// and that is a file whose SHA256 SoundNation knows.
/// </remarks>
internal static class EngineCompiler
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Compiles the scripts. If that does not work, the engine only starts slower.
    /// </summary>
    /// <param name="engine">The full path of the engine's folder.</param>
    /// <param name="log">Records an event.</param>
    /// <param name="cancellation">Ends it.</param>
    public static async Task CompileAsync(string engine, Action<string> log, CancellationToken cancellation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(engine);
        ArgumentNullException.ThrowIfNull(log);

        // -I and -S: without the variables and folders of this PC, and without what a package may want to run at the start.
        var start = new ProcessStartInfo(Path.Combine(engine, "runtime", "python.exe"), ["-I", "-S", "-B", "-m", "compileall", "-q", "-j", "0", "runtime\\Lib\\site-packages", "infer", "tools", "configs", "i18n"])
        {
            WorkingDirectory = engine,
            CreateNoWindow = true,
        };
        try
        {
            using var process = Process.Start(start)!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            limit.CancelAfter(Limit);
            try
            {
                // It uses every core, and the user may be in a game. The processes that it starts get this from it.
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                log(process.ExitCode == 0 ? "The engine's scripts were compiled." : $"The engine's scripts were not all compiled: code {process.ExitCode}.");
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                cancellation.ThrowIfCancellationRequested();
                log("The engine's scripts were not compiled in time.");
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            log($"The engine's scripts could not be compiled: {exception.GetType().Name} 0x{exception.HResult:X8}.");
        }
    }
}
