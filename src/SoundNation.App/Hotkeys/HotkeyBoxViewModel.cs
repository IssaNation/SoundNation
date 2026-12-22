using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Localization;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Hotkeys;

/// <summary>
/// One hotkey to look at, choose and clear; see <see cref="HotkeyBox"/>.
/// </summary>
/// <remarks>
/// It asks the services each time it is looked at. Whoever shows it calls <see cref="Refresh"/> after
/// <see cref="HotkeyService.Changed"/>, and <see cref="EndCapture"/> when it goes away.
/// </remarks>
internal sealed partial class HotkeyBoxViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly HotkeyTarget _target;
    private readonly HotkeySetting? _original;
    private HotkeySetting? _draft;
    private IDisposable? _capture;

    // Why the last try did not work, or what the hotkey was taken from. Until the next try.
    private string? _failure;
    private string? _movedFrom;

    /// <param name="services">The app's services.</param>
    /// <param name="target">What the hotkey belongs to.</param>
    /// <param name="isDraft">Whether a choice is only kept here until <see cref="Save"/>, or else applied at once.</param>
    public HotkeyBoxViewModel(AppServices services, HotkeyTarget target, bool isDraft = false)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        _target = target;
        IsDraft = isDraft;
        _original = _draft = isDraft ? services.Hotkeys.Get(target) : null;
    }

    /// <summary>
    /// Gets a value indicating whether a choice waits for <see cref="Save"/>. The box then also explains itself;
    /// where many of them are in a list, the page does it once.
    /// </summary>
    public bool IsDraft { get; }

    /// <summary>Gets the hotkey as it is chosen here.</summary>
    public HotkeySetting? Setting => IsDraft ? _draft : _services.Hotkeys.Get(_target);

    /// <summary>Gets a value indicating whether something else was chosen than there was.</summary>
    public bool IsChanged => IsDraft && _draft != _original;

    /// <summary>Gets a value indicating whether the user is asked to press something. No hotkey works meanwhile.</summary>
    [ObservableProperty]
    public partial bool IsCapturing { get; private set; }

    /// <summary>Gets a value indicating whether the last wait for a key ended with one, and was not cancelled.</summary>
    public bool HasCaptured { get; private set; }

    /// <summary>Gets a value indicating whether there is a hotkey.</summary>
    public bool HasHotkey => !Chord.IsEmpty;

    /// <summary>Gets the hotkey in words, or what to do.</summary>
    public string Text => IsCapturing ? Texts.Hotkey_Press
        : HasHotkey ? HotkeyText.Format(Chord)
        : Texts.Hotkey_None;

    /// <summary>Gets the words on the button that asks for a key.</summary>
    public string SetText => IsCapturing ? Texts.Common_Cancel : HasHotkey ? Texts.Hotkey_Change : Texts.Hotkey_Set;

    /// <summary>Gets the same for a screen reader, which may not have read what the hotkey is for.</summary>
    public string SetName => IsCapturing ? Texts.Common_Cancel
        : IsDraft ? HasHotkey ? Texts.Hotkey_ChangeName : Texts.Hotkey_SetName
        : (HasHotkey ? Texts.Hotkey_ChangeNameFor : Texts.Hotkey_SetNameFor).With(TargetName);

    public string ClearName => IsDraft ? Texts.Hotkey_ClearName : Texts.Hotkey_ClearNameFor.With(TargetName);

    public bool CanClear => HasHotkey && !IsCapturing;

    /// <summary>Gets or sets a value indicating whether Windows is asked to keep the hotkey from other programs.</summary>
    public bool IsReserved
    {
        get => CanReserve && Setting!.Reserved;
        set
        {
            // The check box writes back what it was just told to show.
            if (CanReserve && value != IsReserved)
            {
                Choose(Setting! with { Reserved = value });
            }
        }
    }

    public string ReservedName => IsDraft ? Texts.Hotkey_Keep : Texts.Hotkey_KeepFor.With(TargetName);

    /// <summary>Gets a value indicating whether Windows can keep this hotkey from other programs.</summary>
    public bool CanReserve => GlobalHotkeys.CanReserve(Chord);

    public bool CanSetReserved => CanReserve && CanEdit;

    /// <summary>Gets what keeping it does, or why it cannot be kept.</summary>
    public string ReserveHint => CanReserve
        ? Texts.Hotkey_KeepHint
        : Texts.Hotkey_WhatCanBeKept;

    /// <summary>Gets why the hotkey is likely to go off by accident, or <see langword="null"/>.</summary>
    public string? Warning => HotkeyText.Warn(Chord);

    /// <summary>Gets what is wrong with the hotkey, or what happens to another one, or <see langword="null"/>.</summary>
    public string? Note
    {
        get
        {
            var hotkeys = _services.Hotkeys;
            if (_failure is not null || !HasHotkey)
            {
                return _failure;
            }

            if (IsDraft && Chord != hotkeys.Get(_target)?.Chord)
            {
                return hotkeys.FindOwner(Chord, _target) is { } owner ? Texts.Hotkey_WillMove.With(hotkeys.NameOf(owner)) : null;
            }

            return hotkeys.GetProblem(_target) switch
            {
                HotkeyProblem.Duplicate when hotkeys.FindOwner(Chord, _target) is { } other =>
                    Texts.Hotkey_Duplicate.With(hotkeys.NameOf(other)),
                HotkeyProblem.HeldElsewhere => Texts.Hotkey_HeldElsewhere,
                HotkeyProblem.NotReserved => Texts.Hotkey_NotReserved,
                _ => _movedFrom is null ? null : Texts.Hotkey_Moved.With(_movedFrom),
            };
        }
    }

    /// <summary>Gets why the hotkey cannot be changed, or <see langword="null"/>.</summary>
    public string? Obstacle => _target.Action is null ? _services.Session.EditObstacle : null;

    public bool CanEdit => Obstacle is null;

    private Chord Chord => Setting?.Chord ?? default;

    // Not said in the editor: there is only one, and what it is for is plain.
    private string TargetName => _services.Hotkeys.NameOf(_target);

    /// <summary>
    /// Shows how things are now.
    /// </summary>
    public void Refresh()
    {
        if (IsCapturing && !CanEdit)
        {
            EndCapture();
        }

        // Everything here follows from the services.
        OnPropertyChanged(string.Empty);
    }

    /// <summary>
    /// Waits for the user to press the new hotkey. Whoever calls this keeps the keys from the window meanwhile, and
    /// calls <see cref="EndCapture"/> as soon as the user turns to something else.
    /// </summary>
    public void BeginCapture()
    {
        if (IsCapturing || !CanEdit)
        {
            return;
        }

        _movedFrom = null;
        HasCaptured = false;
        _capture = _services.Hotkeys.BeginCapture(OnCaptured);
        _failure = _capture is null ? _services.Hotkeys.Failure : null;
        IsCapturing = _capture is not null;
        Refresh();
    }

    /// <summary>
    /// Stops waiting, and lets the hotkeys work again.
    /// </summary>
    public void EndCapture()
    {
        LetHotkeysWork();
        if (IsCapturing)
        {
            IsCapturing = false;
            Refresh();
        }
    }

    /// <summary>
    /// Applies a draft.
    /// </summary>
    /// <returns>Whether it could be applied. If not, <see cref="SoundSession.EditObstacle"/> says why.</returns>
    public bool Save() => !IsChanged || _services.Hotkeys.Set(_target, _draft);

    [RelayCommand]
    private void Clear() => Choose(null);

    private void LetHotkeysWork()
    {
        var capture = _capture;
        _capture = null;
        capture?.Dispose();
    }

    private void OnCaptured(Chord chord)
    {
        // The box shows the end last, so that a screen reader does not say the hotkey from before in between.
        LetHotkeysWork();
        HasCaptured = true;
        if (chord != Chord)
        {
            // What the user wants for the key before is most likely what they want for this one.
            Choose(HotkeySetting.For(chord, IsReserved && GlobalHotkeys.CanReserve(chord)));
        }

        EndCapture();
    }

    private void Choose(HotkeySetting? setting)
    {
        (_failure, _movedFrom) = (null, null);
        if (IsDraft)
        {
            _draft = setting;
        }
        else
        {
            var hotkeys = _services.Hotkeys;
            var before = setting is not null && setting.Chord != Chord && hotkeys.FindOwner(setting.Chord, _target) is { } owner ? hotkeys.NameOf(owner) : null;
            if (hotkeys.Set(_target, setting))
            {
                _movedFrom = before;
            }
            else
            {
                // It may belong to a sound, which cannot give it away now.
                var why = _services.Session.EditObstacle ?? Texts.Hotkey_SoundGone;
                _failure = before is null ? why : $"{Texts.Hotkey_OwnerHasIt.With(before)} {why}";
            }
        }

        Refresh();
    }
}
