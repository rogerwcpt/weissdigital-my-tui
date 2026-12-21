using System.Runtime.InteropServices;

namespace MyTui.Terminal;

/// <summary>
/// One Windows process hosted in a ConPTY pseudo-console and tracked by a Win32 Job Object.
/// Uses a 64 KiB read buffer matching <see cref="UnixPtyBackend"/>, O(1) Job Object PID queries
/// for busy detection, and KILL_ON_JOB_CLOSE so child trees never leak on exit.
/// </summary>
internal sealed class WindowsPtyBackend : IPtyBackend
{
    private readonly Lock _gate = new();
    private readonly int _pid;
    private IntPtr _pseudoConsole;
    private IntPtr _hostRead;
    private IntPtr _hostWrite;
    private IntPtr _process;
    private IntPtr _job;
    private Thread? _reader;
    private volatile bool _suppressOutput;
    private int _exited;
    private bool _disposed;

    private WindowsPtyBackend(
        IntPtr pseudoConsole,
        IntPtr hostRead,
        IntPtr hostWrite,
        IntPtr process,
        IntPtr job,
        int pid)
    {
        _pseudoConsole = pseudoConsole;
        _hostRead = hostRead;
        _hostWrite = hostWrite;
        _process = process;
        _job = job;
        _pid = pid;
    }

    public int Pid => _pid;

    public int? ExitCode { get; private set; }

    public bool IsRunning
    {
        get
        {
            if (Volatile.Read(ref _exited) != 0)
            {
                return false;
            }

            lock (_gate)
            {
                if (_process == IntPtr.Zero)
                {
                    return false;
                }

                return WindowsPtyNative.WaitForSingleObject(_process, 0) == WindowsPtyNative.WaitTimeout;
            }
        }
    }

    public bool IsBusy
    {
        get
        {
            if (!IsRunning)
            {
                return false;
            }

            lock (_gate)
            {
                if (_disposed || _job == IntPtr.Zero)
                {
                    return false;
                }

                return JobHasChildProcess(_job, (nuint)_pid);
            }
        }
    }

    public event Action<byte[]>? Output;

