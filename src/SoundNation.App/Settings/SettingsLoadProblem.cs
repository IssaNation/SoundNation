namespace SoundNation.App.Settings;

/// <summary>
/// Why the app did not start with the settings the user left.
/// </summary>
internal enum SettingsLoadProblem
{
    /// <summary>It did, or there were none yet.</summary>
    None,

    /// <summary>The file could not be read. It was kept aside and the settings were reset.</summary>
    Reset,

    /// <summary>The file could not be opened, for example because another program holds it. It may be fine at the next start.</summary>
    NotOpened,
}
