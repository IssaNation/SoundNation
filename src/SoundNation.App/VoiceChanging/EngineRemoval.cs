using SoundNation.Core.Settings;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// Clears away what the voice changer has made on this PC, when SoundNation is uninstalled.
/// </summary>
internal static class EngineRemoval
{
    /// <summary>
    /// Does as much of it as it can. The voices stay, like the sounds.
    /// </summary>
    /// <param name="settings">What the settings say about the voice changer.</param>
    /// <param name="usualHome">Where an engine goes that is fetched.</param>
    /// <param name="cage">Runs the engine.</param>
    public static void Run(VoiceChangerSettings settings, string usualHome, IEngineCage cage)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(usualHome);
        ArgumentNullException.ThrowIfNull(cage);

        var home = EngineInstaller.FindHome(settings.Engine);
        var steps = new List<Action>();
        if (home is null && settings.Engine is { Length: > 0 } engine)
        {
            steps.Add(() => cage.Close(engine));
        }

        steps.Add(cage.Delete);
        steps.AddRange(new[] { home, settings.EngineHome, usualHome }
            .Where(folder => !string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(folder => new Action(() => EngineInstaller.Delete(folder!))));
        foreach (var step in steps)
        {
            try
            {
                step();
            }
            catch (Exception exception) when (exception is EngineException or FetchException)
            {
                // The next one may work all the same.
            }
        }
    }
}