    internal static WindowsPtyBackend Start(
        string file,
        IReadOnlyList<string> arguments,
        int columns,
        int rows,
        IReadOnlyDictionary<string, string>? environment,
        string? workingDirectory)
    {
        IntPtr ptyInRead = IntPtr.Zero;
        IntPtr hostWrite = IntPtr.Zero;
        IntPtr hostRead = IntPtr.Zero;
        IntPtr ptyOutWrite = IntPtr.Zero;
        IntPtr pseudoConsole = IntPtr.Zero;
        IntPtr attrList = IntPtr.Zero;
        bool attrListReady = false;
        IntPtr job = IntPtr.Zero;
        IntPtr process = IntPtr.Zero;
        IntPtr thread = IntPtr.Zero;

        try
        {
            var pipeSecurity = new WindowsPtyNative.SecurityAttributes
            {
                Length = (uint)Marshal.SizeOf<WindowsPtyNative.SecurityAttributes>(),
                SecurityDescriptor = IntPtr.Zero,
                InheritHandle = 0,
            };

            if (!WindowsPtyNative.CreatePipe(out ptyInRead, out hostWrite, ref pipeSecurity, 0))
            {
                throw new IOException(WindowsPtyNative.Describe("CreatePipe (input)"));
            }

            if (!WindowsPtyNative.CreatePipe(out hostRead, out ptyOutWrite, ref pipeSecurity, 0))
            {
                throw new IOException(WindowsPtyNative.Describe("CreatePipe (output)"));
            }

            // Ensure host ends are never inherited by any child process.
            _ = WindowsPtyNative.SetHandleInformation(hostWrite, WindowsPtyNative.HandleFlagInherit, 0);
            _ = WindowsPtyNative.SetHandleInformation(hostRead, WindowsPtyNative.HandleFlagInherit, 0);

            var size = new WindowsPtyNative.Coord
            {
                X = ClampShort(columns),
                Y = ClampShort(rows),
            };
            int hr = WindowsPtyNative.CreatePseudoConsole(size, ptyInRead, ptyOutWrite, 0, out pseudoConsole);
            if (hr != 0)
            {
                throw new IOException(WindowsPtyNative.DescribeHResult("CreatePseudoConsole", hr));
            }

            // ConPTY duplicated the pipe ends it needs; closing our copies lets EOF propagate cleanly.
            CloseHandleIfOpen(ref ptyInRead);
            CloseHandleIfOpen(ref ptyOutWrite);

            nuint attrSize = 0;
            _ = WindowsPtyNative.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
            if (attrSize == 0)
            {
                throw new IOException(WindowsPtyNative.Describe("InitializeProcThreadAttributeList (size)"));
            }

            attrList = Marshal.AllocHGlobal((nint)attrSize);
            if (!WindowsPtyNative.InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
            {
                throw new IOException(WindowsPtyNative.Describe("InitializeProcThreadAttributeList"));
            }

            attrListReady = true;
            // PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE expects the HPCON handle value itself as lpValue.
            if (!WindowsPtyNative.UpdateProcThreadAttribute(
                    attrList,
                    0,
                    WindowsPtyNative.ProcThreadAttributePseudoConsole,
                    pseudoConsole,
                    (nuint)IntPtr.Size,
                    IntPtr.Zero,
                    IntPtr.Zero))
            {
                throw new IOException(WindowsPtyNative.Describe("UpdateProcThreadAttribute"));
            }

            job = CreateKillOnCloseJob();

            WindowsCommandLine.LaunchSpec launch = WindowsCommandLine.PrepareLaunch(file, arguments);
            char[] commandLineBuffer = (launch.CommandLine + "\0").ToCharArray();
            char[] envBlock = WindowsCommandLine.BuildEnvironmentBlock(environment);
            string? cwd = string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory;

            // Set STARTF_USESTDHANDLES with null std handles so CreateProcessW does not
            // duplicate redirected parent stdio pipes into the child (which would bypass ConPTY).
            var startup = new WindowsPtyNative.StartupInfoEx
            {
                StartupInfo = new WindowsPtyNative.StartupInfo
                {
                    Cb = (uint)Marshal.SizeOf<WindowsPtyNative.StartupInfoEx>(),
                    Flags = WindowsPtyNative.StartfUseStdHandles,
                    StdInput = IntPtr.Zero,
                    StdOutput = IntPtr.Zero,
                    StdError = IntPtr.Zero,
                },
                AttributeList = attrList,
            };

            WindowsPtyNative.ProcessInformation procInfo;
            uint flags = WindowsPtyNative.ExtendedStartupInfoPresent
                | WindowsPtyNative.CreateUnicodeEnvironment
                | WindowsPtyNative.CreateSuspended;

            unsafe
            {
                fixed (char* cmdPtr = commandLineBuffer)
                fixed (char* envPtr = envBlock)
                {
                    if (!WindowsPtyNative.CreateProcess(
                            launch.ApplicationName,
                            cmdPtr,
                            IntPtr.Zero,
                            IntPtr.Zero,
                            inheritHandles: false,
                            flags,
                            envPtr,
                            cwd,
                            ref startup,
                            out procInfo))
                    {
                        throw new IOException(WindowsPtyNative.Describe("CreateProcessW"));
                    }
                }
            }

            process = procInfo.Process;
            thread = procInfo.Thread;

            if (job != IntPtr.Zero && !WindowsPtyNative.AssignProcessToJobObject(job, process))
            {
                // Some restricted environments disallow nested job assignment; keep running without the job.
                CloseHandleIfOpen(ref job);
            }

            if (WindowsPtyNative.ResumeThread(thread) == uint.MaxValue)
            {
                throw new IOException(WindowsPtyNative.Describe("ResumeThread"));
            }

            CloseHandleIfOpen(ref thread);
            WindowsPtyNative.DeleteProcThreadAttributeList(attrList);
            attrListReady = false;
            Marshal.FreeHGlobal(attrList);
            attrList = IntPtr.Zero;

            var started = new WindowsPtyBackend(
                pseudoConsole,
                hostRead,
                hostWrite,
                process,
                job,
                checked((int)procInfo.ProcessId));

            // Ownership transferred to the backend instance.
            pseudoConsole = IntPtr.Zero;
            hostRead = IntPtr.Zero;
            hostWrite = IntPtr.Zero;
            process = IntPtr.Zero;
            job = IntPtr.Zero;
            return started;
        }
        catch
        {
            if (process != IntPtr.Zero)
            {
                _ = WindowsPtyNative.TerminateProcess(process, 1);
            }

            CloseHandleIfOpen(ref thread);
            CloseHandleIfOpen(ref process);
            CloseHandleIfOpen(ref job);
            if (attrListReady)
            {
                WindowsPtyNative.DeleteProcThreadAttributeList(attrList);
            }

            if (attrList != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(attrList);
            }

            if (pseudoConsole != IntPtr.Zero)
            {
                WindowsPtyNative.ClosePseudoConsole(pseudoConsole);
            }

            CloseHandleIfOpen(ref ptyInRead);
            CloseHandleIfOpen(ref ptyOutWrite);
            CloseHandleIfOpen(ref hostWrite);
            CloseHandleIfOpen(ref hostRead);
            throw;
        }
    }

    public void StartReading()
    {
        lock (_gate)
        {
            if (_disposed || _reader is not null)
            {
                return;
            }

            _reader = new Thread(ReadLoop)
            {
                IsBackground = true,
                Name = "conpty-reader",
            };
            _reader.Start();
        }
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return;
        }

        byte[] copy = data.ToArray();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_hostWrite == IntPtr.Zero)
            {
                return;
            }

