using System.IO.Compression;
using SoundNation.Core.VoiceChanging;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.Core.Tests.VoiceChanging.Fetching;

/// <summary>
/// An engine that has every file it needs, with next to nothing in them.
/// </summary>
internal static class FakeEngine
{
    /// <summary>
    /// Puts the parts of an engine on a server: an archive with a library, one with Python, and the other files one by one.
    /// </summary>
    /// <param name="server">The server.</param>
    /// <param name="library">What is in the library.</param>
    public static EngineList CreateList(FakeServer server, byte[] library) => new(
        "engine-1",
        ["/tests/", ".lib"],
        100,
        [
            AddArchive(
                server,
                "library.whl",
                "runtime/Lib/site-packages",
                library.Length + 3,
                ("library/library.dll", library),
                ("library/tests/test.py", [1]),
                ("library/more/a.lib", [1]),
                ("library.libs/b.dll", [1, 2, 3])),
            AddArchive(server, "python.zip", "runtime", 4, ("python.exe", [1, 2, 3, 4])),
            .. EngineFolder.RequiredFiles.Where(file => file != @"runtime\python.exe").Append(@"assets\hubert_base\pytorch_model.bin").Select(file => AddFile(server, file.Replace('\\', '/'))),
        ]);

    /// <summary>
    /// Puts an archive on a server.
    /// </summary>
    public static EnginePart AddArchive(FakeServer server, string name, string folder, long unpacked, params ReadOnlySpan<(string Name, byte[] Content)> files)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in files)
            {
                using var entry = archive.CreateEntry(path).Open();
                entry.Write(content);
            }
        }

        var file = server.Add(name, stream.ToArray());
        return new(name, "1", "MIT", file.Url, file.Size, file.Sha256, folder, unpacked, null);
    }

    private static EnginePart AddFile(FakeServer server, string name)
    {
        var file = server.Add(name, [.. name.Select(character => (byte)character)]);
        return new(name, "1", "MIT", file.Url, file.Size, file.Sha256, null, 0, name);
    }
}
