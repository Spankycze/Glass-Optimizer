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
	internal static int? TryRunReleaseBundleTest(string[] args)
	{
		if (args.Length > 1 && string.Equals(args[0], "--test-release-bundle", StringComparison.OrdinalIgnoreCase))
		{
			string root = Path.GetFullPath(args[1]);
			// Freshness was checked before any fixture file operations. Never
			// delete a directory we did not create ourselves.
			Directory.CreateDirectory(root);

			string extract = Path.Combine(root, "extract");
			ExtractPayload(extract, null);
			if (!File.Exists(Path.Combine(extract, "SpankyhoOptimizer.exe"))) return 21;

			string upgrade = Path.Combine(root, "upgrade");
			Directory.CreateDirectory(upgrade);
			File.WriteAllText(Path.Combine(upgrade, "old-version.marker"), "old");
			InstallPayloadTransactional(upgrade, desktop: false, null, finishInstall: false);
			if (!File.Exists(Path.Combine(upgrade, "SpankyhoOptimizer.exe")) ||
			    File.Exists(Path.Combine(upgrade, "old-version.marker")))
				return 22;
			string upgradeParent = Path.GetDirectoryName(upgrade) ?? string.Empty;
			if (Directory.Exists(upgradeParent) && Directory.GetDirectories(upgradeParent, ".SpankyhoOptimizer-*").Length != 0)
				return 22;

			string preserve = Path.Combine(root, "settings-preservation");
			string dataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpankyhoOptimizer");
			string uiState = Path.Combine(dataRoot, "ui-state.json");
			string featureProfile = Path.Combine(dataRoot, "user-feature-profile.json");
			string hardwareCache = Path.Combine(dataRoot, "HardwareCache");
			string uiHashBefore = HashPath(uiState);
			string profileHashBefore = HashPath(featureProfile);
			string hardwareHashBefore = HashPath(hardwareCache);
			string? themeBefore;
			using (RegistryKey? key = Registry.CurrentUser.OpenSubKey("Software\\SpankyhoOptimizer\\UI"))
				themeBefore = key?.GetValue("Theme")?.ToString();
			Directory.CreateDirectory(preserve);
			File.WriteAllText(Path.Combine(preserve, "old-version.marker"), "old");
			InstallPayloadTransactional(preserve, desktop: false, null, finishInstall: false);
			string? themeAfter;
			using (RegistryKey? key = Registry.CurrentUser.OpenSubKey("Software\\SpankyhoOptimizer\\UI"))
				themeAfter = key?.GetValue("Theme")?.ToString();
			if (uiHashBefore != HashPath(uiState) ||
			    profileHashBefore != HashPath(featureProfile) ||
			    hardwareHashBefore != HashPath(hardwareCache) ||
			    !string.Equals(themeBefore, themeAfter, StringComparison.Ordinal))
				return 24;

			string recovery = Path.Combine(root, "recovery");
			string recoveryParent = Path.GetDirectoryName(recovery) ?? string.Empty;
			Directory.CreateDirectory(recovery);
			File.WriteAllText(Path.Combine(recovery, "broken.marker"), "broken");
			string staging = Path.Combine(recoveryParent, ".SpankyhoOptimizer-staging-smoke");
			string backup = BackupDirectoryForTarget(recovery, "smoke");
			Directory.CreateDirectory(staging);
			Directory.CreateDirectory(backup);
			File.WriteAllText(Path.Combine(staging, "stale.tmp"), "stale");
			// Use the extracted, versioned PE rather than a text-file fixture:
			// production recovery correctly rejects malformed EXE payloads.
			File.Copy(Path.Combine(extract, "SpankyhoOptimizer.exe"), Path.Combine(backup, "SpankyhoOptimizer.exe"));
			File.WriteAllText(Path.Combine(backup, "backup.marker"), "ok");
			RecoverInterruptedInstall(recovery, allowSyntheticTestExecutables: true);
			// This fixture owns only the explicit staging directory it created;
			// recovery must never delete matching siblings from another installer.
			Directory.Delete(staging, recursive: true);
			bool recovered = File.Exists(Path.Combine(recovery, "backup.marker")) &&
			                 File.Exists(Path.Combine(recovery, "SpankyhoOptimizer.exe"));
			bool cleaned = !Directory.Exists(staging) && !Directory.Exists(backup) &&
			               !File.Exists(Path.Combine(recovery, "broken.marker"));
			// An invalid former target is deliberately preserved for inspection.
			// A passing recovery test must prove those original files survived.
			bool displacedPreserved = GetDisplacedInstallations(recovery)
				.Any(dir => File.Exists(Path.Combine(dir, "broken.marker")));
			return (recovered && cleaned && displacedPreserved) ? 0 : 23;
		}
		return null;
	}
}