            unsafe
            {
                fixed (byte* ptr = copy)
                {
                    int offset = 0;
                    while (offset < copy.Length)
                    {
                        if (!WindowsPtyNative.WriteFile(
                                _hostWrite,
                                ptr + offset,
                                (uint)(copy.Length - offset),
                                out uint written,
                                IntPtr.Zero)
                            || written == 0)
                        {
                            return;
                        }

                        offset += (int)written;
                    }
                }
            }
        }
    }

    public void Resize(int columns, int rows)
    {
        if (columns < 1 || rows < 1)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed || _pseudoConsole == IntPtr.Zero)
            {
                return;
            }

            var size = new WindowsPtyNative.Coord
            {
                X = ClampShort(columns),
                Y = ClampShort(rows),
            };
            _ = WindowsPtyNative.ResizePseudoConsole(_pseudoConsole, size);
        }
    }

    public bool PollExited()
    {
        if (_pid <= 0 || Volatile.Read(ref _exited) != 0)
        {
            return true;
        }

        lock (_gate)
        {
            if (_process == IntPtr.Zero)
            {
                Interlocked.Exchange(ref _exited, 1);
                return true;
            }

            if (WindowsPtyNative.WaitForSingleObject(_process, 0) == WindowsPtyNative.WaitObject0)
            {
                CaptureExitCode(_process);
                Interlocked.Exchange(ref _exited, 1);
                return true;
            }
        }

        return false;
    }

    public void Kill()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            TerminateTreeLocked();
        }
    }

    public void Dispose()
    {
        IntPtr pseudoConsole;
        IntPtr hostRead;
        IntPtr process;
        IntPtr job;
        Thread? reader;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _suppressOutput = true;

            // Close hostWrite first so the child sees EOF on stdin.
            CloseHandleIfOpen(ref _hostWrite);

            pseudoConsole = _pseudoConsole;
            _pseudoConsole = IntPtr.Zero;
            hostRead = _hostRead;
            process = _process;
            job = _job;
            reader = _reader;
        }

        // ConPTY's ClosePseudoConsole can block if nobody is draining hostRead.
        // If StartReading was never called, start a silent drain thread before closing.
        if (reader is null && hostRead != IntPtr.Zero)
        {
            reader = new Thread(() => DrainPipe(hostRead))
            {
                IsBackground = true,
                Name = "conpty-drain",
            };
            reader.Start();
        }

        // ClosePseudoConsole sends CTRL_CLOSE_EVENT and signals conhost to tear down.
        // Run it with a bounded grace period so a child ignoring CTRL_CLOSE_EVENT cannot hang Dispose.
        Task? closeTask = null;
        if (pseudoConsole != IntPtr.Zero)
        {
            closeTask = Task.Run(() => WindowsPtyNative.ClosePseudoConsole(pseudoConsole));
        }

        if (process != IntPtr.Zero)
        {
            uint waited = WindowsPtyNative.WaitForSingleObject(process, 500);
            if (waited != WindowsPtyNative.WaitObject0)
            {
                TerminateHandles(job, process);
                _ = WindowsPtyNative.WaitForSingleObject(process, 2000);
            }

            CaptureExitCode(process);
            Interlocked.Exchange(ref _exited, 1);
        }

        if (closeTask is not null && !closeTask.Wait(TimeSpan.FromMilliseconds(700)))
        {
            TerminateHandles(job, process);
            closeTask.Wait(TimeSpan.FromMilliseconds(700));
        }

        if (reader is not null && !reader.Join(TimeSpan.FromMilliseconds(700)))
        {
            TerminateHandles(job, process);
            CloseHandleIfOpen(ref hostRead);
            reader.Join(TimeSpan.FromMilliseconds(500));
        }

        lock (_gate)
        {
            if (hostRead != IntPtr.Zero)
            {
                _ = WindowsPtyNative.CloseHandle(hostRead);
            }

            _hostRead = IntPtr.Zero;
            CloseHandleIfOpen(ref _process);
            CloseHandleIfOpen(ref _job);
        }
    }

    internal static bool IsProcessRunning(int pid)
    {
        if (pid <= 0)
        {
            return false;
        }

        IntPtr handle = WindowsPtyNative.OpenProcess(
            WindowsPtyNative.ProcessQueryLimitedInformation,
            inheritHandle: false,
            (uint)pid);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return WindowsPtyNative.GetExitCodeProcess(handle, out uint code)
                && code == WindowsPtyNative.StillActive;
        }
        finally
        {
            _ = WindowsPtyNative.CloseHandle(handle);
        }
    }

    private void ReadLoop()
    {
        // Match UnixPtyBackend's 64 KiB read buffer so full-screen TUI redraws arrive in one read.
        byte[] buffer = new byte[64 * 1024];
        while (true)
        {
            IntPtr readHandle;
            lock (_gate)
            {
                readHandle = _hostRead;
            }

            if (readHandle == IntPtr.Zero)
            {
                break;
            }

            uint count;
            bool ok;
            unsafe
            {
                fixed (byte* ptr = buffer)
                {
                    ok = WindowsPtyNative.ReadFile(
                        readHandle,
                        ptr,
                        (uint)buffer.Length,
                        out count,
                        IntPtr.Zero);
                }
            }

            if (!ok || count == 0)
            {
                break;
            }

            if (_suppressOutput)
            {
                continue;
            }

            byte[] copy = new byte[count];
            Buffer.BlockCopy(buffer, 0, copy, 0, (int)count);
            try
            {
                Output?.Invoke(copy);
            }
            catch (Exception)
            {
                // The UI is going away. Keep draining until Dispose finishes.
            }
        }
    }

    private static void DrainPipe(IntPtr readHandle)
    {
        byte[] buffer = new byte[8192];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                while (WindowsPtyNative.ReadFile(readHandle, ptr, (uint)buffer.Length, out uint count, IntPtr.Zero)
                    && count > 0)
                {
                }
            }
        }
    }

    private void TerminateTreeLocked() => TerminateHandles(_job, _process);

    private static void TerminateHandles(IntPtr job, IntPtr process)
    {
        if (job != IntPtr.Zero)
        {
            _ = WindowsPtyNative.TerminateJobObject(job, 1);
        }

        if (process != IntPtr.Zero)
        {
            _ = WindowsPtyNative.TerminateProcess(process, 1);
        }
    }

    private void CaptureExitCode(IntPtr process)
    {
        if (ExitCode is null
            && WindowsPtyNative.GetExitCodeProcess(process, out uint code)
            && code != WindowsPtyNative.StillActive)
        {
            ExitCode = unchecked((int)code);
        }
    }

    private static unsafe IntPtr CreateKillOnCloseJob()
    {
        IntPtr job = WindowsPtyNative.CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var info = new WindowsPtyNative.JobObjectExtendedLimitInformation();
        info.BasicLimitInformation.LimitFlags = WindowsPtyNative.JobObjectLimitKillOnJobClose;
        if (!WindowsPtyNative.SetInformationJobObject(
                job,
                WindowsPtyNative.JobObjectInfoClassExtendedLimitInformation,
                &info,
                (uint)sizeof(WindowsPtyNative.JobObjectExtendedLimitInformation)))
        {
            _ = WindowsPtyNative.CloseHandle(job);
            return IntPtr.Zero;
        }

        return job;
    }

    private static unsafe bool JobHasChildProcess(IntPtr job, nuint rootPid)
    {
        // Header (8 bytes) + room for 16 process IDs. Even if more processes exist
        // (ERROR_MORE_DATA), Windows fills NumberOfAssignedProcesses (> 1).
        const int maxSlots = 16;
        int bufferBytes = sizeof(WindowsPtyNative.JobObjectBasicProcessIdListHeader) + (maxSlots * sizeof(nuint));
        byte* buffer = stackalloc byte[bufferBytes];
        bool ok = WindowsPtyNative.QueryInformationJobObject(
            job,
            WindowsPtyNative.JobObjectInfoClassBasicProcessIdList,
            buffer,
            (uint)bufferBytes,
            out _);

        if (!ok && Marshal.GetLastPInvokeError() != WindowsPtyNative.ErrorMoreData)
        {
            return false;
        }

        var header = *(WindowsPtyNative.JobObjectBasicProcessIdListHeader*)buffer;
        if (header.NumberOfAssignedProcesses > 1)
        {
            return true;
        }

        if (header.NumberOfProcessIdsInList == 1)
        {
            nuint onlyPid = *(nuint*)(buffer + sizeof(WindowsPtyNative.JobObjectBasicProcessIdListHeader));
            return onlyPid != 0 && onlyPid != rootPid;
        }

        return false;
    }

    private static short ClampShort(int value) => (short)Math.Clamp(value, 1, short.MaxValue);

    private static void CloseHandleIfOpen(ref IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            _ = WindowsPtyNative.CloseHandle(handle);
            handle = IntPtr.Zero;
        }
    }
}
