using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GameAgent.Inference;

/// <summary>Windows terminates the process group when the owner closes. By default no helpers are allowed.</summary>
internal static class ChildJob
{
    private const uint OneProcess = 0x00000008;
    private const uint KillOnJobClose = 0x00002000;
    private const int ExtendedLimitInformation = 9;

    public static SafeFileHandle Create(uint maxProcesses = 1)
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        var limits = new Limits { Flags = KillOnJobClose | OneProcess, ActiveProcesses = maxProcesses };
        if (!job.IsInvalid && SetInformationJobObject(job, ExtendedLimitInformation, ref limits, Marshal.SizeOf<Limits>()))
            return job;
        var error = new Win32Exception(Marshal.GetLastWin32Error());
        job.Dispose();
        throw error;
    }

    public static void Attach(SafeFileHandle job, Process process)
    {
        if (!AssignProcessToJobObject(job, process.SafeHandle))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, Windows x64.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct Limits
    {
        [FieldOffset(16)] public uint Flags;
        [FieldOffset(40)] public uint ActiveProcesses;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref Limits value, int length);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
}
