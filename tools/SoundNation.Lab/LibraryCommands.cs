using System.Diagnostics;
using System.Globalization;
using SoundNation.Audio.Library;
using SoundNation.Core;
using SoundNation.Core.Library;
using SoundNation.Core.Paths;
using SoundNation.Core.Settings;

namespace SoundNation.Lab;

/// <summary>
/// The <c>library</c> commands: import into a library, list it, load it into memory and give missing
/// sounds their files back. They work only on a library folder named on the command line, never on the
/// user's own, and open no audio device.
/// </summary>
internal static class LibraryCommands
{
    private const int Failed = 1;
    private const string Usage = """
        Usage: SoundNation.Lab library import <files|folders>... --library <folder> [--board <name>]
               SoundNation.Lab library list --library <folder>
               SoundNation.Lab library load --library <folder> [--budget-mb N]
               SoundNation.Lab library relink <folder with the files> --library <folder>
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            return RunAsync(args, output).GetAwaiter().GetResult();
        }
        catch (LabUsageException exception)
        {
            error.WriteLine(exception.Message);
            error.WriteLine(Usage);
            return LabCommandLine.UsageError;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine(exception.Message);
            return Failed;
        }
    }

    private static async Task<int> RunAsync(string[] args, TextWriter output)
    {
        var command = args.FirstOrDefault()?.ToUpperInvariant() ?? throw new LabUsageException("Say what to do with the library.");
        var paths = args.Skip(1).TakeWhile(arg => !arg.StartsWith("--", StringComparison.Ordinal)).ToList();
        string[] options = command switch
        {
            "IMPORT" => ["--library", "--board"],
            "LOAD" => ["--library", "--budget-mb"],
            "LIST" or "RELINK" => ["--library"],
            _ => throw new LabUsageException($"Unknown library command '{args[0]}'."),
        };
        var parsed = LabArguments.Parse(args.Skip(1 + paths.Count), options, []);
        var folder = LibraryFolder(parsed.GetRequired("--library"));
        var isCountRight = command switch
        {
            "IMPORT" => paths.Count > 0,
            "RELINK" => paths.Count == 1,
            _ => paths.Count == 0,
        };
        if (!isCountRight)
        {
            throw new LabUsageException($"Wrong number of files or folders for 'library {args[0]}'.");
        }

        if (command != "IMPORT" && !File.Exists(Path.Combine(folder, SoundLibrary.DocumentFileName)))
        {
            throw new LabUsageException($"There is no library in '{folder}'.");
        }

        var budgetMb = parsed.GetInt("--budget-mb", SoundSettings.DefaultMemoryBudgetMb, 1, SoundSettings.MaxMemoryBudgetMb);
        var library = await SoundLibrary.OpenAsync(folder, log: line => output.WriteLine($"log: {line}"));
        await using (library)
        {
            return command switch
            {
                "IMPORT" => await ImportAsync(library, paths, parsed.GetValue("--board"), output),
                "LIST" => List(library, output),
                "LOAD" => await LoadAsync(library, budgetMb, output),
                _ => await RelinkAsync(library, paths[0], output),
            };
        }
    }

    /// <summary>Gets the full path of a library folder from the command line, and refuses the user's own library.</summary>
    internal static string LibraryFolder(string path)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var own = AppPaths.ForCurrentProcess(AppInfo.FromAssembly(typeof(AppInfo).Assembly).ProductName).LibraryDirectory;
        return string.Equals(folder, own, StringComparison.OrdinalIgnoreCase)
            ? throw new LabUsageException("That is your own SoundNation library. The Lab only works on others.")
            : folder;
    }

    private static async Task<int> ImportAsync(SoundLibrary library, List<string> paths, string? boardName, TextWriter output)
    {
        using var cancel = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, pressed) =>
        {
            pressed.Cancel = true;
            cancel.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            using var cache = new SoundCache(library, new SoundSettings().EffectiveMemoryBudgetBytes, line => output.WriteLine($"log: {line}"));
            var board = boardName is null
                ? null
                : library.Snapshot.Boards.FirstOrDefault(candidate => candidate.Name == boardName) ?? library.AddBoard(boardName);

            var stopwatch = Stopwatch.StartNew();
            var report = await new SoundImporter(library, cache).ImportAsync(paths, board?.Id, cancellationToken: cancel.Token);
            var imported = stopwatch.Elapsed;
            await library.FlushAsync();

            foreach (var result in report.Results)
            {
                if (result.Outcome != SoundImportOutcome.Added || result.Warnings.Count > 0)
                {
                    output.WriteLine($"{result.Outcome}: {result.Path}{(result.Message is null ? "" : $": {result.Message}")}");
                }

                foreach (var warning in result.Warnings)
                {
                    output.WriteLine($"  warning: {warning.Message}");
                }
            }

            if (report.HasMoreFiles)
            {
                output.WriteLine("There were more files than one import takes. The rest was left out.");
            }

            var counts = report.Results.CountBy(result => result.Outcome).Select(count => $"{count.Value} {count.Key}");
            output.WriteLine($"{report.Results.Count} files: {string.Join(", ", counts)}.");
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Import time {imported.TotalMilliseconds:0} ms, decoding {cache.GetStatistics().DecodeTime.TotalMilliseconds:0} ms on all threads together."));
            return report.Results.All(result => result.Outcome is SoundImportOutcome.Added or SoundImportOutcome.AlreadyInLibrary)
                ? LabCommandLine.Success
                : Failed;
        }
        catch (OperationCanceledException)
        {
            output.WriteLine("Cancelled before the first file.");
            return Failed;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    private static int List(SoundLibrary library, TextWriter output)
    {
        foreach (var sound in library.Snapshot.Sounds)
        {
            var details = sound.Analysis is { } analysis
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"{analysis.SourceFormat}, {analysis.Duration.TotalSeconds:0.000} s, gain {PlaybackGain.NormalizationDb(analysis, PlaybackGain.DefaultTargetLufs):+0.0;-0.0;0.0} dB")
                : "not measured";
            output.WriteLine($"{sound.Id}  {library.GetMediaState(sound.Id),-11}  {sound.Name} ({details})");
        }

        foreach (var board in library.Snapshot.Boards)
        {
            output.WriteLine($"Board {board.Name}: {board.Items.Length} sounds");
        }

        output.WriteLine($"{library.Snapshot.Sounds.Length} sounds, {library.Snapshot.Boards.Length} boards.");
        return LabCommandLine.Success;
    }

    private static async Task<int> LoadAsync(SoundLibrary library, int budgetMb, TextWriter output)
    {
        var sounds = library.Snapshot.Sounds;
        var before = ProcessUsage.Read().PrivateBytes;
        using var cache = new SoundCache(library, (long)budgetMb << 20, line => output.WriteLine($"log: {line}"));

        var stopwatch = Stopwatch.StartNew();
        var results = await cache.PreloadAsync(sounds.Select(sound => sound.Id));
        var total = stopwatch.Elapsed;

        for (var i = 0; i < results.Length; i++)
        {
            if (results[i].Outcome != SoundLoadOutcome.Loaded)
            {
                output.WriteLine($"{results[i].Outcome}: {sounds[i].Name}{(results[i].Message is { } message ? $": {message}" : "")}");
            }
        }

        var statistics = cache.GetStatistics();
        var after = ProcessUsage.Read().PrivateBytes;
        GC.Collect();
        output.WriteLine($"{results.Count(result => result.Outcome == SoundLoadOutcome.Loaded)} of {sounds.Length} sounds loaded, {statistics.LoadedSounds} files.");
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Decode time   {statistics.DecodeTime.TotalMilliseconds,8:0} ms, all threads together"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total time    {total.TotalMilliseconds,8:0} ms"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Loaded bytes  {Megabytes(statistics.LoadedBytes),8:0.0} MB of {budgetMb} MB"));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Private bytes {Megabytes(after),8:0.0} MB, {Megabytes(before):0.0} MB before loading, {Megabytes(ProcessUsage.Read().PrivateBytes):0.0} MB after a garbage collection"));
        return results.All(result => result.Outcome is SoundLoadOutcome.Loaded or SoundLoadOutcome.NoRoom) ? LabCommandLine.Success : Failed;
    }

    private static async Task<int> RelinkAsync(SoundLibrary library, string folder, TextWriter output)
    {
        var result = await library.RelinkFromFolderAsync(folder);
        output.WriteLine($"{result.Restored} sounds restored, {result.StillMissing} still missing or damaged.");
        return result.StillMissing == 0 ? LabCommandLine.Success : Failed;
    }

    private static double Megabytes(long bytes) => bytes / (double)(1 << 20);
}
