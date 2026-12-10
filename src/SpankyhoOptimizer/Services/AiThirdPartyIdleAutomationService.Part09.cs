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
    // v16.181: Do not treat the unnamed Run key (Default) value as an
    // autorun entry. Malformed/nonstring/blank named values may be displayed,
    // but native toggles and AI auto-mutation are not permitted.
    // Everything here is an in-memory synthetic fixture.
    internal static bool RunStartupRegistryAdmission181Smoke()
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

        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var good = new StartupEntry($"CurrentUser|Default|{run}|Spotify", "Spotify",
            @"C:\Apps\Spotify\Spotify.exe",
            Microsoft.Win32.RegistryHive.CurrentUser, run, true,
            "Spotify", @"C:\Apps\Spotify\Spotify.exe",
            View: Microsoft.Win32.RegistryView.Default);
        var nativeGood = good with
        {
            View = Microsoft.Win32.RegistryView.Registry64,
            Id = $"CurrentUser|Registry64|{run}|Spotify"
        };
        // If the first recognized row is unsupported, choose the second
        // admissible HKCU registry view rather than ending the opportunity.
        var nativeOwner = new Owner("startup", nativeGood.Id, "spotify",
            new DateTime(2026, 10, 26, 17, 0, 0, DateTimeKind.Utc),
            true, false, nativeGood.Name, nativeGood.Command,
            nativeGood.RunPath, (int)nativeGood.View);
        var nativeDisabled = nativeGood with
        {
            Enabled = false,
            Id = $"CurrentUser|Registry64|{run}\\SpankyhoDisabled|Spotify"
        };
        var userChangedNative = nativeGood with
            { Command = nativeGood.Command + " --manual" };
        if (CanCommitOwnedStartup(nativeGood with
                { Hive = Microsoft.Win32.RegistryHive.LocalMachine,
                    Id = $"LocalMachine|Registry64|{run}|Spotify" }) ||
            CanCommitOwnedStartup(nativeGood with
                { RunPath = run + "Once",
                    Id = $"CurrentUser|Registry64|{run}Once|Spotify" }) ||
            CanRestoreOwnedStartup(nativeOwner with
                { StartupCommand = nativeOwner.StartupCommand + " --external" },
                nativeDisabled) ||
            CanRestoreOwnedStartup(nativeOwner with { Id = "foreign|owner" },
                nativeDisabled) ||
            CanRestoreOwnedStartup(nativeOwner,
                nativeDisabled with { Command = nativeDisabled.Command + " --external" }) ||
            CanRestoreOwnedStartup(nativeOwner,
                nativeDisabled with { Name = "Other",
                    Id = $"CurrentUser|Registry64|{run}\\SpankyhoDisabled|Other" }) ||
            !CanCommitOwnedStartup(nativeGood) ||
            !IsStartupDisableConfirmed(nativeOwner, nativeGood,
                new[] { nativeDisabled }, requireNativeAdmission: true) ||
            IsStartupDisableConfirmed(nativeOwner, nativeGood,
                new[] { nativeDisabled with { Id = nativeGood.Id } },
                requireNativeAdmission: true) ||
            IsStartupDisableConfirmed(nativeOwner, nativeGood,
                new[] { nativeDisabled, nativeGood }, requireNativeAdmission: true) ||
            !IsStartupRestoreConfirmed(nativeOwner,
                new[] { nativeGood }, requireNativeAdmission: true) ||
            IsStartupRestoreConfirmed(nativeOwner,
                new[] { nativeGood with { Id = "foreign|id" } },
                requireNativeAdmission: true) ||
            !IsExternallyResolvedStartupWithoutDisabledSlot(nativeOwner,
                new[] { userChangedNative }, requireNativeAdmission: true) ||
            IsExternallyResolvedStartupWithoutDisabledSlot(nativeOwner,
                new[] { userChangedNative with { Id = "foreign|id" } },
                requireNativeAdmission: true) ||
            IsExternallyResolvedStartupWithoutDisabledSlot(nativeOwner,
                new[] { userChangedNative, nativeDisabled },
                requireNativeAdmission: true) ||
            !CanRestoreOwnedStartup(nativeOwner, nativeDisabled) ||
            !ReferenceEquals(nativeDisabled, FindAdmissibleOwnedRestore(
                nativeOwner, new[] { nativeDisabled }, requireNativeAdmission: true)) ||
            CanRestoreOwnedStartup(nativeOwner, nativeDisabled with { Id = nativeGood.Id }) ||
            CanRestoreOwnedStartup(nativeOwner, nativeDisabled with { Id = null! }) ||
            CanRestoreOwnedStartup(nativeOwner, nativeDisabled with { View = Microsoft.Win32.RegistryView.Default }) ||
            CanRestoreOwnedStartup(nativeOwner, nativeDisabled with { Command = " " }) ||
            CanRestoreOwnedStartup(nativeOwner, nativeDisabled with { Enabled = true }) ||
            FindAdmissibleOwnedRestore(nativeOwner,
                new[] { nativeDisabled with { Id = nativeGood.Id } },
                requireNativeAdmission: true) is not null ||
            !HasCurrentAdmissibleStartup("spotify", nativeOwner,
                new[] { nativeGood }, requireNativeAdmission: true) ||
            HasCurrentAdmissibleStartup("spotify", nativeOwner,
                new[] { nativeGood with { Id = "foreign|id" } },
                requireNativeAdmission: true) ||
            HasCurrentAdmissibleStartup("spotify", nativeOwner,
                new[] { nativeGood with { Id = "" } },
                requireNativeAdmission: true) ||
            HasCurrentAdmissibleStartup("spotify", nativeOwner,
                new[] { nativeGood with { Command = " " } },
                requireNativeAdmission: true) ||
            !ReferenceEquals(nativeGood,
                FindAdmissibleStartup("spotify", new[] { good, nativeGood },
                    requireNativeAdmission: true)) ||
            FindAdmissibleStartup("spotify", new[] { good },
                requireNativeAdmission: true) != null ||
            FindAdmissibleStartup("spotify", new[] { nativeGood with
                { Command = " " }, nativeGood },
                requireNativeAdmission: true) != nativeGood)
            return false;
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
