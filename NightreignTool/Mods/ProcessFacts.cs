using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using NightreignTool.Memory;

namespace NightreignTool.Mods;

/// <summary>What another program can be asked from outside: which files are loaded into it, and the variables it was started with.</summary>
public sealed record ProcessFacts(int Id, DateTime Started, string Exe, IReadOnlyList<string> Modules, IReadOnlyDictionary<string, string> Variables)
{
    private static readonly IReadOnlyDictionary<string, string> NoVariables = new Dictionary<string, string>();

    /// <summary>null: it has ended, or Windows does not let the tool look.</summary>
    public static ProcessFacts? Of(Process process)
    {
        try
        {
            process.Refresh(); // the list of modules is kept from the last look, and the mod's own come late
            var modules = process.Modules.Cast<ProcessModule>().Select(m => m.FileName).Where(f => f != "").ToList();
            return new ProcessFacts(process.Id, process.StartTime, process.MainModule?.FileName ?? "", modules, VariablesOf(process.Id));
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    #region The variables

    private const uint Query = 0x0400, Read = 0x0010;
    private const int Peb = 8, Parameters = 0x20, Block = 0x80, BlockSize = 0x3F0; // of a 64-bit program, as in winternl.h
    private const int Most = 1 << 20;

    private static unsafe IReadOnlyDictionary<string, string> VariablesOf(int process)
    {
        var handle = Kernel32.OpenProcess(Query | Read, false, process);
        if (handle == 0) return NoVariables;
        try
        {
            var basic = stackalloc nint[6];
            if (Kernel32.NtQueryInformationProcess(handle, 0, basic, 6 * sizeof(nint), out _) != 0) return NoVariables;
            if (At(*(nint*)((byte*)basic + Peb) + Parameters) is not (var parameters and not 0)) return NoVariables;
            nint block = At(parameters + Block), size = At(parameters + BlockSize);
            if (block == 0 || size is <= 0 or > Most) return NoVariables;
            var bytes = new byte[size];
            fixed (byte* into = bytes)
                if (!Kernel32.ReadProcessMemory(handle, block, into, size, out var read) || read != size) return NoVariables;
            return Split(Encoding.Unicode.GetString(bytes));
        }
        finally
        {
            Kernel32.CloseHandle(handle);
        }

        nint At(nint address)
        {
            nint value = 0;
            return Kernel32.ReadProcessMemory(handle, address, &value, sizeof(nint), out _) ? value : 0;
        }
    }

    /// <summary>NAME=value, a zero behind each, an empty one at the end.</summary>
    internal static IReadOnlyDictionary<string, string> Split(string block)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var one in block.Split('\0'))
        {
            if (one == "") break;
            if (one.IndexOf('=', 1) is var at and > 0) all[one[..at]] = one[(at + 1)..];
        }

        return all;
    }

    #endregion
}
