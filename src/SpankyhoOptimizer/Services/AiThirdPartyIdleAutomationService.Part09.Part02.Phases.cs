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

    internal static bool RunStartupRegistryRace180SmokePhase(string emptyCommand, string replacementCommand, string whitespaceCommand, DateTime at, string run, string originalCommand)
    {
        var owner = new Owner("startup", "fixture", "spotify", at,
            true, false, "Spotify", originalCommand, run, 0);
        var enabled = new StartupEntry("fixture", "Spotify", originalCommand,
            Microsoft.Win32.RegistryHive.CurrentUser, run, true, "Spotify",
            @"C:\Apps\Spotify\Spotify.exe",
            View: Microsoft.Win32.RegistryView.Default);
        var blank = enabled with { Command = emptyCommand };
        var spaces = enabled with { Command = whitespaceCommand };
        var replacement = enabled with { Command = replacementCommand };
        var disabled = enabled with { Enabled = false };
        return !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   Array.Empty<StartupEntry>()) &&
               !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { blank }) &&
               !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { spaces }) &&
               !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { enabled }) &&
               !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { replacement, disabled }) &&
               IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { replacement }) &&
               IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { blank, replacement });
    }
}
