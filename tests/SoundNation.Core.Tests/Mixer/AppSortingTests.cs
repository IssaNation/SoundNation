using SoundNation.Core.Mixer;

namespace SoundNation.Core.Tests.Mixer;

public class AppSortingTests
{
    [Theory]
    [InlineData("discord.exe", null, MixerChannel.Chat)]
    [InlineData("chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", MixerChannel.Media)]
    [InlineData("a.exe", @"D:\Games\steamapps\common\A\a.exe", MixerChannel.Game)]
    [InlineData("a.exe", @"C:\XboxGames\A\Content\a.exe", MixerChannel.Game)]
    [InlineData("a.exe", @"C:\Program Files\EPIC GAMES\A\a.exe", MixerChannel.Game)]
    [InlineData("steam.exe", @"C:\Program Files (x86)\Steam\steam.exe", MixerChannel.Other)]
    [InlineData("wallpaper64.exe", @"C:\Steam\steamapps\common\wallpaper_engine\wallpaper64.exe", MixerChannel.Other)]
    [InlineData("epiconlineservices.exe", @"C:\Program Files (x86)\Epic Games\Launcher\a.exe", null)]
    [InlineData("a.exe", @"C:\Tools\a.exe", null)]
    [InlineData("a.exe", null, null)]
    [InlineData(MixerApp.SystemSoundsKey, null, MixerChannel.Other)]
    public void AppsAreSortedByNameAndFolder(string key, string? path, MixerChannel? expected) => Assert.Equal(expected, AppSorting.Sort(key, path));

    [Fact]
    public void TheUsersChoiceComesFirstAndAFullScreenLast()
    {
        var wish = new MixerWish { SeenGames = ["a.exe", "discord.exe"] };
        Assert.Equal(MixerChannel.Game, wish.ChannelOf("a.exe", null));
        Assert.Equal(MixerChannel.Chat, wish.ChannelOf("discord.exe", null));
        Assert.Equal(MixerChannel.Other, wish.ChannelOf("b.exe", null));

        var moved = wish with { Settings = new MixerSettings().With("a.exe", app => app with { Channel = MixerChannel.Media }) };
        Assert.Equal(MixerChannel.Media, moved.ChannelOf("a.exe", @"C:\XboxGames\a.exe"));
    }

    [Fact]
    public void AHelperBelongsToItsProgram()
    {
        // Paths of this system, because the tests also run elsewhere.
        var folder = Path.Combine(Path.GetTempPath(), "Steam");
        var main = Path.Combine(folder, "steam.exe");
        var helper = Path.Combine(folder, "bin", "cef", "SteamWebHelper.exe");

        Assert.Equal(("steam.exe", main), AppSorting.Identify(helper, path => path == main));
        Assert.Equal(("steam.exe", helper), AppSorting.Identify(helper, _ => false));
        Assert.Equal(("app.exe", "App.exe"), AppSorting.Identify("App.exe", _ => false));
    }
}
