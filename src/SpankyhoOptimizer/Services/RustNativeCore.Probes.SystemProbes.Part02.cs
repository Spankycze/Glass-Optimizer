using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryReadCurrentProcessWorkingSet(out long bytes)
    {
        bytes = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_current_process_working_set(out bytes) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadPhysicalMemory(out ulong total, out ulong available)
    {
        total = 0;
        available = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_physical_memory(out total, out available) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadMemoryStatus(
        out ulong total, out ulong available, out uint loadPercent)
    {
        total = available = 0;
        loadPercent = 0;
        if (!IsAvailable) return false;
        try
        {
            return spanky_try_read_memory_status(out total, out available, out loadPercent) != 0 &&
                total > 0 && available <= total && loadPercent <= 100;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadNtfsTrimState(out bool enabled)
    {
        enabled = false;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_ntfs_trim_state(out int value) == 0 || (value != 0 && value != 1))
                return false;
            enabled = value == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// <summary>
    /// Reads the last-access update mode exactly as <c>fsutil behavior query
    /// disablelastaccess</c> prints it: the native side already drops bit 31, so a
    /// machine-managed store returns 0-3 instead of 2147483649. No verdict means the
    /// caller has to keep reading the tool.
    /// </summary>
    internal static bool TryReadLastAccessMode(out int mode)
    {
        mode = 0;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_last_access_mode(out int value) == 0 || value < 0 || value > 3)
                return false;
            mode = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadMemoryState(out int largeSystemCache, out int prioritySeparation,
        out bool? automaticPagefile, out ulong total, out ulong available)
    {
        largeSystemCache = prioritySeparation = 0;
        automaticPagefile = null;
        total = available = 0;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_memory_state(out largeSystemCache, out prioritySeparation,
                out int automatic, out int hasAutomatic, out total, out available) == 0 ||
                total == 0 || available > total || (hasAutomatic != 0 && automatic is not (0 or 1)))
                return false;
            if (hasAutomatic != 0) automaticPagefile = automatic != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadPagefileUsage(out string summary)
    {
        summary = string.Empty;
        if (!IsAvailable) return false;
        try
        {
            var buffer = new char[4096];
            // Jádro ořízne nejvýš na `capacity - 1`, takže původní test
            // `length >= buffer.Length` nemohl nastat nikdy a zkrácený výčet
            // tvářil se jako kompletní. Mez se tedy kontroluje u největší
            // možné délky: dosáhl-li odpověď na horní mez, nelze prokázat
            // úplnost a raději nic neříkáme.
            if (spanky_try_read_pagefile_usage(buffer, (uint)buffer.Length, out uint length) == 0 ||
                length >= buffer.Length - 1)
                return false;
            summary = new string(buffer, 0, (int)length);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadAutomaticManagedPagefile(out bool value)
    {
        value = false;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_automatic_managed_pagefile(out int raw) == 0 || raw is not (0 or 1))
                return false;
            value = raw != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadSystemPowerStatus(out byte batteryFlag)
    {
        batteryFlag = 255;
        if (!IsAvailable) return false;
        try { return spanky_try_read_system_power_status(out batteryFlag) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadSystemTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        idle = kernel = user = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_system_times(out idle, out kernel, out user) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadForegroundWindowIdentity(out nint window, out uint processId)
    {
        window = 0;
        processId = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_foreground_window_identity(out window, out processId) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadLastInputTick(out uint tick)
    {
        tick = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_last_input_tick(out tick) != 0 && tick != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
