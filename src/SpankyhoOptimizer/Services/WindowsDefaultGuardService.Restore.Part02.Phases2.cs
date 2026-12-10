using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsDefaultGuardService
{

    internal static bool RestoreLegacyRamSizedSvcHostOverridePhase(int expectedValueKb, CancellationToken token, string groupId, string valueName, string keyPath)
    {
        lock (Sync)
        {
            token.ThrowIfCancellationRequested();
            // Hold the same cross-process consent lease as the UI until the
            // explicit Fixer's journaled registry write and readback complete.
            // A different process cannot revoke approval between check/write.
            using var consentLease = AcquireApprovalFileLock(ConsentFile + ".lock", token);
            token.ThrowIfCancellationRequested();
            if (!ReadApprovals().Contains(groupId)) return false;
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hive.OpenSubKey(keyPath, writable: true);
            if (key == null || key.GetValue(valueName, null) is not int existing ||
                existing != expectedValueKb || key.GetValueKind(valueName) != RegistryValueKind.DWord)
                return false;
            var backup = new BackupRecord(DateTime.UtcNow, groupId,
                RegistryHive.LocalMachine.ToString(), keyPath, valueName,
                RegistryValueKind.DWord.ToString(),
                existing.ToString(CultureInfo.InvariantCulture), "Remove RAM-sized override");
            SaveRollback(backup, token);
            token.ThrowIfCancellationRequested();
            key.DeleteValue(valueName, throwOnMissingValue: false);
            if (key.GetValue(valueName, null) != null)
                throw new IOException("RAM-sized svchost override remains after restore.");
            SaveCompletedReceipt(backup);
            // Fixer is an explicit action, not an automatic Guard restore.
            RecordSuccessfulRepair(groupId + "/" + valueName, DateTime.UtcNow, automatic: false);
            LogService.Info("default-guard", "RESTORED legacy RAM-sized svchost threshold with rollback journal");
            return true;
        }
    }
}
