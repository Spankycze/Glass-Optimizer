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
	internal static int? TryRunTransactionSelfTest(string[] args)
	{
		if (args.Length > 1 && string.Equals(args[0], "--test-transactional-install", StringComparison.OrdinalIgnoreCase))
		{
			string fullPath = Path.GetFullPath(args[1]);
			Directory.CreateDirectory(fullPath);
			File.WriteAllText(Path.Combine(fullPath, "old-version.marker"), "old");
			InstallPayloadTransactional(fullPath, desktop: false, null, finishInstall: false);
			bool flag = File.Exists(Path.Combine(fullPath, "SpankyhoOptimizer.exe"));
			bool flag2 = !File.Exists(Path.Combine(fullPath, "old-version.marker"));
			string path = Path.GetDirectoryName(fullPath) ?? string.Empty;
			bool flag3 = Directory.Exists(path) && Directory.GetDirectories(path, ".SpankyhoOptimizer-*").Length != 0;
			return (!(flag & flag2) || flag3) ? 22 : 0;
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-transaction-first-install-failure", StringComparison.OrdinalIgnoreCase))
		{
			string root = Path.Combine(Path.GetTempPath(), "SpankyFirstInstallFail-" + Guid.NewGuid().ToString("N"));
			try
			{
				Directory.CreateDirectory(root);
				string target = Path.Combine(root, "installed");
				try { InstallPayloadTransactional(target, false, null, finishInstall: false, simulatePostMoveFailure: true); return 44; }
				catch (IOException)
				{
					bool saved = Directory.GetDirectories(root, "installed.failed-first-install-*")
						.Any(dir => File.Exists(Path.Combine(dir, "SpankyhoOptimizer.exe")));
					bool excludedFromRecovery = GetDisplacedInstallations(target).Length == 0;
					RecoverInterruptedInstall(target);
					if (Directory.Exists(target) || !saved || !excludedFromRecovery) return 45;
					InstallPayloadTransactional(target, false, null, finishInstall: false);
					return File.Exists(Path.Combine(target, "SpankyhoOptimizer.exe")) &&
					       Directory.GetDirectories(root, "installed.failed-first-install-*").Length == 1 ? 0 : 46;
				}
			}
			finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
		}
		if (args.Length > 0 && string.Equals(args[0], "--test-transaction-post-move-rollback", StringComparison.OrdinalIgnoreCase))
		{
			string root = Path.Combine(Path.GetTempPath(), "SpankyPostMove-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(root, "installed");
				Directory.CreateDirectory(target);
				File.WriteAllText(Path.Combine(target, "original.marker"), "previous version");
				try { InstallPayloadTransactional(target, false, null, finishInstall: false, simulatePostMoveFailure: true); return 42; }
				catch (IOException)
				{
					return File.Exists(Path.Combine(target, "original.marker")) &&
					       GetDisplacedInstallations(target).Any(dir => File.Exists(Path.Combine(dir, "SpankyhoOptimizer.exe"))) ? 0 : 43;
				}
			}
			finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
		}
		if (args.Length == 2 && string.Equals(args[0], "--test-transaction-scoped-post-move-rollback", StringComparison.OrdinalIgnoreCase))
		{
			// Fully isolated upgrade, simulated failure, rollback and retry:
			// a side-by-side installation's backup must remain untouched.
			string previousExe = Path.GetFullPath(args[1]);
			if (!IsSupportedRecoveryVersion(previousExe, typeof(PayloadArchive).Assembly.GetName().Version))
				return 64;
			string sandbox = Path.Combine(Path.GetTempPath(), "SpankyScopedRollback-" + Guid.NewGuid().ToString("N"));
			try
			{
				string target = Path.Combine(sandbox, "primary");
				string otherTarget = Path.Combine(sandbox, "secondary");
				string foreignBackup = BackupDirectoryForTarget(otherTarget, "untouched");
				string legacyBackup = Path.Combine(sandbox, ".SpankyhoOptimizer-backup-legacy");
				Directory.CreateDirectory(target);
				Directory.CreateDirectory(foreignBackup);
				Directory.CreateDirectory(legacyBackup);
				File.Copy(previousExe, Path.Combine(target, "SpankyhoOptimizer.exe"));
				File.WriteAllText(Path.Combine(target, "original.marker"), "OLD_PAYLOAD");
				File.Copy(previousExe, Path.Combine(foreignBackup, "SpankyhoOptimizer.exe"));
				File.WriteAllText(Path.Combine(foreignBackup, "foreign.marker"), "FOREIGN_BACKUP");
				File.Copy(previousExe, Path.Combine(legacyBackup, "SpankyhoOptimizer.exe"));
				File.WriteAllText(Path.Combine(legacyBackup, "legacy.marker"), "LEGACY_BACKUP");
				try
				{
					InstallPayloadTransactional(target, false, null, finishInstall: false, simulatePostMoveFailure: true);
					return 65; // Expected synthetic failure was not triggered.
				}
				catch (IOException) { }
				bool oldRestored = File.Exists(Path.Combine(target, "original.marker")) &&
					IsSupportedRecoveryVersion(Path.Combine(target, "SpankyhoOptimizer.exe"),
						typeof(PayloadArchive).Assembly.GetName().Version);
				bool unrelatedPreserved = File.ReadAllText(Path.Combine(foreignBackup, "foreign.marker")) == "FOREIGN_BACKUP" &&
					File.ReadAllText(Path.Combine(legacyBackup, "legacy.marker")) == "LEGACY_BACKUP";
				bool failedCandidateRetained = GetDisplacedInstallations(target)
					.Any(dir => File.Exists(Path.Combine(dir, "SpankyhoOptimizer.exe")));
				if (!oldRestored || !unrelatedPreserved || !failedCandidateRetained ||
					GetOwnedRecoveryBackups(target).Length != 0 ||
					Directory.GetDirectories(sandbox, ".SpankyhoOptimizer-staging-*").Length != 0)
					return 66;
				InstallPayloadTransactional(target, false, null, finishInstall: false);
				return !File.Exists(Path.Combine(target, "original.marker")) &&
					IsSupportedRecoveryVersion(Path.Combine(target, "SpankyhoOptimizer.exe"),
						typeof(PayloadArchive).Assembly.GetName().Version) &&
					File.Exists(Path.Combine(foreignBackup, "foreign.marker")) &&
					File.Exists(Path.Combine(legacyBackup, "legacy.marker")) &&
					GetOwnedRecoveryBackups(target).Length == 0 &&
					Directory.GetDirectories(sandbox, ".SpankyhoOptimizer-staging-*").Length == 0 ? 0 : 67;
			}
			finally { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
		}
		return null;
	}

	internal static int? TryRunInstallerFixture(string[] args)
	{
		if (args.Length > 1 && string.Equals(args[0], "--test-install", StringComparison.OrdinalIgnoreCase))
		{
			string fullPath3 = Path.GetFullPath(args[1]);
			if (Directory.Exists(fullPath3))
			{
				return 20;
			}
			ExtractPayload(fullPath3, null);
			return (!File.Exists(Path.Combine(fullPath3, "SpankyhoOptimizer.exe"))) ? 21 : 0;
		}
		if (args.Length > 1 && string.Equals(args[0], "--test-settings-preservation", StringComparison.OrdinalIgnoreCase))
		{
			string fullPath4 = Path.GetFullPath(args[1]);
			string path3 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpankyhoOptimizer");
			string path4 = Path.Combine(path3, "ui-state.json");
			string path5 = Path.Combine(path3, "user-feature-profile.json");
			string path6 = Path.Combine(path3, "HardwareCache");
			string text3 = HashPath(path4);
			string text4 = HashPath(path5);
			string text5 = HashPath(path6);
			string? a;
			using (RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\SpankyhoOptimizer\\UI"))
			{
				a = registryKey?.GetValue("Theme")?.ToString();
			}
			Directory.CreateDirectory(fullPath4);
			File.WriteAllText(Path.Combine(fullPath4, "old-version.marker"), "old");
			InstallPayloadTransactional(fullPath4, desktop: false, null, finishInstall: false);
			string text6 = HashPath(path4);
			string text7 = HashPath(path5);
			string text8 = HashPath(path6);
			string? b;
			using (RegistryKey? registryKey2 = Registry.CurrentUser.OpenSubKey("Software\\SpankyhoOptimizer\\UI"))
			{
				b = registryKey2?.GetValue("Theme")?.ToString();
			}
			return (!(text3 == text6) || !(text4 == text7) || !(text5 == text8) || !string.Equals(a, b, StringComparison.Ordinal)) ? 24 : 0;
		}
		return null;
	}
}
