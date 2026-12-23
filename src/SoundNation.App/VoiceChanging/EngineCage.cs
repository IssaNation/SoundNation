using System.ComponentModel;
using System.Globalization;
using SoundNation.Audio.VoiceChanging;
using SoundNation.Core.VoiceChanging;
using SoundNation.Core.Workers;
using SoundNation.Platform.Windows.Workers;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// Runs the engine of the voice changer in a <see cref="WorkerContainer"/>.
/// </summary>
internal sealed class EngineCage : IEngineCage
{
    private const string HelperFileName = "voice_helper.py";

    private readonly string _name;
    private readonly string _helper;

    /// <param name="productName">The name of the app. A test build has another one, and so a container of its own.</param>
    /// <param name="programFolder">The folder of the app, with the script that the engine's Python runs.</param>
    public EngineCage(string productName, string programFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productName);
        ArgumentException.ThrowIfNullOrWhiteSpace(programFolder);
        _name = $"{productName}.VoiceChanger";
        _helper = Path.Combine(programFolder, HelperFileName);
    }

    public void Open(string engine) => Try("The engine's folder could not be opened to its process", () => WorkerContainer.Create(_name).Open(engine));

    public void Close(string engine) => Try("The engine's folder could not be closed again", () =>
    {
        if (Directory.Exists(engine))
        {
            WorkerContainer.Create(_name).Close(engine);
        }
    });

    public void Delete() => Try("The container could not be removed", () => WorkerContainer.Delete(_name));

    public IWorkerProcess Start(string engine)
    {
        if (!EngineFolder.IsEngine(engine))
        {
            throw new EngineException(VoiceChangingProblem.EngineMissing, "The engine's folder is gone or lacks something.");
        }

        WorkerContainer? container = null;
        Try("The engine's process could not be given what it has to read", () =>
        {
            container = WorkerContainer.Create(_name);

            // An update of the app brings a new file. The folder was opened when the user chose it, but it can have been replaced since.
            foreach (var path in new[] { _helper, engine })
            {
                if (!container.IsOpen(path))
                {
                    container.Open(path);
                }
            }
        });

        try
        {
            return WorkerProcess.Start(Path.Combine(engine, "runtime", "python.exe"), VoiceChanger.Arguments(_helper, engine), VoiceChanger.MemoryBytes, container!);
        }
        catch (Win32Exception exception)
        {
            throw new EngineException(VoiceChangingProblem.Engine, Describe("The engine's process did not start", exception), exception);
        }
    }

    private static void Try(string failure, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception or PlatformNotSupportedException or InvalidOperationException)
        {
            throw new EngineException(VoiceChangingProblem.EngineNotAllowed, Describe(failure, exception), exception);
        }
    }

    // The message of a file's exception has its path.
    private static string Describe(string failure, Exception exception) =>
        string.Create(CultureInfo.InvariantCulture, $"{failure}: {exception.GetType().Name} 0x{(exception as Win32Exception)?.NativeErrorCode ?? exception.HResult:X8}.");
}
