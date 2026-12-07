using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const uint RegBatchRestoreAbi = 0x000D8B00;
    private static int _regBatchRestoreAbi = -1;

    private static bool RegBatchRestoreAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_regBatchRestoreAbi < 0)
                _regBatchRestoreAbi = Version >= RegBatchRestoreAbi ? 1 : 0;
            return _regBatchRestoreAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_reg_batch_read_dword(
        int hive,
        [MarshalAs(UnmanagedType.LPWStr)] string subkey,
        [MarshalAs(UnmanagedType.LPWStr)] string? valueName,
        out long outValue);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_reg_batch_read_dword_handle(
        nint hkey,
        [MarshalAs(UnmanagedType.LPWStr)] string? valueName,
        out long outValue);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_reg_batch_read_string(
        int hive,
        [MarshalAs(UnmanagedType.LPWStr)] string subkey,
        [MarshalAs(UnmanagedType.LPWStr)] string? valueName,
        [Out] ushort[]? outBuf,
        uint capUnits,
        out uint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_reg_batch_plan_missing_value_restore(
        sbyte originalKeyExisted,
        byte currentKeyExisted,
        byte targetValueExisted,
        int currentValueCount,
        byte hasSubkeys,
        sbyte valueMatchesExpected);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_reg_batch_matches_expected_dword(
        int regKind,
        byte hasCurrentInt,
        int currentInt,
        byte hasExpected,
        int expected);

    private static bool TryMapBatchHive(RegistryHive hive, out int nativeHive)
    {
        switch (hive)
        {
            case RegistryHive.ClassesRoot: nativeHive = 0; return true;
            case RegistryHive.CurrentUser: nativeHive = 1; return true;
            case RegistryHive.LocalMachine: nativeHive = 2; return true;
            case RegistryHive.Users: nativeHive = 3; return true;
            case RegistryHive.PerformanceData: nativeHive = 4; return true;
            case RegistryHive.CurrentConfig: nativeHive = 5; return true;
            default: nativeHive = -1; return false;
        }
    }

    internal static bool TryRegBatchReadDword(
        RegistryHive hive,
        string subkey,
        string valueName,
        out bool found,
        out long value)
    {
        found = false;
        value = 0;
        if (!RegBatchRestoreAvailable || string.IsNullOrEmpty(subkey) || !TryMapBatchHive(hive, out int nativeHive))
            return false;
        try
        {
            int rc = spanky_reg_batch_read_dword(nativeHive, subkey, valueName, out long read);
            if (rc == 1)
            {
                found = true;
                value = read;
                return true;
            }
            if (rc == 0)
                return true;
            return false;
        }
        catch (EntryPointNotFoundException) { _regBatchRestoreAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryRegBatchReadDwordHandle(
        nint hkey,
        string valueName,
        out bool found,
        out long value)
    {
        found = false;
        value = 0;
        if (!RegBatchRestoreAvailable || hkey == 0)
            return false;
        try
        {
            int rc = spanky_reg_batch_read_dword_handle(hkey, valueName, out long read);
            if (rc == 1)
            {
                found = true;
                value = read;
                return true;
            }
            if (rc == 0)
                return true;
            return false;
        }
        catch (EntryPointNotFoundException) { _regBatchRestoreAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryRegBatchReadString(
        RegistryHive hive,
        string subkey,
        string valueName,
        out bool found,
        out string? value)
    {
        found = false;
        value = null;
        if (!RegBatchRestoreAvailable || string.IsNullOrEmpty(subkey) || !TryMapBatchHive(hive, out int nativeHive))
            return false;
        try
        {
            var buf = new ushort[256];
            int rc = spanky_reg_batch_read_string(nativeHive, subkey, valueName, buf, (uint)buf.Length, out uint len);
            if (rc == 2 && len > 0 && len <= 1_048_576)
            {
                buf = new ushort[len];
                rc = spanky_reg_batch_read_string(nativeHive, subkey, valueName, buf, (uint)buf.Length, out len);
            }
            if (rc == 1 && len <= (uint)buf.Length)
            {
                found = true;
                value = len == 0
                    ? string.Empty
                    : new string(MemoryMarshal.Cast<ushort, char>(buf.AsSpan(0, (int)len)));
                return true;
            }
            if (rc == 0)
                return true;
            return false;
        }
        catch (EntryPointNotFoundException) { _regBatchRestoreAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanMissingValueRestore(
        bool? originalKeyExisted,
        bool currentKeyExisted,
        bool targetValueExisted,
        int currentValueCount,
        bool hasSubkeys,
        bool? valueMatchesExpected,
        out RegistryBackupStore.MissingValueRestoreAction action)
    {
        action = RegistryBackupStore.MissingValueRestoreAction.Refuse;
        if (!RegBatchRestoreAvailable)
            return false;
        try
        {
            sbyte orig = originalKeyExisted.HasValue ? (sbyte)(originalKeyExisted.Value ? 1 : 0) : (sbyte)-1;
            sbyte match = valueMatchesExpected.HasValue ? (sbyte)(valueMatchesExpected.Value ? 1 : 0) : (sbyte)-1;
            int rc = spanky_reg_batch_plan_missing_value_restore(
                orig,
                (byte)(currentKeyExisted ? 1 : 0),
                (byte)(targetValueExisted ? 1 : 0),
                currentValueCount,
                (byte)(hasSubkeys ? 1 : 0),
                match);
            if (rc is < 0 or > 3)
                return false;
            action = (RegistryBackupStore.MissingValueRestoreAction)rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _regBatchRestoreAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryMatchesExpectedAppliedDword(
        RegistryValueKind kind,
        object? current,
        int? expectedAppliedDword,
        out bool? matches)
    {
        matches = null;
        if (!RegBatchRestoreAvailable)
            return false;
        try
        {
            bool hasCurrentInt = current is int;
            int currentInt = current is int actual ? actual : 0;
            int rc = spanky_reg_batch_matches_expected_dword(
                (int)kind,
                (byte)(hasCurrentInt ? 1 : 0),
                currentInt,
                (byte)(expectedAppliedDword.HasValue ? 1 : 0),
                expectedAppliedDword ?? 0);
            if (rc == -1)
            {
                matches = null;
                return true;
            }
            if (rc is 0 or 1)
            {
                matches = rc == 1;
                return true;
            }
            return false;
        }
        catch (EntryPointNotFoundException) { _regBatchRestoreAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
