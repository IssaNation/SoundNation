using System.Diagnostics.CodeAnalysis;
using SoundNation.App.Settings;
using SoundNation.Core.Settings;

namespace SoundNation.App.Services;

/// <summary>
/// The names to show for devices: the user's own, or else what Windows calls them.
/// </summary>
/// <remarks>
/// <para>On the UI thread only. After a change, <see cref="SettingsService.Changed"/> is raised.</para>
/// <para>Where the user has to find a device in another app, show Windows' name: no other app knows the user's own.</para>
/// </remarks>
internal sealed class DeviceNames(SettingsService settings)
{
    /// <summary>The longest name a user can give.</summary>
    public const int MaxLength = 40;

    /// <summary>
    /// Gets the name to show for a device.
    /// </summary>
    /// <param name="id">The device's ID, if known.</param>
    /// <param name="windowsName">What Windows calls it.</param>
    [return: NotNullIfNotNull(nameof(windowsName))]
    public string? Of(string? id, string? windowsName) => FindOwn(id) ?? windowsName;

    /// <summary>
    /// Gets the name the user gave a device, or <see langword="null"/> for none.
    /// </summary>
    /// <param name="id">The device's ID.</param>
    public string? FindOwn(string? id) =>
        id is not null && settings.Current.Devices.GetValueOrDefault(ToKey(id))?.Name is { } name && !string.IsNullOrWhiteSpace(name) ? name : null;

    /// <summary>
    /// Gives a device a name, or takes it away.
    /// </summary>
    /// <param name="id">The device's ID.</param>
    /// <param name="name">The name. Nothing, or only spaces, brings Windows' name back.</param>
    public void Set(string id, string? name)
    {
        ArgumentNullException.ThrowIfNull(id);

        name = name?.Trim();
        name = string.IsNullOrEmpty(name) ? null : name.Length > MaxLength ? name[..MaxLength] : name;
        var key = ToKey(id);
        settings.Save(current =>
        {
            var device = (current.Devices.GetValueOrDefault(key) ?? new()) with { Name = name };
            return current with { Devices = device == new DeviceSettings() ? current.Devices.Remove(key) : current.Devices.SetItem(key, device) };
        });
    }

    // Windows does not always write an ID in the same case.
    private static string ToKey(string id) => id.ToLowerInvariant();
}
