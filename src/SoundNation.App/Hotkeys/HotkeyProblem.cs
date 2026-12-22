namespace SoundNation.App.Hotkeys;

/// <summary>
/// Why a hotkey does not work as the user set it.
/// </summary>
internal enum HotkeyProblem
{
    /// <summary>It works, or there is none.</summary>
    None,

    /// <summary>Something else has the same hotkey, and that one works.</summary>
    Duplicate,

    /// <summary>Another program has reserved it, so Windows does not keep it for SoundNation.</summary>
    HeldElsewhere,

    /// <summary>Windows did not reserve it. It works, but other programs get it too.</summary>
    NotReserved,
}
