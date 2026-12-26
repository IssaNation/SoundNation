using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using static SoundNation.Platform.Windows.Workers.WorkerNativeMethods;

namespace SoundNation.Platform.Windows.Workers;

/// <summary>
/// The cage that Windows has for apps from its store (an AppContainer), for a program that this one starts. In there it can open no
/// network connection, and read only what was opened to the container: nothing of the user's until <see cref="Open"/> says so.
/// </summary>
/// <remarks>
/// Windows keeps a folder and an entry in the user's registry for each container, until <see cref="Delete"/>. What was opened to it stays
/// open to it, also to one that is made later with the same name.
/// </remarks>
public sealed unsafe class WorkerContainer
{
    private const int AlreadyExists = unchecked((int)0x800700B7);

    private WorkerContainer(SecurityIdentifier sid) => Sid = sid;

    /// <summary>Gets whom Windows takes the programs in it for.</summary>
    internal SecurityIdentifier Sid { get; }

    /// <summary>
    /// Makes the container, or finds the one that is there already.
    /// </summary>
    /// <param name="name">Its name, which can have letters, digits, dots and hyphens.</param>
    /// <returns>The container.</returns>
    /// <exception cref="Win32Exception">Windows did not make it.</exception>
    public static WorkerContainer Create(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var result = CreateAppContainerProfile(name, name, name, null, 0, out var sid);
        if (result == AlreadyExists)
        {
            result = DeriveAppContainerSidFromAppContainerName(name, out sid);
        }

        ThrowIfFailed(result);
        try
        {
            return new(new SecurityIdentifier(sid));
        }
        finally
        {
            FreeSid(sid);
        }
    }

    /// <summary>
    /// Removes what Windows keeps for the container. No program may run in it. It is no error if there is none.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <exception cref="Win32Exception">Windows did not remove it.</exception>
    public static void Delete(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ThrowIfFailed(DeleteAppContainerProfile(name));
    }

    /// <summary>
    /// Finds out whether this file, or this folder with all that is in it, was opened to the container.
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <returns>Whether <see cref="Open"/> was called for it.</returns>
    /// <exception cref="IOException">It is not there.</exception>
    /// <exception cref="UnauthorizedAccessException">The user may not know.</exception>
    public bool IsOpen(string path)
    {
        var rule = CreateRule(path, out var entry);
        return GetSecurity(entry)
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Any(other => other.IdentityReference == Sid
                && other.AccessControlType == AccessControlType.Allow
                && (other.FileSystemRights & rule.FileSystemRights) == rule.FileSystemRights
                && other.InheritanceFlags == rule.InheritanceFlags
                && other.PropagationFlags == PropagationFlags.None);
    }

    /// <summary>
    /// Lets the container read this file, or this folder with all that is in it and comes into it. That can take some seconds for a folder
    /// with many files. It changes nothing for other programs, except for those with low integrity, such as a web page's process: Windows keeps
    /// them from what a container may read.
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <exception cref="IOException">It is not there, or its drive has no permissions.</exception>
    /// <exception cref="UnauthorizedAccessException">The user may not change who can read it.</exception>
    public void Open(string path)
    {
        var rule = CreateRule(path, out var entry);
        var security = GetSecurity(entry);
        security.SetAccessRule(rule);
        SetSecurity(entry, security);
    }

    /// <summary>
    /// Takes back what <see cref="Open"/> did.
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <exception cref="IOException">It is not there, or its drive has no permissions.</exception>
    /// <exception cref="UnauthorizedAccessException">The user may not change who can read it.</exception>
    public void Close(string path)
    {
        var rule = CreateRule(path, out var entry);
        var security = GetSecurity(entry);
        security.RemoveAccessRuleAll(rule);
        SetSecurity(entry, security);
    }

    private static FileSystemSecurity GetSecurity(FileSystemInfo entry) => entry is DirectoryInfo folder
        ? folder.GetAccessControl(AccessControlSections.Access)
        : ((FileInfo)entry).GetAccessControl(AccessControlSections.Access);

    private static void SetSecurity(FileSystemInfo entry, FileSystemSecurity security)
    {
        if (entry is DirectoryInfo folder)
        {
            folder.SetAccessControl((DirectorySecurity)security);
        }
        else
        {
            ((FileInfo)entry).SetAccessControl((FileSecurity)security);
        }
    }

    private FileSystemAccessRule CreateRule(string path, out FileSystemInfo entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var isFolder = Directory.Exists(path);
        entry = isFolder ? new DirectoryInfo(path) : new FileInfo(path);
        return new(
            Sid,
            FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize,
            isFolder ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Allow);
    }

    private static void ThrowIfFailed(int result)
    {
        if (result < 0)
        {
            // The codes of Windows come wrapped.
            throw new Win32Exception(result & 0xFFFF, Marshal.GetPInvokeErrorMessage(result & 0xFFFF));
        }
    }
}
