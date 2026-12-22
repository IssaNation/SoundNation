using SoundNation.Platform.Windows.Startup;

namespace SoundNation.Platform.Windows.Tests.Startup;

public sealed class StartWithWindowsTests
{
    private const string Name = "SoundNation";
    private const string Program = @"C:\Some folder\SoundNation.exe";

    private readonly FakeStartupRegistry _registry = new();

    [Theory]
    [InlineData(false, "\"C:\\Some folder\\SoundNation.exe\"")]
    [InlineData(true, "\"C:\\Some folder\\SoundNation.exe\" --minimized")]
    public void TurningOnWritesTheCommandAndReadsBack(bool hidden, string command)
    {
        var startup = Create();
        Assert.Equal(default, startup.Read());

        startup.TurnOn(hidden);

        Assert.Equal(command, _registry.Commands[Name]);
        Assert.Equal(new StartupEntry(IsOn: true, hidden, OtherCommand: null, IsTurnedOffInWindows: false), startup.Read());

        startup.TurnOff();
        Assert.Empty(_registry.Commands);
    }

    [Theory]
    [InlineData(@"c:\some FOLDER\soundnation.exe", false)]
    [InlineData(@"C:\Some folder\SoundNation.exe --MINIMIZED", true)]
    [InlineData("\"C:\\Some folder\\SoundNation.exe\"   --theme=dark --minimized", true)]
    [InlineData("\"C:\\Some folder\\SoundNation.exe\" --minimized-not", false)]
    [InlineData("\"C:\\Some folder\\SoundNation.exe", false)]
    public void AnEntryWrittenByHandIsStillThisCopys(string command, bool hidden)
    {
        _registry.Commands[Name] = command;

        Assert.Equal(new StartupEntry(IsOn: true, hidden, OtherCommand: null, IsTurnedOffInWindows: false), Create().Read());
    }

    [Fact]
    public void AnEntryOfAnotherCopyIsShownAndOnlyReplacedByTurningOn()
    {
        const string Other = "\"D:\\Portable\\SoundNation.exe\" --minimized";
        _registry.Commands[Name] = Other;
        _registry.Approvals[Name] = [3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8];
        var startup = Create();

        Assert.Equal(new StartupEntry(IsOn: false, IsHidden: false, Other, IsTurnedOffInWindows: false), startup.Read());

        startup.TurnOff();
        startup.RemoveOwn();
        Assert.Equal(Other, _registry.Commands[Name]);

        startup.TurnOn(hidden: false);
        Assert.True(startup.Read().IsOn);
    }

    [Theory]
    [InlineData(new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, true)]
    [InlineData(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 3 }, false)]
    [InlineData(new byte[0], false)]
    [InlineData(null, false)]
    public void OnlyWhatIsKnownToMeanOffCountsAsOff(byte[]? approval, bool isOff)
    {
        var startup = Create();
        startup.TurnOn(hidden: true);
        if (approval is not null)
        {
            _registry.Approvals[Name] = approval;
        }

        Assert.Equal(isOff, startup.Read().IsTurnedOffInWindows);
    }

    [Theory]
    [InlineData(259, false)]
    [InlineData(260, true)]
    public void APathThatIsTooLongForWindowsIsRefused(int commandLength, bool isTooLong)
    {
        // The command is the path, two quotes and " --minimized".
        var folder = new string('x', commandLength - 2 - " --minimized".Length - @"C:\\a.exe".Length);
        var startup = new StartWithWindows(_registry, Name, $@"C:\{folder}\a.exe", "--minimized");

        Assert.Equal(isTooLong, startup.IsPathTooLong);
        if (isTooLong)
        {
            Assert.Throws<InvalidOperationException>(() => startup.TurnOn(hidden: false));
            Assert.Empty(_registry.Commands);
        }
        else
        {
            startup.TurnOn(hidden: true);
            Assert.Equal(commandLength, _registry.Commands[Name].Length);
        }
    }

    [Theory]
    [InlineData("\"C:\\Some folder\\SoundNation.exe\"", true)]
    [InlineData("\"C:\\Some folder\\SoundNation.exe\" --minimized", true)]
    [InlineData("\"C:\\Some folder\\SoundNation.exe\" --theme=dark", false)]
    [InlineData("\"D:\\Portable\\SoundNation.exe\"", false)]
    public void UninstallingRemovesOnlyExactlyThisInstallsCommand(string command, bool isRemoved)
    {
        _registry.Commands[Name] = command;
        _registry.Commands["Another program"] = "\"C:\\Some folder\\SoundNation.exe\"";

        Create().RemoveOwn();

        Assert.Equal(!isRemoved, _registry.Commands.ContainsKey(Name));
        Assert.True(_registry.Commands.ContainsKey("Another program"));
    }

    private StartWithWindows Create() => new(_registry, Name, Program, "--minimized");
}
