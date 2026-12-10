using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{
    // Pure identity-contract tests; fake definitions and records only.
    // No Windows registry, file, or system setting is read or changed.
    internal static Task RunBackupTargetIdentitySmokeAsync()
    {
        var (id, path, saved) = BackupIdentityPhaseA();
        BackupIdentityPhaseB(id, path, saved);
        BackupIdentityPhaseC(id, path, saved);
        return Task.CompletedTask;
    }
}
