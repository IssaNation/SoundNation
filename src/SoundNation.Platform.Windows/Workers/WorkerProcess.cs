using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using SoundNation.Core.Workers;
using static SoundNation.Platform.Windows.Workers.WorkerNativeMethods;

namespace SoundNation.Platform.Windows.Workers;

/// <summary>
/// Starts a program behind fences: it ends with this process at the latest, starts no other, has a limit on its memory,
/// and has next to no rights. <see cref="WorkerSide"/> is its counterpart in that program.
/// </summary>
public sealed unsafe class WorkerProcess : IWorkerProcess
{
    // Holds a few blocks of sound, so that the two processes do not wait for each other at every one.
    private const int PipeBytes = 256 * 1024;

    // How long Windows may take to clear away a process that was ended.
    private const uint EndMilliseconds = 2000;

    // No old ways to load a library into the process, and none from another PC or from a folder that a process with low
    // integrity can write to. Libraries of Windows are taken from its own folder first.
    private const ulong Mitigations = (1UL << 32) | (1UL << 52) | (1UL << 56) | (1UL << 60);

    // No memory that is both written and run.
    private const ulong NoDynamicCode = 1UL << 36;

    private readonly Lock _gate = new();
    private readonly SafeWaitHandle _process;
    private readonly SafeWaitHandle _job;
    private readonly AnonymousPipeServerStream _requests;
    private readonly AnonymousPipeServerStream _answers;
    private bool _disposed;

    private WorkerProcess(int id, SafeWaitHandle process, SafeWaitHandle job, AnonymousPipeServerStream requests, AnonymousPipeServerStream answers)
    {
        Id = id;
        _process = process;
        _job = job;
        _requests = requests;
        _answers = answers;
    }

    /// <summary>Gets the ID of the process.</summary>
    public int Id { get; }

    /// <inheritdoc/>
    public Stream Requests => _requests;

    /// <inheritdoc/>
    public Stream Answers => _answers;

