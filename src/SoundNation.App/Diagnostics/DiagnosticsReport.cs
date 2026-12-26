using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Core.Settings;

namespace SoundNation.App.Diagnostics;

/// <summary>
/// The text of "Copy diagnostics": what somebody who helps needs to know, and nothing about who the user is or what
/// their sounds and devices are called.
/// </summary>
internal static class DiagnosticsReport
{
    /// <summary>How many lines of the log are copied.</summary>
    internal const int LogLines = 100;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>
    /// Writes the report. Call it on the UI thread, once the devices are read: a device that is not in the list
    /// cannot be said to be a cable.
    /// </summary>
    /// <param name="services">The app.</param>
    /// <param name="personal">What to remove.</param>
    public static string Create(AppServices services, PersonalData personal)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(personal);

        var text = new StringBuilder();
        text.AppendLine(Invariant, $"{services.Info}, {services.Paths.Layout}");
        text.AppendLine(Invariant, $"Windows {Environment.OSVersion.Version}, {RuntimeInformation.OSArchitecture}, {RuntimeInformation.FrameworkDescription}");
        text.AppendLine(Invariant, $"Runs as administrator: {YesNo(services.IsElevated)}");

        text.AppendLine().AppendLine("Devices");
        foreach (var role in new[] { EndpointRole.Others, EndpointRole.Microphone, EndpointRole.Me })
        {
            var status = services.Engine.GetEndpointStatus(role);
            text.AppendLine(Invariant, $"{role}: {Describe(status)}{(role == EndpointRole.Others ? $", known virtual cable: {IsCable(services, status)}" : "")}");
        }

        var statistics = services.Engine.GetStatistics();
        text.AppendLine().AppendLine("Engine");
        text.AppendLine(Invariant, $"Running: {YesNo(statistics.IsRunning)}, gaps: {statistics.GlitchCount}");
        AppendOutput(text, "Others", statistics.Others);
        AppendOutput(text, "Me", statistics.Me);
        text.AppendLine(Invariant, $"Microphone: packets {statistics.Microphone.Packets}, discontinuities {statistics.Microphone.Discontinuities}, overruns {statistics.Microphone.Overruns}, dropped frames {statistics.Microphone.DroppedFrames}, longest wait {statistics.Microphone.MaxPacketIntervalMilliseconds:0.#} ms");
        text.AppendLine(Invariant, $"Voice: {statistics.VoiceBus.Source}, {statistics.VoiceBus.State}, gaps {statistics.VoiceBus.Gaps}, stalls {statistics.VoiceBus.Stalls}, resyncs {statistics.VoiceBus.Resyncs}");

        var (changer, delay) = (services.VoiceChanging, statistics.VoiceBus.LatencyMilliseconds);
        text.AppendLine().AppendLine("Voice changer");
        text.AppendLine(Invariant, $"{changer.State}, problem: {changer.Problem}, on: {YesNo(changer.IsOn)}, gaps: {YesNo(changer.HasGaps)}, delay: {(double.IsFinite(delay) ? string.Create(Invariant, $"{delay:0} ms") : "unknown")}");
        text.AppendLine(Invariant, $"Engine chosen: {YesNo(changer.EngineFolder is not null)}, voice chosen: {YesNo(changer.Voice is not null)}, voices: {changer.Voices.Length}, shorter delay: {YesNo(changer.HasShortDelay)}, kept ready: {YesNo(changer.KeepsReady)}");
        var fetching = services.EngineFetching;
        text.AppendLine(Invariant, $"Fetching the engine: {fetching.State}, problem: {fetching.Problem}, {fetching.Progress.Step} {fetching.Progress.Done >> 20} of {fetching.Progress.Total >> 20} MB, engine in use was fetched: {YesNo(fetching.IsOwn)}");

        text.AppendLine().AppendLine("Library");
        text.AppendLine(Invariant, $"{services.Session.State}, {services.Session.Snapshot.Sounds.Length} sounds, {services.Session.Snapshot.Boards.Length} boards");

        var settings = services.Settings.Current;
        text.AppendLine().AppendLine("Settings");
        text.AppendLine(Invariant, $"Buffer: {settings.Audio.EffectiveBufferDuration.TotalMilliseconds:0} ms, voice source: {settings.Audio.EffectiveVoiceSource}");
        AppendMix(text, "Microphone", settings.Audio.MicrophoneMix);
        AppendMix(text, "Sounds", settings.Audio.SoundsMix);
        text.AppendLine(Invariant, $"Equally loud: {YesNo(settings.Sounds.EffectiveNormalize)}, {settings.Sounds.EffectiveTargetLufs:0.#} LUFS, one at a time: {YesNo(settings.Sounds.OneAtATime)}, memory: {settings.Sounds.EffectiveMemoryBudgetBytes >> 20} MB, low-impact mode: {YesNo(settings.LowImpactMode)}");

        text.AppendLine().AppendLine("Log");
        foreach (var line in services.Log.ReadLastLines(LogLines))
        {
            text.AppendLine(line);
        }

        return personal.RemoveFrom(text.ToString());
    }

    /// <summary>
    /// Says how a device is doing, without its name or the driver's own message.
    /// </summary>
    public static string Describe(EndpointStatus status)
    {
        var problem = status.Problem == EndpointProblem.None && status.HResult == 0 ? "" : $", {status.Problem} 0x{status.HResult:X8}";
        var format = status.DeviceSampleRate == 0 ? "" : string.Create(Invariant, $", {status.DeviceSampleRate} Hz, {status.DeviceChannelCount} channels");
        return $"{status.State}{problem}{format}";
    }

    private static string IsCable(AppServices services, EndpointStatus status) =>
        services.Devices.Playback.FirstOrDefault(device => device.Id == status.DeviceId) is { } device ? YesNo(KnownCables.IsCable(device)) : "unknown";

    private static void AppendOutput(StringBuilder text, string name, OutputStatistics output) => text.AppendLine(Invariant, $"{name}: underruns {output.Underruns}, late callbacks {output.LateCallbacks}, longest wait {output.MaxCallbackIntervalMilliseconds:0.#} ms, buffer {output.BufferMilliseconds:0.#} ms, latency {output.LatencyMilliseconds:0.#} ms, microphone underruns {output.MicrophoneQueue.Underruns}, resyncs {output.MicrophoneQueue.Resyncs}");

    private static void AppendMix(StringBuilder text, string name, ChannelMix mix) => text.AppendLine(Invariant, $"{name}: level {mix.Level:0.##}, muted: {YesNo(mix.Muted)}, to others {mix.Others:0.##}, to me {mix.Me:0.##}");

    private static string YesNo(bool value) => value ? "yes" : "no";
}
