using System;
using System.Runtime.InteropServices;

namespace NightreignTool.Memory;

internal static unsafe partial class Kernel32
{
    public const uint MemCommit = 0x1000, MemReserve = 0x2000, PageExecuteReadwrite = 0x40;

    /// <summary>Threads, reading, writing, memory operations, information, suspend and resume.</summary>
    public const uint GameAccess = 0x0002 | 0x0010 | 0x0020 | 0x0008 | 0x0400 | 0x0800;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReadProcessMemory(nint process, nint address, void* buffer, nint size, out nint read);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WriteProcessMemory(nint process, nint address, void* buffer, nint size, out nint written);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint VirtualAllocEx(nint process, nint address, nint size, uint type = MemCommit | MemReserve,
        uint protection = PageExecuteReadwrite);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool VirtualFreeEx(nint process, nint address, nint size, uint type);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FlushInstructionCache(nint process, nint address, nint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    [LibraryImport("ntdll.dll")]
    public static partial int NtQueryInformationProcess(nint process, int what, void* into, int size, out int written);

    [LibraryImport("ntdll.dll")]
    public static partial int NtSuspendProcess(nint process);

    [LibraryImport("ntdll.dll")]
    public static partial int NtResumeProcess(nint process);
}
