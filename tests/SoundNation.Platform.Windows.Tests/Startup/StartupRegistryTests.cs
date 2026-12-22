using Microsoft.Win32;
using SoundNation.Platform.Windows.Startup;

namespace SoundNation.Platform.Windows.Tests.Startup;

// On a key of its own, which Windows does not read. No test may touch the real Run key.
public sealed class StartupRegistryTests : IDisposable
{
    private const string Parent = @"Software\SoundNation.Tests";

    private readonly string _root = $@"{Parent}\{Guid.NewGuid():N}";

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(Parent);
        if (parent is { SubKeyCount: 0 })
        {
            Registry.CurrentUser.DeleteSubKey(Parent, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void ACommandIsWrittenReadAndDeleted()
    {
        var registry = new StartupRegistry(_root);
        Assert.Null(registry.ReadCommand("SoundNation"));
        registry.DeleteCommand("SoundNation");

        registry.WriteCommand("SoundNation", "\"%TEMP%\\a.exe\" --minimized");
        registry.WriteCommand("Other", "b.exe");

        Assert.Equal("\"%TEMP%\\a.exe\" --minimized", registry.ReadCommand("SoundNation"));
        registry.DeleteCommand("SoundNation");
        registry.DeleteCommand("SoundNation");
        Assert.Null(registry.ReadCommand("SoundNation"));
        Assert.Equal("b.exe", registry.ReadCommand("Other"));
    }

    [Fact]
    public void WindowsNoteAboutAnEntryIsRead()
    {
        var registry = new StartupRegistry(_root);
        Assert.Null(registry.ReadApproval("SoundNation"));

        using (var key = Registry.CurrentUser.CreateSubKey(_root + @"\Explorer\StartupApproved\Run"))
        {
            key.SetValue("SoundNation", new byte[] { 3, 0 }, RegistryValueKind.Binary);
            key.SetValue("Text", "3");
        }

        Assert.Equal([3, 0], registry.ReadApproval("SoundNation"));
        Assert.Null(registry.ReadApproval("Text"));
    }
}
