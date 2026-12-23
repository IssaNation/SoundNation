using System.Runtime.InteropServices;

namespace SoundNation.Platform.Windows.Graphics;

/// <summary>
/// Whether this PC has a graphics card that the engine of the voice changer can use.
/// </summary>
public enum NvidiaCheck
{
    /// <summary>It has one.</summary>
    Suitable,

    /// <summary>It has none from NVIDIA, or no driver for it.</summary>
    None,

    /// <summary>Its card is from NVIDIA but older than the GTX 10 series, or has less than 4 GB of memory.</summary>
    TooSmall,

    /// <summary>The card would do, but its driver is too old.</summary>
    OldDriver,

    /// <summary>The driver did not say.</summary>
    Unknown,
}

/// <summary>
/// Asks NVIDIA's driver about the graphics cards, through the library that comes with it (NVML).
/// </summary>
public static partial class NvidiaCards
{
    // The engine's own rules, from configs\config.py of RVC. It counts 0.4 GB more than there is, because cards have a little less than they say.
    private const ulong MinMemoryBytes = 3_865_470_566;
    private static readonly Version MinCapability = new(6, 1);

    // The engine is built for CUDA 12.8. Drivers for an earlier 12 do too.
    private const int MinCuda = 12_000;

    /// <summary>
    /// Looks for a card that will do. It loads a part of the driver, so not on the UI thread.
    /// </summary>
    public static NvidiaCheck Check()
    {
        try
        {
            if (Init() != 0)
            {
                return NvidiaCheck.Unknown;
            }

            try
            {
                return GetDriverCuda(out var cuda) != 0 || GetCount(out var count) != 0 ? NvidiaCheck.Unknown : Judge(cuda, [.. Enumerable.Range(0, (int)count).Select(Read)]);
            }
            finally
            {
                _ = Shutdown();
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // Old drivers have the library elsewhere. All have the other one here.
            return exception is DllNotFoundException && !File.Exists(Path.Combine(Environment.SystemDirectory, "nvcuda.dll")) ? NvidiaCheck.None : NvidiaCheck.Unknown;
        }
    }

    /// <summary>
    /// Says what the cards of a PC are good for.
    /// </summary>
    /// <param name="cuda">The newest CUDA that the driver knows, such as 12080 for 12.8.</param>
    /// <param name="cards">What each card can do and how much memory it has, or <see langword="null"/> for one that did not say.</param>
    internal static NvidiaCheck Judge(int cuda, IReadOnlyCollection<(Version Capability, ulong Memory)?> cards)
    {
        if (cards.Count == 0)
        {
            return NvidiaCheck.None;
        }

        if (!cards.Any(card => card is { } known && known.Capability >= MinCapability && known.Memory >= MinMemoryBytes))
        {
            return cards.Contains(null) ? NvidiaCheck.Unknown : NvidiaCheck.TooSmall;
        }

        return cuda >= MinCuda ? NvidiaCheck.Suitable : NvidiaCheck.OldDriver;
    }

    private static (Version Capability, ulong Memory)? Read(int index) =>
        GetHandle((uint)index, out var card) == 0 && GetCapability(card, out var major, out var minor) == 0 && GetMemory(card, out var memory) == 0
            ? (new(major, minor), memory.Total)
            : null;

    [LibraryImport("nvml.dll", EntryPoint = "nvmlInit_v2")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Init();

    [LibraryImport("nvml.dll", EntryPoint = "nvmlShutdown")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Shutdown();

    [LibraryImport("nvml.dll", EntryPoint = "nvmlSystemGetCudaDriverVersion_v2")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetDriverCuda(out int version);

    [LibraryImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetCount(out uint count);

    [LibraryImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetHandle(uint index, out nint card);

    [LibraryImport("nvml.dll", EntryPoint = "nvmlDeviceGetCudaComputeCapability")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetCapability(nint card, out int major, out int minor);

    [LibraryImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetMemory(nint card, out Memory memory);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Memory
    {
        public readonly ulong Total;
        private readonly ulong _free;
        private readonly ulong _used;
    }
}
