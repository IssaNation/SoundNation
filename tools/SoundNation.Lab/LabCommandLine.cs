namespace SoundNation.Lab;

/// <summary>
/// The command-line parser. Hand-rolled: the tool has a few commands without options, which
/// does not justify a parsing library and its trimming questions.
/// </summary>
internal static class LabCommandLine
{
    public const int Success = 0;
    public const int UsageError = 2;

    private const string Usage = """
        SoundNation Lab: diagnostics and hardware checks.

        Usage: SoundNation.Lab <command>

        Commands:
          devices   List the active audio endpoints with their ID, name and format.
                    Read-only: it opens no stream and plays nothing.
          info      Show the version, Windows version, .NET runtime and whether this
                    build is compiled to native code.
          audio-check --me <device> --others <device> [options]
                    A short self-test of the audio engine on real devices: quiet tones,
                    recorded back and checked. --library <folder> also plays
                    a tone in each file format from a library. See tools/SoundNation.Lab/README.md.
          audio-soak --minutes N --me <device> --others <device> --mic <device|none> [options]
                    Run the engine for a long time and report glitches every 10 s.
                    --expect-reconnect allows unplugging and replugging a device;
                    --expect-mixed-rates fails if every device is at 48 kHz;
                    --library <folder> also plays the sounds of a library.
          cable-test --others <device> [--end <recording device>] [--guard <recording device>]...
                    The app's test of a virtual cable: a quiet tone into it, and whether
                    it arrives at the other end. Exit code 0 only if it was heard.
          audio-sessions <recording device>
                    List the programs recording from a device. Read-only.
          mixer list
                    List the programs that have sound, as the app's mixer sees them. Read-only.
          mixer try --device <playback device>
                    Check on a silent helper process that the mixer changes volumes and devices
                    and puts them back, also after a crash. It changes no other program.
                    Four minutes.
          output show
                    Print which device Windows plays to by default. Read-only.
          output try --device <playback device> --yes-move-all-sound
                    Check that SoundNation can switch Windows' default device: every program
                    moves to the device for two seconds, and back again, also with Ctrl+C.
          import <files|folders> [--write-wav <folder>] [--worker <SoundNation.exe>] [--json]
                    Decode and measure sound files as the app does: format, length,
                    loudness, gain and warnings. Exit code 1 if a file failed.
                    --worker decodes in a process of that program and shows its memory.
          library import|list|load|relink ... --library <folder>
                    Import into a sound library, list it, load it into memory with times
                    and memory use, or look for missing files. Never uses your own library.
          voice-effects --in <file> --out <file.wav> [--preset <id>]
                    Send a sound file through the app's voice effects, write what others
                    would hear, and print how long the effects take. Opens no audio device.
          voice-changer --yes-open-engine --in <file> --out <file.wav> --engine <folder> --voice <file.pth> [options]
                    Speak a recording through the voice changer at the speed of a microphone,
                    write what others would hear, and measure delay and gaps. It needs the
                    RVC engine and an NVIDIA graphics card. Opens no audio device.
          decoders  List the sound decoders on this PC.
          hotkeys   Print every key and mouse button event the global hotkey listener
                    sees, sample hotkeys firing, and the window in front with its
                    elevation, until Ctrl+C. Prints to this console only.
          help      Show this help.
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Length == 0)
        {
            error.WriteLine(Usage);
            return UsageError;
        }

        if (AudioCommands.TryRun(args, output, error, out var exitCode))
        {
            return exitCode;
        }

        if (string.Equals(args[0], "import", StringComparison.OrdinalIgnoreCase))
        {
            return ImportCommand.Run(args[1..], output, error);
        }

        if (string.Equals(args[0], "library", StringComparison.OrdinalIgnoreCase))
        {
            return LibraryCommands.Run(args[1..], output, error);
        }

        if (string.Equals(args[0], "voice-effects", StringComparison.OrdinalIgnoreCase))
        {
            return VoiceEffectsCommand.Run(args[1..], output, error);
        }

        if (string.Equals(args[0], "voice-changer", StringComparison.OrdinalIgnoreCase))
        {
            return VoiceChangerCommand.Run(args[1..], output, error);
        }

        if (args.Length > 1)
        {
            error.WriteLine($"'{args[0]}' takes no arguments.");
            error.WriteLine();
            error.WriteLine(Usage);
            return UsageError;
        }

        switch (args[0].ToUpperInvariant())
        {
            case "DEVICES":
                return DevicesCommand.Run(output);
            case "DECODERS":
                return DecodersCommand.Run(output);
            case "INFO":
                return InfoCommand.Run(output);
            case "HOTKEYS":
                return HotkeysCommand.Run(output);
            case "HELP" or "-H" or "--HELP" or "/?":
                output.WriteLine(Usage);
                return Success;
            default:
                error.WriteLine($"Unknown command '{args[0]}'.");
                error.WriteLine();
                error.WriteLine(Usage);
                return UsageError;
        }
    }
}
