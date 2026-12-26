using System.Security;

namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// Looks through folders that the user chose, which can be a whole drive. It never throws for what it finds there.
/// </summary>
internal static class FolderSearch
{
    /// <summary>
    /// Tells whether an exception says that a path is odd, or that what is there cannot be read.
    /// </summary>
    public static bool IsPathProblem(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;

    /// <summary>
    /// Goes through a folder and those in it, the nearest first. Hidden ones, those of the system, links and what cannot be read are left out.
    /// </summary>
    /// <param name="folder">The full path of the folder. It comes first.</param>
    /// <param name="depth">How many folders deeper to go.</param>
    /// <param name="limit">How many folders to give at most.</param>
    /// <param name="skip">Tells which other folders to leave out, with all that is in them.</param>
    public static IEnumerable<string> Walk(string folder, int depth, int limit, Func<string, bool>? skip = null)
    {
        var waiting = new Queue<(string Folder, int Depth)>([(folder, 0)]);
        var found = 1;
        while (waiting.TryDequeue(out var next))
        {
            yield return next.Folder;
            if (next.Depth == depth || found >= limit)
            {
                continue;
            }

            // A link can lead back to where the search came from, or to another PC.
            var children = Take(
                () => Directory.EnumerateDirectories(next.Folder, "*", Leaving(FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)),
                limit - found);
            foreach (var child in children.Where(child => skip?.Invoke(child) != true))
            {
                waiting.Enqueue((child, next.Depth + 1));
                found++;
            }
        }
    }

    /// <summary>
    /// Finds the files of a folder, by name.
    /// </summary>
    /// <param name="folder">The full path of the folder. It need not exist.</param>
    /// <param name="pattern">Such as <c>*.pth</c>.</param>
    /// <param name="limit">How many files to give at most.</param>
    public static List<string> FindFiles(string folder, string pattern, int limit)
    {
        // Files in OneDrive look like links, so those are not left out.
        var files = Take(() => Directory.EnumerateFiles(folder, pattern, Leaving(FileAttributes.Hidden | FileAttributes.System)), limit);
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return files;
    }

    private static EnumerationOptions Leaving(FileAttributes attributes) => new() { IgnoreInaccessible = true, AttributesToSkip = attributes };

    private static List<string> Take(Func<IEnumerable<string>> find, int limit)
    {
        var found = new List<string>();
        try
        {
            found.AddRange(find().Take(limit));
        }
        catch (Exception exception) when (IsPathProblem(exception))
        {
            // What was found until then counts.
        }

        return found;
    }
}