    /// <summary>
    /// Gets the most memory the process has used so far.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The process was ended here.</exception>
    public long PeakMemoryBytes
    {
        get
        {
            JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits;
            ThrowIfFailed(QueryInformationJobObject(_job, JobObjectExtendedLimitInformation, &limits, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION), null));
            return (long)limits.PeakProcessMemoryUsed;
        }
    }

    /// <summary>
    /// Starts the program.
    /// </summary>
    /// <param name="program">The full path of the program.</param>
    /// <param name="arguments">Its arguments. The handles of its two pipes follow them.</param>
    /// <param name="memoryLimitBytes">The most memory it may use.</param>
    /// <param name="readsNothing">Whether it can read only what all users can. A PC can have a reason not to start it
    /// like that. Otherwise it can read what the user can, but change nothing either.</param>
    /// <returns>The process, which may still fail to start up.</returns>
    /// <exception cref="Win32Exception">Windows did not start it.</exception>
    public static WorkerProcess Start(string program, string arguments, long memoryLimitBytes, bool readsNothing) =>
        Start(program, arguments, memoryLimitBytes, readsNothing, container: null);

    /// <summary>
    /// Starts the program in a container. Unlike the other one it may make code while it runs, as Python does.
    /// </summary>
    /// <param name="program">The full path of the program. The container must be able to read it.</param>
    /// <param name="arguments">Its arguments. The handles of its two pipes follow them.</param>
    /// <param name="memoryLimitBytes">The most memory it may use.</param>
    /// <param name="container">The container.</param>
    /// <returns>The process, which may still fail to start up.</returns>
    /// <exception cref="Win32Exception">Windows did not start it.</exception>
    public static WorkerProcess Start(string program, string arguments, long memoryLimitBytes, WorkerContainer container)
    {
        ArgumentNullException.ThrowIfNull(container);
        return Start(program, arguments, memoryLimitBytes, readsNothing: true, container);
    }

    private static WorkerProcess Start(string program, string arguments, long memoryLimitBytes, bool readsNothing, WorkerContainer? container)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentException.ThrowIfNullOrWhiteSpace(arguments);

        // A build that is not native reads its libraries from its own folder while it runs, and compiles its code then.
        var isNative = !File.Exists(Path.ChangeExtension(program, ".dll"));
        var job = CreateJob(memoryLimitBytes);
        AnonymousPipeServerStream? requests = null;
        AnonymousPipeServerStream? answers = null;
        try
        {
            requests = new(PipeDirection.Out, HandleInheritability.Inheritable, PipeBytes);
            answers = new(PipeDirection.In, HandleInheritability.Inheritable, PipeBytes);
            var pipes = stackalloc nint[] { requests.ClientSafePipeHandle.DangerousGetHandle(), answers.ClientSafePipeHandle.DangerousGetHandle() };
            var commandLine = $"\"{program}\" {arguments} {pipes[0]} {pipes[1]}";
            var process = Start(program, commandLine, pipes, job, readsNothing, isNative, container);
            return new((int)process.ProcessId, new(process.Process, ownsHandle: true), job, requests, answers);
        }
        catch
        {
            requests?.Dispose();
            answers?.Dispose();
            job.Dispose();
            throw;
        }
        finally
        {
            // Only the process may hold these ends: a pipe ends when nobody has its other end any more. Closing the pipe
            // does not close them.
            requests?.DisposeLocalCopyOfClientHandle();
            answers?.DisposeLocalCopyOfClientHandle();
        }
    }

    /// <inheritdoc/>
    public long Share(SafeFileHandle file)
    {
        ArgumentNullException.ThrowIfNull(file);

        // Opened again instead of duplicated. A duplicate shares its state with the original, down to the queue that
        // finished reads are reported to, and a hostile process could then report things to this one.
        using var own = ReOpenFile(file, GenericRead, FileShareReadAndDelete, 0);
        if (own.IsInvalid)
        {
            throw new IOException("The file could not be opened again.", Marshal.GetHRForLastWin32Error());
        }

        ThrowIfFailed(DuplicateHandle(GetCurrentProcess(), own.DangerousGetHandle(), _process, out var shared, 0, inherit: false, DuplicateSameAccess));
        return shared;
    }

    /// <inheritdoc/>
    public void Kill()
    {
        try
        {
            TerminateJobObject(_job, 1);
        }
        catch (ObjectDisposedException)
        {
            // It has ended.
        }
    }

    /// <inheritdoc/>
    public int? WaitForExit(TimeSpan limit)
    {
        try
        {
            return WaitForSingleObject(_process, (uint)limit.TotalMilliseconds) == WaitObject0 && GetExitCodeProcess(_process, out var code) ? (int)code : null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ends the process and waits until it is gone, so that its program file is free. Windows takes a moment for that.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            TerminateJobObject(_job, 1);
            _ = WaitForSingleObject(_process, EndMilliseconds);
            _requests.Dispose();
            _answers.Dispose();
            _process.Dispose();
            _job.Dispose();
        }
    }

    private static SafeWaitHandle CreateJob(long memoryLimitBytes)
    {
        var job = new SafeWaitHandle(CreateJobObject(null, null), ownsHandle: true);
        try
        {
            ThrowIfFailed(!job.IsInvalid);
            var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            {
                LimitFlags = JobLimitKillOnJobClose | JobLimitActiveProcess | JobLimitProcessMemory | JobLimitDieOnUnhandledException,
                ActiveProcessLimit = 1,
                ProcessMemoryLimit = (nuint)memoryLimitBytes,
            };
            ThrowIfFailed(SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limits, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)));

            // No clipboard, no windows of others, no signing out, no display settings.
            var ui = JobUiLimitAll;
            ThrowIfFailed(SetInformationJobObject(job, JobObjectBasicUiRestrictions, &ui, sizeof(uint)));
            return job;
        }
        catch
        {
            job.Dispose();
            throw;
        }
    }

    private static PROCESS_INFORMATION Start(string program, string commandLine, nint* pipes, SafeWaitHandle job, bool readsNothing, bool isNative, WorkerContainer? container)
    {
        const int MaxAttributes = 5;
        nuint size = 0;
        InitializeProcThreadAttributeList(null, MaxAttributes, 0, ref size);
        var list = NativeMemory.Alloc(size);
        var isInitialized = false;
        try
        {
            ThrowIfFailed(InitializeProcThreadAttributeList(list, MaxAttributes, 0, ref size));
            isInitialized = true;

            // In the job from its first moment, and with no handle of this process but the two pipes.
            var jobHandle = job.DangerousGetHandle();
            ThrowIfFailed(UpdateProcThreadAttribute(list, 0, AttributeJobList, &jobHandle, (nuint)sizeof(nint), null, null));
            ThrowIfFailed(UpdateProcThreadAttribute(list, 0, AttributeHandleList, pipes, 2 * (nuint)sizeof(nint), null, null));
            var mitigations = isNative && container is null ? Mitigations | NoDynamicCode : Mitigations;
            uint noChildren = 1;
            var sid = stackalloc byte[SecurityIdentifier.MaxBinaryLength];
            var capabilities = new SECURITY_CAPABILITIES { AppContainerSid = sid };
            if (readsNothing)
            {
                ThrowIfFailed(UpdateProcThreadAttribute(list, 0, AttributeMitigationPolicy, &mitigations, sizeof(ulong), null, null));
                ThrowIfFailed(UpdateProcThreadAttribute(list, 0, AttributeChildProcessPolicy, &noChildren, sizeof(uint), null, null));
            }

            if (container is not null)
            {
                var bytes = new byte[container.Sid.BinaryLength];
                container.Sid.GetBinaryForm(bytes, 0);
                bytes.CopyTo(new Span<byte>(sid, bytes.Length));
                ThrowIfFailed(UpdateProcThreadAttribute(list, 0, AttributeSecurityCapabilities, &capabilities, (nuint)sizeof(SECURITY_CAPABILITIES), null, null));
            }

            // Without the flag the pointer would turn into the busy one for a few seconds.
            var startup = new STARTUPINFOEXW { Size = (uint)sizeof(STARTUPINFOEXW), Flags = StartfForceOffFeedback, AttributeList = list };

            // A console program, such as Python, gets no console. If this process has none to share, as an app with a window, Windows would start
            // another process to make one, the job does not allow that, and the program would wait for it for ever.
            const uint Flags = ExtendedStartupInfoPresent | NormalPriorityClass | CreateUnicodeEnvironment | DetachedProcess;

            // Not in the folder this process works in, which it would keep in use.
            fixed (char* application = program, arguments = (commandLine + '\0').ToCharArray(), folder = Environment.SystemDirectory, environment = WorkerEnvironment.Create(inContainer: container is not null))
            {
                // In a container it is the container that says what it can read.
                var needsLoan = readsNothing && isNative && container is null;
                using var token = WorkerToken.Create(needsLoan ? WorkerReach.NothingOfTheUser : WorkerReach.AllOfTheUser);
                ThrowIfFailed(CreateProcessAsUser(token, application, arguments, null, null, true, Flags | (needsLoan ? CreateSuspended : 0), environment, folder, &startup, out var process));
                if (needsLoan)
                {
                    LendRights(process);
                }

                CloseHandle(process.Thread);
                return process;
            }
        }
        finally
        {
            if (isInitialized)
            {
                DeleteProcThreadAttributeList(list);
            }

            NativeMemory.Free(list);
        }
    }

    // The program may be in the profile folder, which the process cannot read. So its first thread can, until it has
    // loaded what it needs and gives that right back, before it gets anything to work on.
    private static void LendRights(PROCESS_INFORMATION process)
    {
        try
        {
            using var token = WorkerToken.Create(WorkerReach.LentToTheFormer);
            ThrowIfFailed(DuplicateTokenEx(token, TokenQuery | TokenImpersonate, null, SecurityImpersonation, TokenImpersonation, out var lent));
            using (lent)
            {
                ThrowIfFailed(SetThreadToken(process.Thread, lent));
            }

            ThrowIfFailed(ResumeThread(process.Thread) != uint.MaxValue);
        }
        catch
        {
            // The job, which the caller closes, ends the process.
            CloseHandle(process.Thread);
            CloseHandle(process.Process);
            throw;
        }
    }

    private static void ThrowIfFailed(bool succeeded)
    {
        if (!succeeded)
        {
            throw new Win32Exception();
        }
    }
}
