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
	// Last `--update-from <pid>` wins, matching the original in-place loop.
	internal static int ParseUpdateFromPid(string[] args)
	{
		int pid = 0;
		for (int i = 0; i + 1 < args.Length; i++)
		{
			if (string.Equals(args[i], "--update-from", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out var result))
			{
				pid = result;
			}
		}
		return pid;
	}

	// Refuse non-TEMP or already-owned test roots before any fixture touches the disk.
	internal static bool TestDestinationIsAllowed(string[] args)
	{
		if (args.Length <= 1) return true;
		bool freshIsolatedBundle = string.Equals(args[0], "--test-release-bundle", StringComparison.OrdinalIgnoreCase) ||
			string.Equals(args[0], "--test-recovery", StringComparison.OrdinalIgnoreCase);
		bool isolatedFixture = freshIsolatedBundle ||
			string.Equals(args[0], "--test-transactional-install", StringComparison.OrdinalIgnoreCase) ||
			string.Equals(args[0], "--test-install", StringComparison.OrdinalIgnoreCase) ||
			string.Equals(args[0], "--test-settings-preservation", StringComparison.OrdinalIgnoreCase);
		if (!isolatedFixture) return true;
		return freshIsolatedBundle ? IsFreshIsolatedReleaseBundleDestination(args[1]) : IsIsolatedTestDestination(args[1]);
	}

	internal static int? TryRunInstallCommand(string[] args)
	{
		if (args.Length != 0 && string.Equals(args[0], "--repair-registration", StringComparison.OrdinalIgnoreCase))
		{
			string target = args.Length > 1 ? Path.GetFullPath(args[1]) : DefaultDirectory;
			return RepairRegistration(target) ? 0 : 41;
		}
		if (args.Length != 0 && string.Equals(args[0], "--silent-install", StringComparison.OrdinalIgnoreCase))
		{
			string target = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal)
				? Path.GetFullPath(args[1])
				: DefaultDirectory;
			bool desktop = !args.Any(x => string.Equals(
				x, "--no-desktop-shortcut", StringComparison.OrdinalIgnoreCase));
			if (UpdateFromPid > 0)
			{
				var updateApp = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
				updateApp.Run(new UpdatePopupWindow(target, desktop));
				return Environment.ExitCode;
			}
			EnsureRuntimePrerequisitesAsync().GetAwaiter().GetResult();
			InstallPayloadTransactional(target, desktop, null, finishInstall: true);
			return ProvisionHardwareBridge(target) ? 0 : 42;
		}
		return null;
	}

	private static void RunInstallerUi()
	{
		Application application = new Application();
		application.ShutdownMode = ShutdownMode.OnMainWindowClose;
		application.Run(new InstallerWindow());
	}

	private static int ReportFatal(Exception ex, string[] args)
	{
		Log("FATAL " + ex);
		bool silentInstall = args.Length != 0 && string.Equals(
			args[0], "--silent-install", StringComparison.OrdinalIgnoreCase);
		if (!silentInstall)
			MessageBox.Show(ex.Message, "Glass Optimizer Setup", MessageBoxButton.OK, MessageBoxImage.Hand);
		return 1;
	}
}
