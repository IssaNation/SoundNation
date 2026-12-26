using SoundNation.App.Diagnostics;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;

namespace SoundNation.App.Settings;

/// <summary>
/// Makes sure a microphone that was muted or turned off is not heard after the next start, even if the
/// settings could not be saved or cannot be read. The same goes for the real voice of a user who turned the voice changer on.
/// </summary>
/// <remarks>
/// While the settings on disk may still say that the microphone is on, a small marker file says otherwise.
/// It is written to the first folder that takes it, and the next start obeys it. It can only silence the
/// microphone, never turn it on, so a marker left behind by mistake does no harm.
/// </remarks>
internal sealed class MicrophoneGuard
{
    /// <summary>The name of the marker file.</summary>
    public const string MarkerFileName = "microphone-silenced";

    private const string MutedText = "muted";

    private readonly SettingsService _settings;
    private readonly string[] _markers;
    private readonly Action<string> _log;

    // Saves end on the pool, and the quitting UI thread may look at the same time.
    private readonly Lock _gate = new();

    /// <param name="settings">The settings to watch.</param>
    /// <param name="folders">Where to put the marker. The second is used when the first cannot be written to.</param>
    /// <param name="log">Records an event.</param>
    public MicrophoneGuard(SettingsService settings, IEnumerable<string> folders, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(log);

        _settings = settings;
        _markers = [.. folders.Select(folder => Path.Combine(folder, MarkerFileName))];
        _log = log;
        settings.SaveEnded += OnSaveEnded;
    }

    /// <summary>
    /// Gets a value indicating whether the microphone may be heard after the next start although it is silent now:
    /// neither the settings nor a marker could be written.
    /// </summary>
    public bool HasFailed { get; private set; }

    private enum Silence
    {
        None,

        /// <summary>Only a changed voice is heard, or nothing.</summary>
        Changed,
        Muted,
        Off,
    }

    /// <summary>
    /// Mutes the microphone in the settings if the last run could not save that, or if the settings could
    /// not be read. Call it once, before anything opens a device.
    /// </summary>
    /// <returns>What to tell the user, or <see langword="null"/> if nothing is different from what they left.</returns>
    public string? ApplyAtStart()
    {
        var marker = ReadMarker();
        if (marker == Silence.None && _settings.LoadProblem == SettingsLoadProblem.None)
        {
            return null;
        }

        var wasSilent = SilenceIn(_settings.Current.Audio) >= Silence.Muted;

        // Also written into settings that could not be opened just now: they may say that the microphone is on.
        _settings.Save(settings => settings with { Audio = Silenced(settings.Audio, marker) });
        _log($"The microphone starts silent: marker {marker}, settings {_settings.LoadProblem}.");
        return _settings.LoadProblem switch
        {
            SettingsLoadProblem.Reset => Texts.Start_SettingsReset,
            SettingsLoadProblem.NotOpened => Texts.Start_SettingsNotOpened,
            _ when wasSilent => null,
            _ => Texts.Start_MicrophoneSilent,
        };
    }

    /// <summary>
    /// Writes the marker if the microphone is silent now, or if the next start would bring a real voice in place of a changed one. For
    /// quitting before the last save has ended.
    /// </summary>
    public void KeepForNextStart()
    {
        var silence = SilenceIn(_settings.Current.Audio);
        if (silence == Silence.None
            || (silence == Silence.Changed && IsAsSilent((_settings.LastSaved ?? _settings.AtStartup).Audio, _settings.Current.Audio)))
        {
            HasFailed = false;
            return;
        }

        lock (_gate)
        {
            foreach (var path in _markers)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, silence == Silence.Off ? "off" : MutedText);
                    HasFailed = false;
                    return;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // On a full disk the file may exist now but be empty, which counts as off.
                    _log($"The microphone marker could not be written: {AppLog.Describe(exception)}.");
                }
            }

            HasFailed = true;
        }
    }

    /// <summary>
    /// Tells whether the microphone would be at least as silent with saved settings as it is with the present ones: with a changed voice,
    /// muted, or turned off.
    /// </summary>
    /// <param name="saved">The settings on the disk.</param>
    /// <param name="current">What the app runs with.</param>
    public static bool IsAsSilent(AudioSettings saved, AudioSettings current) => SilenceIn(saved) >= SilenceIn(current);

    /// <summary>
    /// Makes the microphone as silent in saved settings as it is with the present ones, if it is not already.
    /// </summary>
    /// <param name="saved">The settings on the disk.</param>
    /// <param name="current">What the app runs with.</param>
    public static AudioSettings Silenced(AudioSettings saved, AudioSettings current) => IsAsSilent(saved, current) ? saved : Silenced(saved, SilenceIn(current));

    private static Silence SilenceIn(AudioSettings audio) =>
        audio.EffectiveVoiceSource == VoiceSourceChoice.None ? Silence.Off
        : audio is { EffectiveVoiceSource: VoiceSourceChoice.Microphone, Microphone: null } ? Silence.Off
        : audio.MicrophoneMix.Muted ? Silence.Muted
        : audio.Changer.IsOn ? Silence.Changed
        : Silence.None;

    private static AudioSettings Silenced(AudioSettings audio, Silence marker) => audio with
    {
        VoiceSource = marker == Silence.Off ? VoiceSourceChoice.None : audio.VoiceSource,
        Channels = audio.Channels with { Microphone = audio.Channels.Microphone with { Muted = true } },
    };

    private void OnSaveEnded(object? sender, Exception? error)
    {
        if (error is not null)
        {
            // By what the user wants now, which can be newer than what this save held.
            KeepForNextStart();
            return;
        }

        lock (_gate)
        {
            // A save holds every change whose save failed before, but not one made since it began. While the file is
            // less silent than the user wants, a marker from quitting stays.
            if (_settings.LastSaved is not { } saved || !IsAsSilent(saved.Audio, _settings.Current.Audio))
            {
                return;
            }

            HasFailed = false;
            foreach (var path in _markers)
            {
                try
                {
                    // Does nothing when the file is not there.
                    File.Delete(path);
                }
                catch (DirectoryNotFoundException)
                {
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _log($"The microphone marker could not be deleted: {AppLog.Describe(exception)}.");
                }
            }
        }
    }

    private Silence ReadMarker()
    {
        var found = Silence.None;
        foreach (var path in _markers.Where(File.Exists))
        {
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                text = "";
            }

            // Anything unclear counts as off.
            var silence = text == MutedText ? Silence.Muted : Silence.Off;
            found = silence > found ? silence : found;
        }

        return found;
    }
}
