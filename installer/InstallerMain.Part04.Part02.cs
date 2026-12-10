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
	// Backup cleanup is opt-in: a completed file transaction is not a health gate.
	// Keep at least the newest valid predecessor, even after external health verification.
	internal static string[] GetPrunableBackups(string target, bool fanHealthVerified, int keepValid = 1)
	{
		if (!fanHealthVerified || keepValid < 1)
			return Array.Empty<string>();
		// Selection must never include other installs' or unbound legacy backups.
		// This is only a read-only inventory, not authorization to delete files.
		string[] valid = GetOwnedRecoveryBackups(target)
			.Where(dir => File.Exists(Path.Combine(dir, "SpankyhoOptimizer.exe")))
			.OrderByDescending(Directory.GetLastWriteTimeUtc).ToArray();
		return valid.Skip(keepValid).ToArray();
	}

	// A cleanup token is valid only if it belongs to the newly installed build.
	// Version strings must agree; healthy HID/RPM samples must be fresh.
	internal static bool IsFanHealthEligibleForBackupCleanup(
		string expectedVersion, string reportedVersion, bool healthy, bool hidOk,
		DateTime updatedUtc, DateTime lastHidUtc, DateTime nowUtc, int[]? rpms)
	{
		if (string.IsNullOrWhiteSpace(expectedVersion) ||
		    !string.Equals(expectedVersion, reportedVersion, StringComparison.OrdinalIgnoreCase) ||
		    !healthy || !hidOk || rpms is not { Length: 4 } || !rpms.Any(rpm => rpm > 0))
			return false;
		return nowUtc != default && updatedUtc != default && lastHidUtc != default &&
		       updatedUtc <= nowUtc.AddSeconds(2) && lastHidUtc <= nowUtc.AddSeconds(2) &&
		       nowUtc - updatedUtc <= TimeSpan.FromSeconds(15) &&
		       nowUtc - lastHidUtc <= TimeSpan.FromSeconds(30);
	}

	internal static void CleanupCommittedBackup(string backup, bool finishInstall)
	{
		if (!ShouldRetainCommittedBackup(finishInstall) && Directory.Exists(backup))
			Directory.Delete(backup, recursive: true);
	}

	internal static void CleanupPostCommitBackups(string target, string committedBackup)
	{
		try
		{
			if (!string.IsNullOrWhiteSpace(committedBackup) && Directory.Exists(committedBackup))
			{
				Directory.Delete(committedBackup, recursive: true);
				Log("BACKUP_CLEANUP deleted committed backup=" + committedBackup);
			}
		}
		catch (Exception ex)
		{
			Log("BACKUP_CLEANUP skip committed backup=" + committedBackup + " reason=" + ex.Message);
		}

		try
		{
			foreach (string owned in GetOwnedRecoveryBackups(target))
			{
				try
				{
					if (Directory.Exists(owned))
					{
						Directory.Delete(owned, recursive: true);
						Log("BACKUP_CLEANUP deleted owned backup=" + owned);
					}
				}
				catch (Exception ex)
				{
					Log("BACKUP_CLEANUP skip owned backup=" + owned + " reason=" + ex.Message);
				}
			}

			string normalizedTarget = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			string normalizedDefault = Path.GetFullPath(DefaultDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			if (string.Equals(normalizedTarget, normalizedDefault, StringComparison.OrdinalIgnoreCase))
			{
				string? parent = Path.GetDirectoryName(normalizedTarget);
				if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
				{
					foreach (string legacy in Directory.GetDirectories(parent, ".SpankyhoOptimizer-backup-*"))
					{
						try
						{
							Directory.Delete(legacy, recursive: true);
							Log("BACKUP_CLEANUP deleted legacy backup=" + legacy);
						}
						catch (Exception ex)
						{
							Log("BACKUP_CLEANUP skip legacy backup=" + legacy + " reason=" + ex.Message);
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log("BACKUP_CLEANUP failed: " + ex.Message);
		}
	}

	// Exercise the same post-commit backup decision on real temp directories
	// without triggering FinishInstall, services, registry or fan hardware.
	internal static bool VerifyBackupRetentionOnDisk(string sandbox)
	{
		string parent = Path.GetFullPath(sandbox);
		Directory.CreateDirectory(parent);
		foreach (bool productionMode in new[] { true, false })
		{
			string dir = Path.Combine(parent, productionMode ? "production" : "isolated");
			string backup = Path.Combine(dir, ".SpankyhoOptimizer-backup-fixture");
			Directory.CreateDirectory(backup);
			File.WriteAllText(Path.Combine(backup, "old-version.marker"), "previous payload");
			CleanupCommittedBackup(backup, productionMode);
			bool exists = File.Exists(Path.Combine(backup, "old-version.marker"));
			if (exists != productionMode) return false;
		}
		return true;
	}

	internal static void InstallPayloadTransactional(string target, bool desktop, Action<int, string>? progress, bool finishInstall = true, bool simulatePostMoveFailure = false)
	{
		string text = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar);
		string? path = Path.GetDirectoryName(text) ?? throw new InvalidOperationException("Neplatná cílová cesta.");
		if (finishInstall)
		{
			WaitForUpdateSourceExit();
			StopRunningOptimizer(preserveUserRuntimeHosts: true);
			System.Threading.Thread.Sleep(250);
		}
		RecoverInterruptedInstall(text);
		Log("TRANSACTION begin target=" + text);
		string text2 = Path.Combine(path, ".SpankyhoOptimizer-staging-" + Guid.NewGuid().ToString("N"));
		string text3 = BackupDirectoryForTarget(text, Guid.NewGuid().ToString("N"));
		bool flag = false;
		bool flag2 = false;
		bool flag3 = false;
		try
		{
			Log("TRANSACTION staging=" + text2);
			ExtractPayload(text2, progress);
			string text4 = Path.Combine(text2, "SpankyhoOptimizer.exe");
			if (!File.Exists(text4) || new FileInfo(text4).Length < 131072)
			{
				throw new InvalidDataException("Staging payload není platný.");
			}
			if (Directory.Exists(text))
			{
				MoveDirectoryWithRetry(text, text3);
				flag = true;
				Log("TRANSACTION old->backup " + text3);
			}
			MoveDirectoryWithRetry(text2, text);
			flag2 = true;
			Log("TRANSACTION staging->target");
			if (simulatePostMoveFailure && !finishInstall)
				throw new IOException("isolated simulated post-move failure");
			if (finishInstall)
			{
				FinishInstall(text, desktop);
			}
			flag3 = true;
			Log("TRANSACTION committed target=" + text);
			// In production keep the previous payload until the new fan agent has
			// been verified independently. A scheduled-task launch alone is not
			// evidence of restored HID/RPM control. Test installs still clean up.
			if (flag)
				CleanupCommittedBackup(text3, finishInstall);
		}
		catch (Exception ex)
		{
			Log("TRANSACTION rollback reason=" + ex.GetType().Name + ": " + ex.Message);
			try
			{
				if (flag && Directory.Exists(text3))
				{
					if (Directory.Exists(text))
						RestoreBackupWithRollback(text, text3, Directory.Move);
					else
						Directory.Move(text3, text);
				}
				else if (!flag && flag2 && Directory.Exists(text))
				{
					// Failed clean install: do not leave a partially committed target as installed.
					string failed = text + ".failed-first-install-" + Guid.NewGuid().ToString("N");
					Directory.Move(text, failed);
					Log("TRANSACTION preserved failed first install at " + failed);
				}
			}
			catch (Exception rollback)
			{
				Log("TRANSACTION CRITICAL rollback failed: " + rollback);
				throw new AggregateException("Install failed and rollback could not complete; preserved directories require inspection.", ex, rollback);
			}
			Log("TRANSACTION rollback complete oldMoved=" + flag + " newMoved=" + flag2);
			throw;
		}
		finally
		{
			try
			{
				if (Directory.Exists(text2))
				{
					Directory.Delete(text2, recursive: true);
				}
			}
			catch
			{
			}
			if (flag3)
			{
				try { CleanupCommittedBackup(text3, finishInstall); }
				catch { }
			}
		}
		// Only a committed real installation may resume the fan agent. The task
		// is owned by Windows Task Scheduler, so it keeps working with the GUI closed.
		if (flag3 && finishInstall)
		{
			ResumeFanAgentForInstalledTarget(text, TryStartRegisteredFanAgentTask);
			CleanupPostCommitBackups(text, text3);
		}
	}
}
