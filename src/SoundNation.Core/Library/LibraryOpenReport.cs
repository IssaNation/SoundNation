using SoundNation.Core.Storage;

namespace SoundNation.Core.Library;

/// <summary>
/// What happened when the library was opened.
/// </summary>
/// <param name="Outcome">How the library file was loaded.</param>
/// <param name="KeptAs">The full path where a library file was kept that could not be read, or whose
/// sounds could not all be taken over, if there was one.</param>
/// <param name="ReadOnlyReason">Why the library cannot be changed, if so.</param>
/// <param name="Repairs">How many things in the file broke the library's rules and were corrected.</param>
/// <param name="DeletedMediaFiles">How many files of sounds removed earlier were deleted.</param>
public sealed record LibraryOpenReport(
    DocumentLoadOutcome Outcome,
    string? KeptAs,
    LibraryReadOnlyReason ReadOnlyReason,
    int Repairs,
    int DeletedMediaFiles);
