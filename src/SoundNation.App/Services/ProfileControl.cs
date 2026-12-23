using System.Collections.Immutable;
using SoundNation.App.Profiles;
using SoundNation.App.Settings;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;

namespace SoundNation.App.Services;

/// <summary>
/// The user's profiles: turns them on and off and changes them. What they are is in <see cref="ProfilesSettings"/>.
/// </summary>
/// <remarks>On the UI thread only. Everything that shows or uses a volume, an effect or a board follows the settings, so it follows a profile too.</remarks>
internal sealed class ProfileControl
{
    private readonly SettingsService _settings;
    private readonly AudioControl _audio;
    private readonly Func<IMixer> _mixer;
    private ProfilesSettings _shown;

    /// <param name="settings">The settings, with the profiles.</param>
    /// <param name="audio">Saves its sliders before a switch, and mutes the microphone where a switch ends "Only for me".</param>
    /// <param name="mixer">Gets the mixer, which saves its sliders too.</param>
    public ProfileControl(SettingsService settings, AudioControl audio, Func<IMixer> mixer)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(mixer);

        _settings = settings;
        _audio = audio;
        _mixer = mixer;
        _shown = settings.Current.Profiles;
        settings.Changed += OnSettingsChanged;
    }

    /// <summary>
    /// Raised after a profile was added, changed, deleted, or turned on or off.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Gets the profiles, in the order they were made.</summary>
    public ImmutableArray<ProfileSettings> All => _settings.Current.Profiles.Items;

    /// <summary>Gets the profile that is on, or <see langword="null"/> while it is "Everyday".</summary>
    public ProfileSettings? Active => _settings.Current.Profiles.Find(_settings.Current.Profiles.Active);

    /// <summary>Gets the profile the user chose by hand last, which is on again after a game, or <see langword="null"/> for "Everyday".</summary>
    public ProfileSettings? Chosen => _settings.Current.Profiles.Find(_settings.Current.Profiles.Chosen);

    /// <summary>Gets a value indicating whether the active profile is on because of a game and not because the user chose it.</summary>
    public bool IsOnForGame => Active is { } active && active.Id != Chosen?.Id;

    /// <summary>
    /// Tells whether what the user changes in a part now belongs to the active profile and not to "Everyday".
    /// </summary>
    /// <param name="part">The part.</param>
    public bool IsOwn(ProfilePart part) => Active?.Keeps(part) == true;

    /// <summary>
    /// Turns a profile on because the user wants it. It stays until they choose another one; a game with a profile only interrupts it.
    /// </summary>
    /// <param name="id">The profile's ID, or <see langword="null"/> for "Everyday".</param>
    public void Choose(string? id) => Change(settings => ProfileSwitch.Choose(settings, id));

    /// <summary>
    /// Makes a profile that keeps the volumes for itself. It does not go on yet.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="programs">The programs that turn it on; see <see cref="ProfileSettings.Programs"/>. Another profile that has one loses it.</param>
    /// <returns>Its ID.</returns>
    public string Create(string name, params ImmutableArray<string> programs) => Create(name, programs, settings => settings);

    /// <summary>
    /// Tells whether a profile has a name already, or "Everyday" does.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="except">The ID of a profile that may have it.</param>
    public bool IsTaken(string name, string? except = null) =>
        All.Where(profile => profile.Id != except).Append(null).Any(profile => string.Equals(ProfileTexts.NameOf(profile), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Finds a name for a new profile that no other one has.
    /// </summary>
    /// <param name="name">What it is to be called, such as the name of a program. A number follows if that is taken.</param>
    public string FindFreeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        name = name.Trim();
        var free = Cut("");
        for (var number = 2; IsTaken(free); number++)
        {
            free = Cut($" ({number})");
        }

        return free;

        string Cut(string end) => name.Length + end.Length > NameDialog.MaxLength ? name[..(NameDialog.MaxLength - end.Length)].TrimEnd() + end : name + end;
    }

    /// <summary>
    /// Makes a profile for a program, as the other method does, and notes how to show it.
    /// </summary>
    public void Create(string name, RunningProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        Create(name, [program.Key], settings => ProfileSwitch.Describe(settings, program));
    }

    /// <summary>
    /// Gives a profile one more program. Another profile that has it loses it.
    /// </summary>
    public void AddProgram(string id, RunningProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        Change(settings => settings.Profiles.Find(id) is { } profile
            ? ProfileSwitch.Describe(ProfileSwitch.SetPrograms(settings, id, profile.Programs.Add(program.Key)), program)
            : settings);
    }

    /// <summary>
    /// Gives a profile another name.
    /// </summary>
    public void Rename(string id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Change(settings => ProfileSwitch.Change(settings, id, profile => profile with { Name = name.Trim() }));
    }

    /// <summary>
    /// Sets the programs that turn a profile on. Another profile that has one of them loses it.
    /// </summary>
    public void SetPrograms(string id, ImmutableArray<string> programs) => Change(settings => ProfileSwitch.SetPrograms(settings, id, programs));

    /// <summary>
    /// Sets whether a profile keeps a part for itself. What it had for it before comes back.
    /// </summary>
    public void SetOwn(string id, ProfilePart part, bool isOwn) => Change(settings => ProfileSwitch.SetOwn(settings, id, part, isOwn));

    /// <summary>
    /// Sets the device the output switches to while a profile is on.
    /// </summary>
    /// <param name="id">The profile's ID.</param>
    /// <param name="device">The device, or <see langword="null"/> to leave the output as it is.</param>
    public void SetPlayOn(string id, AudioDeviceChoice? device) => Change(settings => ProfileSwitch.Change(settings, id, profile => profile with { PlayOn = device }));

    /// <summary>
    /// Deletes a profile. If it is on, the one the user chose last goes on.
    /// </summary>
    public void Delete(string id) => Change(settings => ProfileSwitch.Remove(settings, id));

    private string Create(string name, ImmutableArray<string> programs, Func<AppSettings, AppSettings> describe)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var profile = new ProfileSettings { Id = Guid.NewGuid().ToString("N"), Name = name.Trim(), Programs = programs, OwnVolumes = true };
        Change(settings => describe(ProfileSwitch.Add(settings, profile)));
        return profile.Id;
    }

    // A slider that was moved a moment ago counts for the profile that was on then.
    private void Change(Func<AppSettings, AppSettings> change)
    {
        _mixer().SaveSliders();
        _audio.ChangeTogether(change);
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_settings.Current.Profiles is var profiles && profiles != _shown)
        {
            _shown = profiles;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
