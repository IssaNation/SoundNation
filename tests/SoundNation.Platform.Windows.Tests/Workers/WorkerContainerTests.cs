using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using SoundNation.Platform.Windows.Workers;

namespace SoundNation.Platform.Windows.Tests.Workers;

/// <summary>
/// What a program in a container can and cannot do, with the PowerShell of Windows as the program.
/// </summary>
public sealed class WorkerContainerTests : IDisposable
{
    // Only so that a mistake does not hang the tests.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly string _folder = Directory.CreateTempSubdirectory("SoundNation.Tests.").FullName;
    private readonly string _name = $"SoundNation.Tests.{Guid.NewGuid():N}";

    public void Dispose()
    {
        WorkerContainer.Delete(_name);
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void AProgramInItReadsOnlyWhatWasOpenedAndReachesNobody()
    {
        var container = WorkerContainer.Create(_name);
        var opened = Directory.CreateDirectory(Path.Combine(_folder, "opened", "inner")).FullName;
        var allowed = Write(Path.Combine(opened, "file"));
        var secret = Write(Path.Combine(_folder, "secret"));
        var single = Write(Path.Combine(_folder, "single"));
        container.Open(Path.GetDirectoryName(opened)!);
        container.Open(single);
        var later = Write(Path.Combine(opened, "later"));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        // The same outside first, so that a mistake in the script does not look like a fence.
        const string Everything = "allowed later single secret write connect";
        Assert.Equal(Everything, Try(null));
        Assert.Equal("allowed later single", Try(container));

        string Try(WorkerContainer? cage)
        {
            string[] tries =
            [
                Read("allowed", allowed),
                Read("later", later),
                Read("single", single),
                Read("secret", secret),
                $"Try-It write {{ [IO.File]::WriteAllText('{Path.Combine(opened, "new")}', 'x') }}",
                $"Try-It connect {{ if (-not [Net.Sockets.TcpClient]::new().ConnectAsync('127.0.0.1', {port}).Wait(2000)) {{ throw 'no' }} }}",
            ];
            return Run(cage, tries);
        }
    }

    [Fact]
    public void WhatWasOpenedCanBeClosedAgain()
    {
        var container = WorkerContainer.Create(_name);
        var file = Write(Path.Combine(_folder, "file"));
        var before = Rules(_folder);
        Assert.False(container.IsOpen(_folder));
        Assert.False(container.IsOpen(file));

        container.Open(_folder);
        container.Open(_folder);

        Assert.True(container.IsOpen(_folder));
        Assert.Equal(before.Count + 1, Rules(_folder).Count);

        container.Close(_folder);

        Assert.False(container.IsOpen(_folder));
        Assert.Equal(before, Rules(_folder));
        Assert.Equal("", Run(container, [Read("file", file)]));
    }

    [Fact]
    public void ItIsTheSameOneEachTime()
    {
        var first = WorkerContainer.Create(_name);
        first.Open(_folder);

        Assert.Equal(first.Sid, WorkerContainer.Create(_name).Sid);
        WorkerContainer.Delete(_name);
        WorkerContainer.Delete(_name);
        Assert.True(WorkerContainer.Create(_name).IsOpen(_folder));
    }

    [Fact]
    public void WhatIsNotThereCannotBeOpened()
    {
        var container = WorkerContainer.Create(_name);

        Assert.ThrowsAny<IOException>(() => container.Open(Path.Combine(_folder, "missing")));
        Assert.ThrowsAny<IOException>(() => container.IsOpen(Path.Combine(_folder, "missing")));
        Assert.Throws<Win32Exception>(() => WorkerContainer.Create("not/a\\name"));
    }

    private static string Write(string path)
    {
        File.WriteAllText(path, "x");
        return path;
    }

    private static string Read(string name, string path) => $"Try-It {name} {{ [IO.File]::ReadAllText('{path}') }}";

    // Makes each try in a PowerShell, in the container or as any other program, and returns the names of those that worked.
    private static string Run(WorkerContainer? container, string[] tries)
    {
        var script = $$"""
            & { param($requests, $answers)
            $worked = [Collections.Generic.List[string]]::new()
            function Try-It($name, $what) { try { [void](& $what); $worked.Add($name) } catch { } }
            {{string.Join("; ", tries)}}
            $out = if ($answers) { [IO.Pipes.AnonymousPipeClientStream]::new('Out', $answers) } else { [Console]::OpenStandardOutput() }
            $bytes = [Text.Encoding]::UTF8.GetBytes($worked -join ' ')
            $out.Write($bytes, 0, $bytes.Length); $out.Dispose() }
            """.ReplaceLineEndings("; ").Replace("param($requests, $answers); ", "param($requests, $answers) ", StringComparison.Ordinal);
        var program = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var arguments = $"-NoProfile -NonInteractive -Command {script}";
        if (container is null)
        {
            using var free = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, CreateNoWindow = true })!;
            return free.StandardOutput.ReadToEnd();
        }

        using var process = WorkerProcess.Start(program, arguments, memoryLimitBytes: 1L << 30, container);
        var reading = new StreamReader(process.Answers).ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.True(reading.Wait(Limit), "It did not end.");
        Assert.Equal(0, process.WaitForExit(Limit));
        return reading.Result;
    }

    private static List<string> Rules(string folder) =>
    [
        .. new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access)
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => $"{rule.IdentityReference} {rule.FileSystemRights} {rule.InheritanceFlags} {rule.AccessControlType} {rule.IsInherited}"),
    ];
}
