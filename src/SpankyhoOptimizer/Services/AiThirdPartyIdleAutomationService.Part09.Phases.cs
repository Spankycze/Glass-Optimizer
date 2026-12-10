using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{

    private static bool StartupRegistryAdmissionClassifiedPhase()
    {
        static bool Classified(string? name, object? raw, bool expectedPresent,
            bool expectedToggle, string expectedCommand)
        {
            bool present = StartupManagerService.TryClassifyRegistryStartupSlot(
                name, raw, out string command, out bool canToggle);
            return present == expectedPresent && canToggle == expectedToggle &&
                command == expectedCommand;
        }
        if (!Classified("Spotify", @"C:\Apps\Spotify\Spotify.exe",
                true, true, @"C:\Apps\Spotify\Spotify.exe") ||
            !Classified("Spotify", "%APPDATA%\\Spotify.exe",
                true, true, "%APPDATA%\\Spotify.exe") ||
            !Classified("", @"C:\Apps\Spotify\Spotify.exe",
                false, false, @"C:\Apps\Spotify\Spotify.exe") ||
            !Classified("   ", @"C:\Apps\Spotify\Spotify.exe",
                false, false, @"C:\Apps\Spotify\Spotify.exe") ||
            !Classified("Spotify", null, false, false, "") ||
            !Classified("Spotify", "", true, false, "") ||
            !Classified("Spotify", "  ", true, false, "  ") ||
            !Classified("Spotify", 17, true, false, "17") ||
            !Classified("Spotify", new byte[] { 1 }, true, false,
                "System.Byte[]"))
            return false;
        return true;
    }

    private static (bool Pass, StartupEntry Good) StartupRegistryAdmissionNativePhase()
    {
        var (run, good, nativeGood, nativeOwner, nativeDisabled, userChangedNative) = StartupRegistryAdmissionFixturesPhase();
        if (!StartupRegistryAdmissionAssertionsPhase(good, nativeGood, nativeOwner, nativeDisabled, userChangedNative, run))
            return (false, good);
        return (true, good);
    }

    private static bool StartupRegistryAdmissionManagePhase(StartupEntry good)
    {
        return AiThirdPartyIdlePolicy.CanManageStartup("spotify", good) &&
            // Native inventories can contain partially unreadable entries.
            // They must never authorize auto-disable or throw during recovery.
            !AiThirdPartyIdlePolicy.CanManageStartup("spotify",
                good with { SourceKind = null! }) &&
            !AiThirdPartyIdlePolicy.CanManageStartup("spotify",
                good with { RunPath = null! }) &&
            !AiThirdPartyIdlePolicy.CanManageStartup("spotify",
                good with { Name = null! }) &&
            !AiThirdPartyIdlePolicy.CanManageStartup("spotify",
                good with { FilePath = null! }) &&
            !AiThirdPartyIdlePolicy.CanManageStartup("spotify",
                good with { CanToggle = false }) &&
            !AiThirdPartyIdlePolicy.CanManageStartup("spotify",
                good with { Name = "", CanToggle = false }) &&
            !AiThirdPartyIdlePolicy.CanManageStartup("spotify",
                good with { Command = "", CanToggle = false });
    }
}

