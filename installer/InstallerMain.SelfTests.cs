using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Markup;
using System.Xml;
using Microsoft.Win32;

namespace SpankyhoOptimizer.ModernSetup;

internal static partial class Program
{
	// Every `--test-*` mode is a self-contained fixture; the first matching one answers.
	internal static int? TryRunSelfTest(string[] args)
	{
		if (TryRunReleaseBundleTest(args) is int releaseExit) return releaseExit;
		if (TryRunBackupSelfTest(args) is int backupExit) return backupExit;
		if (TryRunRecoverySelfTest(args) is int recoveryExit) return recoveryExit;
		if (TryRunTransactionSelfTest(args) is int transactionExit) return transactionExit;
		if (TryRunInstallerFixture(args) is int fixtureExit) return fixtureExit;
		return null;
	}

	internal static int? TryRunBackupSelfTest(string[] args)
	{
		if (args.Length > 0 && string.Equals(args[0], "--test-backup-retention-policy", StringComparison.OrdinalIgnoreCase))
		{
			string fixture = Path.Combine(Path.GetTempPath(), "SpankyBackupRetention-" + Guid.NewGuid().ToString("N"));
			try
			{
				return ShouldRetainCommittedBackup(true) && !ShouldRetainCommittedBackup(false) &&
				       VerifyBackupRetentionOnDisk(fixture) ? 0 : 24;
			}
			finally { if (Directory.Exists(fixture)) Directory.Delete(fixture, recursive: true); }
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-fan-backup-health", StringComparison.OrdinalIgnoreCase))
		{
			DateTime now = DateTime.UtcNow;
			int[] rpm = { 0, 1550, 1520, 0 };
			bool Check(string version, bool hid, DateTime stamp, int[] channels) =>
				IsFanHealthEligibleForBackupCleanup("15.4.1474", version, true, hid, stamp, now, now, channels);
			return Check("15.4.1474", true, now, rpm) &&
			       !Check("15.4.1473", true, now, rpm) &&
			       !Check("15.4.1474", false, now, rpm) &&
			       !Check("15.4.1474", true, now.AddSeconds(-30), rpm) &&
			       !Check("15.4.1474", true, now.AddSeconds(3), rpm) &&
			       !Check("15.4.1474", true, now, new[] { 0, 0, 0, 0 }) &&
			       !IsFanHealthEligibleForBackupCleanup("15.4.1474", "15.4.1474", true, true, now, now.AddSeconds(-31), now, rpm) &&
			       !IsFanHealthEligibleForBackupCleanup("15.4.1474", "15.4.1474", true, true, now, now, default, rpm) ? 0 : 27;
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-backup-prune-selection", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyBackupPrune-" + Guid.NewGuid().ToString("N"));
			try
			{
				Directory.CreateDirectory(sandbox);
				string target = Path.Combine(sandbox, "installed");
				for (int index = 0; index < 3; index++)
				{
					string backup = BackupDirectoryForTarget(target, "test" + index);
					Directory.CreateDirectory(backup);
					File.WriteAllText(Path.Combine(backup, "SpankyhoOptimizer.exe"), "old" + index);
					Directory.SetLastWriteTimeUtc(backup, DateTime.UtcNow.AddHours(index - 4));
				}
				return GetPrunableBackups(target, false).Length == 0 &&
				       GetPrunableBackups(target, true).Length == 2 &&
				       GetPrunableBackups(target, true, 3).Length == 0 &&
				       GetPrunableBackups(target, true, 0).Length == 0 ? 0 : 26;
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-backup-sha256", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyHashGate-" + Guid.NewGuid().ToString("N"));
			try
			{
				Directory.CreateDirectory(sandbox);
				string sample = Path.Combine(sandbox, "sample.exe");
				File.WriteAllText(sample, "original");
				string trusted = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(sample)));
				bool valid = MatchesTrustedBackupHash(sample, trusted);
				File.AppendAllText(sample, "tampered");
				return valid && !MatchesTrustedBackupHash(sample, trusted) &&
				       !MatchesTrustedBackupHash(sample, "invalid") &&
				       !MatchesTrustedBackupHash(sample, "") &&
				       !MatchesTrustedBackupHash(sample, new string('Z', 64)) ? 0 : 38;
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-displaced-inventory", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyDisplacedInventory-" + Guid.NewGuid().ToString("N"));
			try
			{
				Directory.CreateDirectory(sandbox);
				string target = Path.Combine(sandbox, "installed");
				Directory.CreateDirectory(target + ".recovery-displaced-first");
				Directory.CreateDirectory(target + ".recovery-displaced-second");
				Directory.CreateDirectory(Path.Combine(sandbox, "unrelated.recovery-displaced-first"));
				string[] found = GetDisplacedInstallations(target);
				return found.Length == 2 && found.All(Directory.Exists) && Directory.Exists(target + ".recovery-displaced-first") ? 0 : 37;
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		return null;
	}
}
