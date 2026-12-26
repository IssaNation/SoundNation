using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using SoundNation.Platform.Windows.Workers;

namespace SoundNation.Platform.Windows.Tests.Workers;

/// <summary>
/// What a program in a container can and cannot do, with a small console program that the compiler of Windows makes.
/// </summary>
public sealed class WorkerContainerTests : IDisposable
{
    // The last two arguments are the pipes. The compiler knows only an old C#.
    private const string Probe = """
        using System;
        using System.Collections.Generic;
        using System.IO;
        using System.IO.Pipes;
        using System.Net.Sockets;
        using System.Runtime.InteropServices;
        using System.Text;

        static class Probe
        {
            [DllImport("kernel32.dll")]
            static extern uint GetConsoleCP();

            static void Try(string what, string with)
            {
                switch (what)
                {
                    case "read": File.ReadAllText(with); return;
                    case "write": File.WriteAllText(with, "x"); return;
                    case "connect": if (new TcpClient().ConnectAsync("127.0.0.1", int.Parse(with)).Wait(2000)) { return; } break;
                    case "console": if (GetConsoleCP() != 0) { return; } break;
                }

                throw new InvalidOperationException();
            }

            static void Main(string[] args)
            {
                var worked = new List<string>();
                for (var i = 0; i < args.Length - 2; i++)
                {
                    var attempt = args[i].Split('|');
                    try { Try(attempt[1], attempt[2]); worked.Add(attempt[0]); } catch (Exception) { }
                }

                var answers = args[args.Length - 1];
                using (var stream = answers == "-" ? Console.OpenStandardOutput() : new AnonymousPipeClientStream(PipeDirection.Out, answers))
                {
                    var bytes = Encoding.UTF8.GetBytes(string.Join(" ", worked));
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
        }
        """;

    private static readonly string Compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");

    // Only so that a mistake does not hang the tests.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly string _folder = Directory.CreateTempSubdirectory("SoundNation.Tests.").FullName;
    private readonly string _programs = Directory.CreateTempSubdirectory("SoundNation.Tests.").FullName;
    private readonly string _name = $"SoundNation.Tests.{Guid.NewGuid():N}";

    public void Dispose()
    {
        WorkerContainer.Delete(_name);
        Directory.Delete(_folder, recursive: true);
        Directory.Delete(_programs, recursive: true);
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
                $"write|write|{Path.Combine(opened, "new")}",
                $"connect|connect|{port}",
            ];
            return Run(cage, tries);
        }
    }

    // The app has a window and no console. There, a console program that wants one waits for ever: Windows makes it with one more process, and
    // the job does not allow that. Here it could share the one of the tests, if they have one, and nobody would notice.
    [Fact]
    public void AConsoleProgramGetsNoConsole()
    {
        Assert.Equal("console", Run(null, "console|console|"));
        Assert.Equal("", Run(WorkerContainer.Create(_name), "console|console|"));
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
        Assert.Equal("", Run(container, Read("file", file)));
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

    private static string Read(string name, string path) => $"{name}|read|{path}";

    // Makes each try in a program, in the container or as any other one, and returns the names of those that worked.
    private string Run(WorkerContainer? container, params string[] tries)
    {
        var program = Path.Combine(_programs, "probe.exe");
        if (!File.Exists(program))
        {
            var source = Path.Combine(_programs, "probe.cs");
            File.WriteAllText(source, Probe);
            using var compiler = Process.Start(new ProcessStartInfo(Compiler, ["/nologo", $"/out:{program}", source]) { CreateNoWindow = true })!;
            compiler.WaitForExit();
            Assert.Equal(0, compiler.ExitCode);
        }

        var arguments = string.Join(' ', tries.Select(attempt => $"\"{attempt}\""));
        if (container is null)
        {
            using var free = Process.Start(new ProcessStartInfo(program, $"{arguments} - -") { RedirectStandardOutput = true, CreateNoWindow = true })!;
            return free.StandardOutput.ReadToEnd();
        }

        container.Open(_programs);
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
