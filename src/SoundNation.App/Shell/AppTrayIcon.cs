using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Core.Localization;

namespace SoundNation.App.Shell;

/// <summary>
/// The notification area (tray) icon. A left click opens the small mixer; the right-click menu has what is
/// needed without the window: opening it, the microphone's mute, the hotkeys, stopping all sounds, and quitting.
/// </summary>
internal static class AppTrayIcon
{
    /// <summary>The page that "Open the mixer" shows. The Soundboard stands in until there is one for the mixer.</summary>
    internal const AppPage MixerPage = AppPage.Soundboard;

    /// <param name="productName">The name of the app.</param>
    /// <param name="icon">The icon.</param>
    /// <param name="host">The main window's host.</param>
    /// <param name="services">The services. The menu follows them for as long as the app runs.</param>
    public static TrayIcon Create(string productName, WindowIcon icon, MainWindowHost host, AppServices services)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productName);
        ArgumentNullException.ThrowIfNull(icon);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(services);

        // Made at the first click.
        FlyoutWindow? flyout = null;
        var audio = services.Audio;
        var mute = new NativeMenuItem(Texts.Common_MuteMicrophone) { ToggleType = MenuItemToggleType.CheckBox };
        mute.Click += (_, _) =>
        {
            audio.SetMuted(EngineChannel.Microphone, !audio.Microphone.Muted);

            // Whatever the menu made of the click, the mark shows what is so.
            UpdateMute();
        };
        audio.Changed += (_, _) => UpdateMute();
        services.Settings.Changed += (_, _) => UpdateMute();
        UpdateMute();

        var hotkeys = new NativeMenuItem(Texts.Tray_Hotkeys) { ToggleType = MenuItemToggleType.CheckBox };
        hotkeys.Click += (_, _) =>
        {
            services.Hotkeys.IsPaused = !services.Hotkeys.IsPaused;
            UpdateHotkeys();
        };
        services.Hotkeys.Changed += (_, _) => UpdateHotkeys();
        UpdateHotkeys();

        var menu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem(Texts.Tray_Open.With(productName)) { Command = new RelayCommand(host.Show) });
        menu.Items.Add(new NativeMenuItem(Texts.Flyout_OpenMixer) { Command = new RelayCommand(() => OpenWindow(MixerPage)) });
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(mute);
        menu.Items.Add(hotkeys);
        menu.Items.Add(new NativeMenuItem(Texts.Common_StopAllSounds) { Command = new RelayCommand(services.Playback.StopAll) });
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItem(Texts.Tray_Quit.With(productName)) { Command = new RelayCommand(host.Quit) });

        return new TrayIcon
        {
            Icon = icon,
            ToolTipText = productName,
            Menu = menu,
            // Runs on a left click (Avalonia's Win32 tray icon raises its click on the left button).
            Command = new RelayCommand(ToggleFlyout),
        };

        void ToggleFlyout()
        {
            if (!host.IsQuitting)
            {
                flyout ??= new(new FlyoutViewModel(services, OpenWindow), TimeProvider.System);
                flyout.Toggle();
            }
        }

        void OpenWindow(AppPage? page)
        {
            // The window first: until it is made, there are no pages to go to.
            host.Show();
            if (page is { } wanted)
            {
                services.NavigateTo(wanted);
            }
        }

        void UpdateMute()
        {
            // A microphone that is off is silent already, and one that is being tried is always muted.
            mute.IsEnabled = audio.IsMicrophoneOn && audio.Trial is null;
            mute.IsChecked = audio.Microphone.Muted;
        }

        void UpdateHotkeys() => hotkeys.IsChecked = !services.Hotkeys.IsPaused;
    }
}
