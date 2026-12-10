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

    private static bool CanRestoreOwnedStartupPhase(Owner owner, StartupEntry? entry)
    {
        bool identityOk = RustNativeCore.TryThirdPartyValidateStartupRestoreIdentity(
            owner.Kind == "startup",
            owner.OriginalEnabled,
            entry.Enabled,
            entry.Hive == Microsoft.Win32.RegistryHive.CurrentUser,
            (int)entry.View,
            owner.StartupView,
            owner.StartupRunPath,
            entry.RunPath,
            owner.StartupName,
            entry.Name,
            owner.StartupCommand,
            entry.Command,
            owner.Id,
            entry.Id,
            out bool nativeValid)
            ? nativeValid
            : owner.Kind == "startup" && owner.OriginalEnabled &&
              entry is { Enabled: false, Hive: Microsoft.Win32.RegistryHive.CurrentUser } &&
              string.Equals(owner.StartupRunPath,
                  @"Software\Microsoft\Windows\CurrentVersion\Run",
                  StringComparison.OrdinalIgnoreCase) &&
              string.Equals(entry.RunPath, owner.StartupRunPath,
                  StringComparison.OrdinalIgnoreCase) &&
              string.Equals(entry.Name, owner.StartupName,
                  StringComparison.OrdinalIgnoreCase) &&
              string.Equals(entry.Command, owner.StartupCommand,
                  StringComparison.Ordinal) &&
              (int)entry.View == owner.StartupView &&
              string.Equals(owner.Id,
                  $"CurrentUser|{entry.View}|{entry.RunPath}|{entry.Name}",
                  StringComparison.OrdinalIgnoreCase) &&
              string.Equals(entry.Id,
                  $"CurrentUser|{entry.View}|{entry.RunPath}\\SpankyhoDisabled|{entry.Name}",
                  StringComparison.OrdinalIgnoreCase);
        return identityOk && StartupManagerService.IsAdmissibleRegistryStartupMove(entry);
    }
}
