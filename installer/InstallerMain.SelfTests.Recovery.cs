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
	internal static int? TryRunRecoverySelfTest(string[] args)
	{
		if (args.Length > 0 && string.Equals(args[0], "--test-recovery-crash-invalid", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyRecoveryInvalidCrash-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(sandbox, "installed");
				string displaced = target + ".recovery-displaced-invalid";
				Directory.CreateDirectory(displaced);
				File.WriteAllText(Path.Combine(displaced, "SpankyhoOptimizer.exe"), "invalid");
				RecoverInterruptedInstall(target);
				return !Directory.Exists(target) && File.Exists(Path.Combine(displaced, "SpankyhoOptimizer.exe")) ? 0 : 36;
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		if (args.Length > 1 && string.Equals(args[0], "--test-recovery-crash-displaced", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyRecoveryCrash-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(sandbox, "installed");
				string displaced = target + ".recovery-displaced-test";
				Directory.CreateDirectory(displaced);
				File.Copy(args[1], Path.Combine(displaced, "SpankyhoOptimizer.exe"));
				RecoverInterruptedInstall(target);
				return File.Exists(Path.Combine(target, "SpankyhoOptimizer.exe")) && !Directory.Exists(displaced) ? 0 : 35;
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		if (args.Length > 1 && string.Equals(args[0], "--test-recovery-priority-real", StringComparison.OrdinalIgnoreCase))
		{
			string root = Path.Combine(Path.GetTempPath(), "SpankyRecoveryPriority-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(root, "installed");
				string valid = target + ".recovery-displaced-valid";
				string corrupt = target + ".recovery-displaced-corrupt";
				Directory.CreateDirectory(valid); Directory.CreateDirectory(corrupt);
				File.Copy(args[1], Path.Combine(valid, "SpankyhoOptimizer.exe"));
				File.WriteAllText(Path.Combine(valid, "valid.marker"), "preserved");
				File.WriteAllText(Path.Combine(corrupt, "SpankyhoOptimizer.exe"), "corrupt");
				Directory.SetLastWriteTimeUtc(valid, DateTime.UtcNow.AddMinutes(-10));
				Directory.SetLastWriteTimeUtc(corrupt, DateTime.UtcNow);
				RecoverInterruptedInstall(target);
				return File.Exists(Path.Combine(target, "valid.marker")) && Directory.Exists(corrupt) &&
				       !Directory.Exists(valid) ? 0 : 47;
			}
			finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
		}
		if (args.Length > 1 && string.Equals(args[0], "--test-recovery-valid-target", StringComparison.OrdinalIgnoreCase))
		{
			string root = Path.Combine(Path.GetTempPath(), "SpankyRecoveryStable-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(root, "installed");
				string backup = Path.Combine(root, ".SpankyhoOptimizer-backup-older");
				Directory.CreateDirectory(target); Directory.CreateDirectory(backup);
				File.Copy(args[1], Path.Combine(target, "SpankyhoOptimizer.exe"));
				File.Copy(args[1], Path.Combine(backup, "SpankyhoOptimizer.exe"));
				File.WriteAllText(Path.Combine(target, "current.marker"), "current");
				RecoverInterruptedInstall(target);
				return File.Exists(Path.Combine(target, "current.marker")) && Directory.Exists(backup) ? 0 : 48;
			}
			finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-recovery-staging-isolation", StringComparison.OrdinalIgnoreCase))
		{
			string root = Path.Combine(Path.GetTempPath(), "SpankyStagingIsolation-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(root, "installed");
				string unrelated = Path.Combine(root, ".SpankyhoOptimizer-staging-other-installer");
				Directory.CreateDirectory(unrelated);
				File.WriteAllText(Path.Combine(unrelated, "owned.marker"), "untouched");
				RecoverInterruptedInstall(target);
				return File.Exists(Path.Combine(unrelated, "owned.marker")) ? 0 : 41;
			}
			finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-recovery-double-failure", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyDoubleFailure-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(sandbox, "installed"), backup = Path.Combine(sandbox, "backup");
				Directory.CreateDirectory(target); Directory.CreateDirectory(backup);
				File.WriteAllText(Path.Combine(target, "old.marker"), "old");
				int calls = 0;
				try { RestoreBackupWithRollback(target, backup, (src, dst) => {
					if (++calls > 1) throw new IOException("simulated inaccessible destination");
					Directory.Move(src, dst);
				}); return 39; }
				catch (AggregateException ex)
				{
					return ex.InnerExceptions.Count == 2 && calls == 3 && !Directory.Exists(target) &&
					       Directory.Exists(backup) && GetDisplacedInstallations(target).Any(dir => File.Exists(Path.Combine(dir, "old.marker"))) ? 0 : 40;
				}
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-recovery-move-failure", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyRecoveryFailure-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(sandbox, "installed");
				string backup = Path.Combine(sandbox, "backup");
				Directory.CreateDirectory(target);
				Directory.CreateDirectory(backup);
				File.WriteAllText(Path.Combine(target, "old.marker"), "old");
				File.WriteAllText(Path.Combine(backup, "backup.marker"), "backup");
				int moves = 0;
				try { RestoreBackupWithRollback(target, backup, (from, to) => {
					if (++moves == 2) throw new IOException("simulated backup move failure");
					Directory.Move(from, to);
				}); return 33; }
				catch (IOException)
				{
					return moves == 3 && File.Exists(Path.Combine(target, "old.marker")) &&
					       File.Exists(Path.Combine(backup, "backup.marker")) ? 0 : 34;
				}
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-recovery-no-valid-backup", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyRecoveryNoValid-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(sandbox, "installed");
				string invalidBackup = Path.Combine(sandbox, ".SpankyhoOptimizer-backup-corrupt");
				Directory.CreateDirectory(target);
				Directory.CreateDirectory(invalidBackup);
				File.WriteAllText(Path.Combine(target, "SpankyhoOptimizer.exe"), "corrupt-current");
				File.WriteAllText(Path.Combine(invalidBackup, "SpankyhoOptimizer.exe"), "corrupt-backup");
				RecoverInterruptedInstall(target);
				return File.ReadAllText(Path.Combine(target, "SpankyhoOptimizer.exe")) == "corrupt-current" &&
				       File.Exists(Path.Combine(invalidBackup, "SpankyhoOptimizer.exe")) ? 0 : 32;
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		if (args.Length > 1 && string.Equals(args[0], "--test-recovery-real-version", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyRecoveryReal-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(sandbox, "installed");
				string backup = BackupDirectoryForTarget(target, "previous");
				Directory.CreateDirectory(backup);
				File.Copy(args[1], Path.Combine(backup, "SpankyhoOptimizer.exe"));
				Directory.CreateDirectory(target);
				File.WriteAllText(Path.Combine(target, "SpankyhoOptimizer.exe"), "corrupt current");
				RecoverInterruptedInstall(target);
				return IsSupportedRecoveryVersion(Path.Combine(target, "SpankyhoOptimizer.exe"),
				           typeof(PayloadArchive).Assembly.GetName().Version) && !Directory.Exists(backup) ? 0 : 31;
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		if (args.Length > 1 && string.Equals(args[0], "--test-recovery-version", StringComparison.OrdinalIgnoreCase))
		{
			string executable = args[1];
			return IsSupportedRecoveryVersion(executable, new System.Version(15, 4, 1474)) &&
			       !IsSupportedRecoveryVersion(executable, new System.Version(15, 4, 1472)) &&
			       !IsSupportedRecoveryVersion(executable, new System.Version(16, 0, 0)) ? 0 : 29;
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-recovery-valid-backup", StringComparison.OrdinalIgnoreCase))
		{
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyValidBackup-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(sandbox, "installed");
				string good = BackupDirectoryForTarget(target, "good");
				string bad = BackupDirectoryForTarget(target, "bad");
				Directory.CreateDirectory(good);
				Directory.CreateDirectory(bad);
				File.WriteAllText(Path.Combine(bad, "SpankyhoOptimizer.exe"), "corrupt header");
				WriteTestExecutableHeader(Path.Combine(good, "SpankyhoOptimizer.exe"));
				Directory.SetLastWriteTimeUtc(good, DateTime.UtcNow.AddMinutes(-10));
				Directory.SetLastWriteTimeUtc(bad, DateTime.UtcNow);
				RecoverInterruptedInstall(target, allowSyntheticTestExecutables: true);
				return HasValidExecutableHeader(Path.Combine(target, "SpankyhoOptimizer.exe")) && Directory.Exists(bad) ? 0 : 28;
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-recovery-retain", StringComparison.OrdinalIgnoreCase))
		{
			string testRoot = Path.Combine(Path.GetTempPath(), "SpankyRecoveryRetention-" + Guid.NewGuid().ToString("N"));
			try
			{
				string installed = Path.Combine(testRoot, "installed");
				string backup = Path.Combine(testRoot, ".SpankyhoOptimizer-backup-fixture");
				Directory.CreateDirectory(installed);
				Directory.CreateDirectory(backup);
				File.WriteAllText(Path.Combine(installed, "SpankyhoOptimizer.exe"), "current");
				File.WriteAllText(Path.Combine(backup, "SpankyhoOptimizer.exe"), "previous");
				RecoverInterruptedInstall(installed);
				return File.Exists(Path.Combine(backup, "SpankyhoOptimizer.exe")) &&
				       File.Exists(Path.Combine(installed, "SpankyhoOptimizer.exe")) ? 0 : 25;
			}
			finally { if (Directory.Exists(testRoot)) Directory.Delete(testRoot, recursive: true); }
		}
		if (args.Length > 1 && string.Equals(args[0], "--test-recovery", StringComparison.OrdinalIgnoreCase))
		{
			string fullPath2 = Path.GetFullPath(args[1]);
			string? path2 = Path.GetDirectoryName(fullPath2) ?? string.Empty;
			string text = Path.Combine(path2, ".SpankyhoOptimizer-staging-smoke");
			string text2 = BackupDirectoryForTarget(fullPath2, "smoke");
			// Do not create even a marker in a fresh target when a neighbouring
			// installer owns either synthetic staging/backup directory.
			if (Directory.Exists(text) || Directory.Exists(text2) ||
				File.Exists(text) || File.Exists(text2)) return 32;
			Directory.CreateDirectory(fullPath2);
			File.WriteAllText(Path.Combine(fullPath2, "broken.marker"), "broken");
			Directory.CreateDirectory(text);
			Directory.CreateDirectory(text2);
			File.WriteAllText(Path.Combine(text, "stale.tmp"), "stale");
			WriteTestExecutableHeader(Path.Combine(text2, "SpankyhoOptimizer.exe"));
			File.WriteAllText(Path.Combine(text2, "backup.marker"), "ok");
			RecoverInterruptedInstall(fullPath2, allowSyntheticTestExecutables: true);
			Directory.Delete(text, recursive: true); // Only the fixture's own staging.
			bool num = File.Exists(Path.Combine(fullPath2, "backup.marker")) && File.Exists(Path.Combine(fullPath2, "SpankyhoOptimizer.exe"));
			bool flag4 = !Directory.Exists(text) && !Directory.Exists(text2) && !File.Exists(Path.Combine(fullPath2, "broken.marker"));
			return (!(num & flag4)) ? 23 : 0;
		}
		return null;
	}
}
