using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint ServiceAndCursorAbi = 0x000D8500;
    private const uint LaunchAndContextAbi = 0x000D8600;
    private const uint ShellAndDesktopAbi = 0x000D8700;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_change_service_start_type(
        [MarshalAs(UnmanagedType.LPWStr)] string name,
        uint startType,
        out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_get_system_dpi();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_validate_cursor_file(
        [MarshalAs(UnmanagedType.LPWStr)] string path,
        out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_apply_system_cursor(
        [MarshalAs(UnmanagedType.LPWStr)] string path,
        uint ocr,
        int size,
        byte animated,
        out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_reload_system_cursors();

    public static bool TryChangeServiceStartType(string name, uint startType, out bool succeeded, out int error)
    {
        succeeded = false;
        error = 0;
        if (string.IsNullOrWhiteSpace(name) || !IsAvailable || Version < ServiceAndCursorAbi)
            return false;
        try
        {
            int rc = spanky_change_service_start_type(name, startType, out error);
            if (rc < 0) return false;
            succeeded = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryGetSystemDpi(out int dpi)
    {
        dpi = 96;
        if (!IsAvailable || Version < ServiceAndCursorAbi) return false;
        try
        {
            uint raw = spanky_get_system_dpi();
            if (raw == 0 || raw > int.MaxValue) return false;
            dpi = (int)raw;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryValidateCursorFile(string path, out bool valid, out int error)
    {
        valid = false;
        error = 0;
        if (string.IsNullOrWhiteSpace(path) || !IsAvailable || Version < ServiceAndCursorAbi)
            return false;
        try
        {
            int rc = spanky_validate_cursor_file(path, out error);
            if (rc < 0) return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryApplySystemCursor(string path, uint ocr, int size, bool animated, out bool applied, out int error)
    {
        applied = false;
        error = 0;
        if (string.IsNullOrWhiteSpace(path) || ocr == 0 || size <= 0 || !IsAvailable || Version < ServiceAndCursorAbi)
            return false;
        try
        {
            int rc = spanky_apply_system_cursor(path, ocr, size, (byte)(animated ? 1 : 0), out error);
            if (rc < 0) return false;
            applied = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryReloadSystemCursors(out bool reloaded)
    {
        reloaded = false;
        if (!IsAvailable || Version < ServiceAndCursorAbi) return false;
        try
        {
            reloaded = spanky_reload_system_cursors() == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_launch_unelevated_cmd(
        [MarshalAs(UnmanagedType.LPWStr)] string application,
        [MarshalAs(UnmanagedType.LPWStr)] string commandLine,
        [MarshalAs(UnmanagedType.LPWStr)] string? workingDirectory,
        out nint processHandle,
        out uint processId,
        out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_clipboard_set_unicode(
        [MarshalAs(UnmanagedType.LPWStr)] string text,
        uint units,
        out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_create_unique_empty_file_utf8(
        [MarshalAs(UnmanagedType.LPWStr)] string directory,
        [Out] byte[]? buffer,
        nuint capacity,
        out int error);

    public static bool TryLaunchUnelevatedCmd(
        string application,
        string commandLine,
        string? workingDirectory,
        out nint processHandle,
        out uint processId,
        out int error)
    {
        processHandle = IntPtr.Zero;
        processId = 0;
        error = 0;
        if (string.IsNullOrWhiteSpace(application) || string.IsNullOrWhiteSpace(commandLine) ||
            !IsAvailable || Version < LaunchAndContextAbi)
            return false;
        try
        {
            int rc = spanky_launch_unelevated_cmd(
                application, commandLine, workingDirectory,
                out processHandle, out processId, out error);
            if (rc < 0) return false;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryClipboardSetUnicode(string text, out bool copied, out int error)
    {
        copied = false;
        error = 0;
        if (text is null || !IsAvailable || Version < LaunchAndContextAbi) return false;
        try
        {
            int rc = spanky_clipboard_set_unicode(text, (uint)text.Length, out error);
            if (rc < 0) return false;
            copied = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryCreateUniqueEmptyFile(string directory, out string createdPath, out int error)
    {
        createdPath = string.Empty;
        error = 0;
        if (string.IsNullOrWhiteSpace(directory) || !IsAvailable || Version < LaunchAndContextAbi)
            return false;
        try
        {
            byte[] buffer = new byte[2048];
            nint written = spanky_create_unique_empty_file_utf8(directory, buffer, (nuint)buffer.Length, out error);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 1024 * 1024) return false;
                buffer = new byte[(int)required];
                written = spanky_create_unique_empty_file_utf8(directory, buffer, (nuint)buffer.Length, out error);
            }
            if (written < 0) return error != 0;
            createdPath = Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_reload_system_cursors_flags(uint flags, out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_set_desktop_wallpaper(
        [MarshalAs(UnmanagedType.LPWStr)] string path,
        out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_notify_shell_assoc_changed();

    public static bool TryReloadSystemCursorsWithFlags(uint flags, out bool reloaded, out int error)
    {
        reloaded = false;
        error = 0;
        if (!IsAvailable || Version < ShellAndDesktopAbi) return false;
        try
        {
            int rc = spanky_reload_system_cursors_flags(flags, out error);
            if (rc < 0) return false;
            reloaded = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TrySetDesktopWallpaper(string path, out bool applied, out int error)
    {
        applied = false;
        error = 0;
        if (path is null || !IsAvailable || Version < ShellAndDesktopAbi) return false;
        try
        {
            int rc = spanky_set_desktop_wallpaper(path, out error);
            if (rc < 0) return false;
            applied = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryNotifyShellAssocChanged()
    {
        if (!IsAvailable || Version < ShellAndDesktopAbi) return false;
        try
        {
            return spanky_notify_shell_assoc_changed() == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
