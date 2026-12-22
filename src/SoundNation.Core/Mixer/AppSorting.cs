using System.Collections.Frozen;

namespace SoundNation.Core.Mixer;

/// <summary>
/// Knows which channel an app belongs into, and which app a program belongs to.
/// </summary>
public static class AppSorting
{
    // By file name, because that is what an app is known by. An app that is missing here ends up in Other, or in Game
    // once it fills the screen, and the user can move it.
    private static readonly string[] Chat =
    [
        "discord", "discordptb", "discordcanary", "vesktop", "guilded", "ts3client_win64", "ts3client_win32", "teamspeak", "mumble", "ventrilo",
        "skype", "teams", "ms-teams", "zoom", "slack", "webex", "ciscocollabhost", "telegram", "whatsapp", "whatsapp.root", "signal", "element",
        "viber", "line", "kakaotalk", "wechat",
    ];

    private static readonly string[] Media =
    [
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium", "librewolf", "waterfox", "zen", "floorp", "arc", "iexplore",
        "spotify", "itunes", "applemusic", "amplibraryagent", "tidal", "tidalplayer", "deezer", "qobuz", "amazon music", "youtube music", "youtube-music",
        "foobar2000", "winamp", "aimp", "musicbee", "wmplayer", "microsoft.media.player", "video.ui", "vlc", "mpv", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64",
        "potplayer", "potplayer64", "potplayermini", "potplayermini64", "plex", "plexamp", "jellyfinmediaplayer", "stremio", "kodi", "netflix",
    ];

    // Launchers, and programs that are sold beside games and installed like them.
    private static readonly string[] Other =
    [
        "steam", "epicgameslauncher", "galaxyclient", "upc", "eadesktop", "battle.net", "riotclientservices", "wallpaper32", "wallpaper64",
    ];

    private static readonly FrozenDictionary<string, MixerChannel> Known = Chat.Select(name => (name, MixerChannel.Chat))
        .Concat(Media.Select(name => (name, MixerChannel.Media)))
        .Concat(Other.Select(name => (name, MixerChannel.Other)))
        .ToFrozenDictionary(app => app.name + ".exe", app => app.Item2);

    // Programs that play the sound of another one.
    private static readonly FrozenDictionary<string, string> Helpers = new Dictionary<string, string>
    {
        ["steamwebhelper.exe"] = "steam.exe",
        ["epicwebhelper.exe"] = "epicgameslauncher.exe",
        ["galaxyclient helper.exe"] = "galaxyclient.exe",
        ["battle.net helper.exe"] = "battle.net.exe",
    }.ToFrozenDictionary();

    // Where the stores put games. The makers of Battle.net put each game into a folder of its own instead.
    private static readonly string[] GameFolders =
    [
        @"\steamapps\common\", @"\Epic Games\", @"\GOG Games\", @"\GOG Galaxy\Games\", @"\Ubisoft Game Launcher\games\", @"\EA Games\", @"\Origin Games\",
        @"\Riot Games\", @"\XboxGames\",
        @"\World of Warcraft\", @"\Overwatch\", @"\Hearthstone\", @"\Heroes of the Storm\", @"\StarCraft\", @"\StarCraft II\", @"\Warcraft III\",
        @"\Diablo II Resurrected\", @"\Diablo III\", @"\Diablo IV\", @"\Diablo Immortal\", @"\Call of Duty\",
    ];

    // The stores' own programs, in the middle of their games.
    private static readonly string[] LauncherFolders = [@"\Epic Games\Launcher\", @"\Riot Games\Riot Client\"];

    /// <summary>
    /// Sorts an app by its name and where it is.
    /// </summary>
    /// <param name="key">The app's key.</param>
    /// <param name="path">Where its program is, if known.</param>
    /// <returns>The channel, or <see langword="null"/> for one that is not known.</returns>
    public static MixerChannel? Sort(string key, string? path)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (key == MixerApp.SystemSoundsKey)
        {
            return MixerChannel.Other;
        }

        return Known.TryGetValue(key, out var channel) ? channel
            : path is null || IsIn(path, LauncherFolders) || !IsIn(path, GameFolders) ? null
            : MixerChannel.Game;
    }

    /// <summary>
    /// Finds the app that a program belongs to: mostly itself.
    /// </summary>
    /// <param name="path">The program's path, or at least its file name.</param>
    /// <param name="fileExists">Tells whether a file exists; <see cref="File.Exists(string)"/> outside tests.</param>
    /// <returns>The app's key, and where its main program is, as far as it can be found.</returns>
    public static (string Key, string Path) Identify(string path, Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(fileExists);

        var fileName = Path.GetFileName(path).ToLowerInvariant();
        if (!Helpers.TryGetValue(fileName, out var main))
        {
            return (fileName, path);
        }

        for (var folder = Path.GetDirectoryName(path); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
        {
            var candidate = Path.Combine(folder, main);
            if (fileExists(candidate))
            {
                return (main, candidate);
            }
        }

        return (main, path);
    }

    private static bool IsIn(string path, string[] folders) =>
        Array.Exists(folders, folder => path.Contains(folder, StringComparison.OrdinalIgnoreCase));
}
