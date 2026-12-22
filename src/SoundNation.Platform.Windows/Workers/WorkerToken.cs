using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using static SoundNation.Platform.Windows.Workers.WorkerNativeMethods;

namespace SoundNation.Platform.Windows.Workers;

/// <summary>
/// The rights of a worker: those of this process, less nearly everything.
/// </summary>
internal static unsafe class WorkerToken
{
    // Without these the system's own files and the user's desktop, which some system libraries want to see, are
    // out of reach.
    private static readonly SecurityIdentifier Everyone = new(WellKnownSidType.WorldSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);
    private static readonly SecurityIdentifier Restricted = new(WellKnownSidType.RestrictedCodeSid, null);
    private static readonly SecurityIdentifier LowIntegrity = new(WellKnownSidType.WinLowLabelSid, null);

    /// <summary>
    /// Makes a token without privileges and without the rights that come from groups, at low integrity: the process can
    /// change nothing that belongs to the user.
    /// </summary>
    /// <param name="reach">What it can read.</param>
    public static SafeAccessTokenHandle Create(WorkerReach reach)
    {
        ThrowIfFailed(OpenProcessToken(GetCurrentProcess(), TokenAssignPrimary | TokenDuplicate | TokenQuery | TokenAdjustDefault, out var own));
        using (own)
        {
            using var identity = WindowsIdentity.GetCurrent();
            var disabled = identity.Groups!.Cast<SecurityIdentifier>().Where(group => group != Everyone && group != Users).ToList();
            var logon = LogonSid(own);

            // With such a list, Windows grants only what both the token and the list would be granted.
            List<SecurityIdentifier> restricting = reach switch
            {
                WorkerReach.NothingOfTheUser => [Everyone, Users, Restricted, .. logon],
                WorkerReach.LentToTheFormer => [Everyone, Users, Restricted, .. logon, identity.User!],
                _ => [],
            };
            using var disabledSids = new SidArray(disabled);
            using var restrictingSids = new SidArray(restricting);
            ThrowIfFailed(CreateRestrictedToken(
                own,
                DisableMaxPrivilege,
                disabledSids.Count,
                disabledSids.Entries,
                0,
                null,
                restrictingSids.Count,
                restrictingSids.Entries,
                out var token));
            try
            {
                using var label = new SidArray([LowIntegrity], SeGroupIntegrity);
                ThrowIfFailed(SetTokenInformation(token, TokenIntegrityLevel, label.Entries, (uint)(sizeof(SID_AND_ATTRIBUTES) + LowIntegrity.BinaryLength)));
                if (restricting.Count > 0)
                {
                    OpenOwnObjects(token, identity.User!);
                }

                return token;
            }
            catch
            {
                token.Dispose();
                throw;
            }
        }
    }

    // What a process makes is open to its user by default, and that is not enough for a process with such a list: it
    // could not even open its own threads.
    private static void OpenOwnObjects(SafeAccessTokenHandle token, SecurityIdentifier user)
    {
        const int All = 0x10000000;
        var acl = new RawAcl(GenericAcl.AclRevision, 3);
        foreach (var sid in new[] { user, Restricted, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
        {
            acl.InsertAce(acl.Count, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, All, sid, isCallback: false, opaque: null));
        }

        var bytes = new byte[acl.BinaryLength];
        acl.GetBinaryForm(bytes, 0);
        fixed (byte* first = bytes)
        {
            ThrowIfFailed(SetTokenInformation(token, TokenDefaultDacl, &first, (uint)sizeof(nint)));
        }
    }

    private static void ThrowIfFailed(bool succeeded)
    {
        if (!succeeded)
        {
            throw new Win32Exception();
        }
    }

    // The group of everything that was started since the user signed in. A service has none.
    private static List<SecurityIdentifier> LogonSid(SafeAccessTokenHandle token)
    {
        var buffer = stackalloc byte[256];
        return GetTokenInformation(token, TokenLogonSid, buffer, 256, out _) && ((TOKEN_GROUPS*)buffer)->GroupCount == 1
            ? [new SecurityIdentifier((nint)((TOKEN_GROUPS*)buffer)->FirstGroup.Sid)]
            : [];
    }

    // Security identifiers in memory, as Windows takes them.
    private sealed class SidArray : IDisposable
    {
        private readonly byte* _sids;

        public SidArray(List<SecurityIdentifier> sids, uint attributes = 0)
        {
            Count = (uint)sids.Count;
            Entries = (SID_AND_ATTRIBUTES*)NativeMemory.Alloc((nuint)Math.Max(1, sids.Count), (nuint)sizeof(SID_AND_ATTRIBUTES));
            _sids = (byte*)NativeMemory.Alloc((nuint)Math.Max(1, sids.Sum(sid => sid.BinaryLength)));
            var at = _sids;
            for (var i = 0; i < sids.Count; i++)
            {
                var bytes = new byte[sids[i].BinaryLength];
                sids[i].GetBinaryForm(bytes, 0);
                bytes.CopyTo(new Span<byte>(at, bytes.Length));
                Entries[i] = new() { Sid = at, Attributes = attributes };
                at += bytes.Length;
            }
        }

        public uint Count { get; }

        public SID_AND_ATTRIBUTES* Entries { get; }

        public void Dispose()
        {
            NativeMemory.Free(Entries);
            NativeMemory.Free(_sids);
        }
    }
}

/// <summary>What a worker can read.</summary>
internal enum WorkerReach
{
    /// <summary>What the user can read.</summary>
    AllOfTheUser,

    /// <summary>Only what all users can read, such as Windows itself. So not the profile folder.</summary>
    NothingOfTheUser,

    /// <summary>What the user can read, in the form that a thread of a process with less can take on.</summary>
    LentToTheFormer,
}
