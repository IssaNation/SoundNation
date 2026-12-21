using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// The outcome of reserving one binding's chord through Windows.
/// </summary>
/// <param name="ActionId">The action whose binding asked for the reservation.</param>
/// <param name="Chord">The chord.</param>
/// <param name="Result">Whether Windows reserved it.</param>
public sealed record HotkeyReservation(string ActionId, Chord Chord, HotkeyReservationResult Result);
