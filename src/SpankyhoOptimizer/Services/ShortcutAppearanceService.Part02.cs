using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ShortcutAppearanceService
{
    internal static async Task<string> RunIsolatedPersistenceSmokeAsync()
    {
        string root = @"Software\SpankyhoOptimizer\ShortcutOverlaySmoke-" + Guid.NewGuid().ToString("N");
        string machinePath = root + @"\ShellIcons";
        string backupPath = root + @"\Backup";
        string tempDir = Path.Combine(Path.GetTempPath(), "SpankyhoShortcutOverlaySmoke-" + Guid.NewGuid().ToString("N"));
        string iconPath = Path.Combine(tempDir, "blank-shortcut.ico");
        string iconRegistryValue = iconPath + ",0";
        return await RunIsolatedPersistenceSmokeAsyncPhase(root, machinePath, backupPath, tempDir, iconPath, iconRegistryValue);
    }

    internal static string ReadRealOverlayFingerprintForSmoke()
    {
        using var machine = Registry.LocalMachine.OpenSubKey(ShellIconsPath);
        using var backup = Registry.CurrentUser.OpenSubKey(BackupPath);
        string Value(string name) => backup?.GetValue(name) is { } value
            ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "<null>"
            : "<missing>";
        string iconHash = "missing";
        try
        {
            if (File.Exists(NoArrowIconPath))
                iconHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(NoArrowIconPath)));
        }
        catch { iconHash = "unreadable"; }
        return string.Join('|',
            "machine29=" + (Convert.ToString(machine?.GetValue("29", null, RegistryValueOptions.DoNotExpandEnvironmentNames)) ?? "<missing>"),
            "saved=" + Value("Saved"),
            "had29=" + Value("Had29"),
            "original29=" + Value("Original29"),
            "format=" + Value("OverlayIconFormatVersion"),
            "needsCacheRefresh=" + Value("NeedsCacheRefresh"),
            "icon=" + iconHash);
    }

    internal static byte[] BuildTransparentIconForSmoke() => BuildTransparentIcon();

    public static async Task SetShortcutSuffixDisabledAsync(bool disabled, CancellationToken token = default)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(ExplorerPath, true))
            key.SetValue("link", disabled ? new byte[] { 0, 0, 0, 0 } : new byte[] { 0x1E, 0, 0, 0 }, RegistryValueKind.Binary);
        await WindowsActions.RestartExplorerAsync(token);
    }

    internal static bool ManagedOverlayConfiguredForSmoke()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ShellIconsPath);
        string value = Convert.ToString(key?.GetValue("29", null, RegistryValueOptions.DoNotExpandEnvironmentNames)) ?? string.Empty;
        return string.Equals(value, NoArrowIconPath, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, NoArrowIconRegistryValue, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool PrepareManagedOverlayForExplorerRestart()
    {
        if (!ManagedOverlayConfiguredForSmoke()) return false;
        EnsureTransparentIcon();
        return true;
    }

    private static void CleanupLegacyOverride()
    {
        using (var user = Registry.CurrentUser.OpenSubKey(UserShellIconsPath, true))
            user?.DeleteValue("29", false);

        string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SpankyhoOptimizer", "blank-shortcut.ico");
        try { if (File.Exists(old)) File.Delete(old); } catch { }
    }

    private static bool EnsureTransparentIcon() => EnsureTransparentIconAt(NoArrowIconPath);

    private static bool EnsureTransparentIconAt(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] expected = BuildTransparentIcon();
        if (File.Exists(path))
        {
            try
            {
                if (File.ReadAllBytes(path).SequenceEqual(expected)) return false;
            }
            catch { }
        }
        File.WriteAllBytes(path, expected);
        return true;
    }

    private static bool IsTransparentIconCurrent()
    {
        try
        {
            return File.Exists(NoArrowIconPath) &&
                   File.ReadAllBytes(NoArrowIconPath).SequenceEqual(BuildTransparentIcon());
        }
        catch { return false; }
    }

    private static byte[] BuildTransparentIcon()
    {
        // Shell overlays are requested at multiple sizes depending on DPI/view mode.
        // A single 32x32 frame can be cached by Explorer as an opaque black tile on some
        // Windows 11 builds. Ship a real multi-frame transparent ICO instead.
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        byte[][] frames = sizes.Select(BuildTransparentDibFrame).ToArray();

        const int iconHeaderBytes = 6;
        const int directoryEntryBytes = 16;
        int imageOffset = iconHeaderBytes + directoryEntryBytes * sizes.Length;
        int totalBytes = imageOffset + frames.Sum(x => x.Length);

        using var stream = new MemoryStream(totalBytes);
        using var writer = new BinaryWriter(stream);

        writer.Write((ushort)0); // reserved
        writer.Write((ushort)1); // icon
        writer.Write((ushort)sizes.Length);

        int offset = imageOffset;
        for (int i = 0; i < sizes.Length; i++)
        {
            int size = sizes[i];
            writer.Write((byte)(size == 256 ? 0 : size));
            writer.Write((byte)(size == 256 ? 0 : size));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(frames[i].Length);
            writer.Write(offset);
            offset += frames[i].Length;
        }

        foreach (byte[] frame in frames) writer.Write(frame);
        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] BuildTransparentDibFrame(int size)
    {
        const int bitmapHeaderBytes = 40;
        int xorBytes = checked(size * size * 4);
        int maskStride = ((size + 31) / 32) * 4;
        int maskBytes = checked(maskStride * size);

        using var stream = new MemoryStream(bitmapHeaderBytes + xorBytes + maskBytes);
        using var writer = new BinaryWriter(stream);
        writer.Write(bitmapHeaderBytes);
        writer.Write(size);
        writer.Write(size * 2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);
        writer.Write(xorBytes + maskBytes);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);

        // Do not emit a mathematically empty all-alpha-zero frame. Some Explorer/icon-cache
        // paths can persist that as a black fallback tile after a later shell restart.
        // Keep one practically invisible alpha=1 white pixel so the frame is a valid non-empty
        // 32-bit image, while the AND mask still keeps every other pixel transparent.
        var xor = new byte[xorBytes];
        xor[0] = 0xFF;
        xor[1] = 0xFF;
        xor[2] = 0xFF;
        xor[3] = 0x01;
        writer.Write(xor);

        var mask = Enumerable.Repeat((byte)0xFF, maskBytes).ToArray();
        if (mask.Length > 0) mask[0] = 0x7F;
        writer.Write(mask);
        writer.Flush();
        return stream.ToArray();
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    private static async Task RefreshShellAsync(CancellationToken token)
    {
        string ie4uinit = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "ie4uinit.exe");
        if (File.Exists(ie4uinit))
        {
            try { await ProcessRunner.RunAsync(ie4uinit, "-ClearIconCache", TimeSpan.FromSeconds(10), token); } catch { }
            try { await ProcessRunner.RunAsync(ie4uinit, "-show", TimeSpan.FromSeconds(10), token); } catch { }
        }
        if (!RustNativeCore.TryNotifyShellAssocChanged())
            SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
    }
}