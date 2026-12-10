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

    private static (string Run, StartupEntry Good, StartupEntry NativeGood, Owner NativeOwner, StartupEntry NativeDisabled, StartupEntry UserChangedNative) StartupRegistryAdmissionFixturesPhase()
    {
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
        return (run, good, nativeGood, nativeOwner, nativeDisabled, userChangedNative);
    }

    private static bool StartupRegistryAdmissionAssertionsPhase(StartupEntry good, StartupEntry nativeGood, Owner nativeOwner, StartupEntry nativeDisabled, StartupEntry userChangedNative, string run)
    {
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
        return true;
    }
}

