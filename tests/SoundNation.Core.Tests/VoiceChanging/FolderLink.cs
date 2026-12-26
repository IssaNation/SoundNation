using System.Diagnostics;

namespace SoundNation.Core.Tests.VoiceChanging;

/// <summary>
/// A link from one folder to another. It is a junction, because Windows lets everybody make those.
/// </summary>
internal sealed class FolderLink : IDisposable
{
    private readonly string _link;

    public FolderLink(string link, string target)
    {
        _link = link;
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/d", "/c", "mklink", "/J", link, target]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        Assert.Equal(target, new DirectoryInfo(link).LinkTarget);
    }

    // Deleting a folder with all that is in it fails at a link in there.
    public void Dispose() => Directory.Delete(_link);
}
