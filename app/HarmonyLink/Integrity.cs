using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HarmonyLink;

/// <summary>
/// Facts about this process token, written to startup.log so a launch that cannot use the
/// notification area can be diagnosed from the log alone.
/// </summary>
internal static class Integrity
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint TOKEN_QUERY = 0x0008;
    private const int TokenIsAppContainer = 29;
    private const int TokenIntegrityLevel = 25;

    private static readonly Dictionary<uint, string> Levels = new()
    {
        [0x0000] = "Untrusted",
        [0x1000] = "Low",
        [0x2000] = "Medium",
        [0x2100] = "MediumPlus",
        [0x3000] = "High",
        [0x4000] = "System",
    };

    public static bool IsLow() => TryGetIntegrityRid(out var rid) && rid < 0x2000;

    public static string Describe()
    {
        if (!TryGetIntegrityRid(out var rid)) return "integrity=unavailable";
        var level = Levels.TryGetValue(rid & 0xFFFF, out var name) ? name : "?";
        return $"integrity=0x{rid:X4}({level}) appContainer={IsAppContainer()} restricted={IsRestricted()} session={CurrentSession()}";
    }

    private static bool TryGetIntegrityRid(out uint rid)
    {
        rid = 0;
        var process = Process.GetCurrentProcess();
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process.Id);
        if (handle == IntPtr.Zero) return false;
        try
        {
            if (!OpenProcessToken(handle, TOKEN_QUERY, out var token)) return false;
            try
            {
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out var size);
                if (size == 0) return false;
                var buffer = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, size, out _)) return false;
                    var sid = Marshal.ReadIntPtr(buffer);
                    var count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                    var value = Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
                    rid = (uint)value;
                    return true;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool IsAppContainer()
    {
        var process = Process.GetCurrentProcess();
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process.Id);
        if (handle == IntPtr.Zero) return false;
        try
        {
            if (!OpenProcessToken(handle, TOKEN_QUERY, out var token)) return false;
            try
            {
                var buffer = Marshal.AllocHGlobal(4);
                try
                {
                    return GetTokenInformation(token, TokenIsAppContainer, buffer, 4, out _) &&
                           Marshal.ReadInt32(buffer) != 0;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool IsRestricted()
    {
        var process = Process.GetCurrentProcess();
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process.Id);
        if (handle == IntPtr.Zero) return false;
        try
        {
            if (!OpenProcessToken(handle, TOKEN_QUERY, out var token)) return false;
            try
            {
                return IsTokenRestricted(token);
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string CurrentSession() => Process.GetCurrentProcess().SessionId.ToString();

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr info, uint length, out uint returned);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool IsTokenRestricted(IntPtr token);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);
}
