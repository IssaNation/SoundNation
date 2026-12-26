using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.VoiceChanging.Fetching;
using SoundNation.Platform.Windows.Graphics;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// What there is to say about fetching the engine of the voice changer and free voices.
/// </summary>
internal static class FetchTexts
{
    /// <summary>
    /// Says why something could not be fetched, and what helps.
    /// </summary>
    /// <param name="problem">Why. <see cref="FetchProblem.None"/> is for an engine that is complete and cannot be used.</param>
    public static string Describe(FetchProblem problem) => problem switch
    {
        FetchProblem.None => Texts.Engine_NotAllowed,
        FetchProblem.Connection => Texts.Fetch_Connection,
        FetchProblem.Proxy => Texts.Fetch_Proxy,
        FetchProblem.Gone => Texts.Fetch_Gone,
        FetchProblem.Changed => Texts.Fetch_Changed,
        FetchProblem.DiskFull => Texts.Fetch_DiskFull,
        _ => Texts.Fetch_Disk,
    };

    /// <summary>
    /// Says why the engine cannot be in a folder, or <see langword="null"/> if it can.
    /// </summary>
    public static string? Describe(PlaceProblem problem) => problem switch
    {
        PlaceProblem.None => null,
        PlaceProblem.NotOnThisPC => Texts.Engine_PlaceNotOnThisPC,
        PlaceProblem.NotNtfs => Texts.Engine_PlaceNotNtfs,
        PlaceProblem.Synchronized => Texts.Engine_PlaceSynchronized,
        PlaceProblem.PathTooLong => Texts.Engine_PlaceTooLong,
        PlaceProblem.NotEmpty => Texts.Engine_PlaceNotEmpty,
        _ => Texts.Engine_PlaceFull,
    };

    /// <summary>
    /// Says why the graphics card does not do for the engine, or <see langword="null"/> if it does or nobody knows.
    /// </summary>
    public static (string Title, string Text)? Describe(NvidiaCheck card) => card switch
    {
        NvidiaCheck.None => (Texts.Engine_NoCardTitle, Texts.Engine_NoCard),
        NvidiaCheck.TooSmall => (Texts.Engine_NoCardTitle, Texts.Engine_SmallCard),
        NvidiaCheck.OldDriver => (Texts.Engine_OldDriverTitle, Texts.Engine_OldDriver),
        _ => null,
    };

    /// <summary>
    /// Says how much is done of what is being done, or <see langword="null"/> for what nothing counts.
    /// </summary>
    /// <param name="progress">How far it is.</param>
    /// <param name="left">How long the download takes from here, if that is known.</param>
    public static string? Describe(InstallProgress progress, TimeSpan? left)
    {
        var (done, total) = (FileSize.Describe(progress.Done), FileSize.Describe(progress.Total));
        return progress.Step == InstallStep.Finishing ? null
            : progress.Step == InstallStep.Downloading && left is { } time ? Texts.Engine_AmountAndTime.With(done, total, DescribeLeft(time))
            : Texts.Engine_Amount.With(done, total);
    }

    // In rough words. The more there is, the less anybody can say.
    private static string DescribeLeft(TimeSpan time) => time.TotalMinutes switch
    {
        < 1 => Texts.Engine_SecondsLeft,
        < 19.5 and var minutes => TextFormat.Count((long)Math.Round(minutes), Texts.Engine_MinutesLeftOne, Texts.Engine_MinutesLeftOther),
        < 57.5 and var minutes => TextFormat.Count((long)Math.Round(minutes / 5) * 5, Texts.Engine_MinutesLeftOne, Texts.Engine_MinutesLeftOther),
        var minutes => TextFormat.Count((long)Math.Round(Math.Min(minutes / 60, 1000)), Texts.Engine_HoursLeftOne, Texts.Engine_HoursLeftOther),
    };
}
