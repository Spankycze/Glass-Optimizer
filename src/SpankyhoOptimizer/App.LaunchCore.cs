using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task LaunchCoreLegacyAsync()
    {
        // LaunchCoreAsync already captured environment + command line once. Keep the legacy
        // command dispatcher, but do not repeat startup diagnostics or allocate the args again.
        string[] cli = Environment.GetCommandLineArgs();

        // Isolated regression: pure registry decisions plus a disposable temp journal.
        // No live Windows registry writes, approval changes or NIC operations.
        if (await LaunchDispatchPhaseAsync(cli)) return;
        bool smokeMode = Array.Exists(cli, x => x.Contains("smoke", StringComparison.OrdinalIgnoreCase));
        var (windowHandled, _, windowActivatedMs) = await LaunchWindowPhase(cli, smokeMode);
        if (windowHandled) return;

        if (await DispatchUiAsync(cli, windowActivatedMs)) return;

        if (await TryApplyMtuVerifiedAsync(cli)) return;

        if (await DispatchPagesAsync(cli)) return;

        if (await TryRunSectionSoakAsync(cli)) return;

        if (await TryRunShortcutOverlaySmokeAsync(cli)) return;

        if (await TryRunPerfTraceSmokeAsync(cli)) return;

        if (await TryRunRemainingSmokeDispatchesAsync(cli)) return;


        string[] unhandledSwitches = cli.Skip(1)
            .Where(x => x.StartsWith("--", StringComparison.Ordinal) &&
                        !x.Equals("--safe-mode", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (unhandledSwitches.Length > 0)
        {
            LogService.Error("startup", "UNKNOWN_CLI_SWITCH rejected=" + string.Join(",", unhandledSwitches));
            Environment.Exit(64);
            return;
        }

        StartupDiagnostics.Complete(synchronousFlush: smokeMode);
        if (!smokeMode)
        {
            CrashLoopGuardService.CompleteStartup(AppVersion);
            LogService.Info("startup", "Startup background prefetch disabled; heavy modules load on demand.");
        }
    }


    private readonly record struct IconAlphaProbe(int Width, int Height, int BitCount, int NonTransparentPixels, int MaximumAlpha);


    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x0010;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct GdiIconInfo
    {
        public int fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct GdiBitmap
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public short bmPlanes;
        public short bmBitsPixel;
        public IntPtr bmBits;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ProbeBitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }


}
