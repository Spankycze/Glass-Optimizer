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
	internal static int? TryRunPayloadSmokeTest(string[] args)
	{
		if (args.Length != 0 && string.Equals(args[0], "--verify-embedded-payload-sha256", StringComparison.OrdinalIgnoreCase))
		{
			if (args.Length != 2) return 45;
			using Stream embedded = OpenResource(PayloadArchive.ResourceName);
			return MatchesEmbeddedPayloadSha256(embedded, args[1]) ? 0 : 45;
		}
		if (args.Length != 0 && string.Equals(args[0], "--smoketest", StringComparison.OrdinalIgnoreCase))
		{
			using (Stream stream = OpenResource("payload.tar.zst"))
			{
				return (stream.Length <= 1048576) ? 10 : 0;
			}
		}
		if (args.Length != 0 && string.Equals(args[0], "--ui-smoketest", StringComparison.OrdinalIgnoreCase))
		{
			FrameworkElement ui = LoadUi();
			string[] required = { "DragArea", "CloseButton", "MinimizeButton", "ProgressPercent", "InstallPath", "DesktopShortcut", "LaunchAfter", "InstallProgress", "StatusText", "PhaseText", "InstallButton", "BrowseButton", "DotNetCard", "WinAppCard", "DotNetDot", "WinAppDot", "DotNetState", "WinAppState", "StepInstall", "StepComponents", "StepDone", "StepInstallText", "StepComponentsText", "StepDoneText", "LiveLog", "FinalActions", "RunButton", "OpenFolderButton", "FinishCloseButton", "FooterHint", "InstallerContent", "InstallHeading", "InstallDescription", "InstallBadge", "ErrorOverlay", "ErrorHeading", "ErrorSummary", "ErrorGuidance", "ErrorDetails", "ErrorClose", "ErrorDismiss", "ErrorLog", "ErrorRetry" };
			foreach (string name in required)
			{
				if (ui.FindName(name) == null) return 11;
			}
			return 0;
		}
		if (args.Length != 0 && string.Equals(args[0], "--release-installer-smoke-bundle", StringComparison.OrdinalIgnoreCase))
		{
			// Validate test sandbox isolation on every strict release.
			if (!IsIsolatedTestDestination(Path.Combine(Path.GetTempPath(), "SpankyhoOptimizer-ReleaseGate-smoke", "fixture")) ||
				(Environment.GetEnvironmentVariable("SPANKY_DEV_DRIVE", EnvironmentVariableTarget.User) is string smokeDrive &&
				 smokeDrive.Trim().TrimEnd('\\', '/').Length == 2 &&
				 !IsIsolatedTestDestination(Path.Combine(smokeDrive.Trim().TrimEnd('\\', '/') + "\\", "SpankyDevCache", "SpankyhoOptimizer", "Temp", "SpankyhoOptimizer-ReleaseGate-smoke", "fixture"))) ||
				IsIsolatedTestDestination(Path.GetTempPath()) ||
				IsIsolatedTestDestination(DefaultDirectory) ||
				IsIsolatedTestDestination(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)))
				return 32;
			using (Stream stream = OpenResource("payload.tar.zst"))
			{
				if (stream.Length <= 1048576) return 10;
				// When the release passes its manifest digest, verify the
				// actual SINGLE-FILE installer resource before accepting this EXE.
				if (args.Length > 2 ||
					(args.Length == 2 && !MatchesEmbeddedPayloadSha256(stream, args[1])))
					return 45;
			}
			FrameworkElement ui = LoadUi();
			string[] required = { "DragArea", "CloseButton", "MinimizeButton", "ProgressPercent", "InstallPath", "DesktopShortcut", "LaunchAfter", "InstallProgress", "StatusText", "PhaseText", "InstallButton", "BrowseButton", "DotNetCard", "WinAppCard", "DotNetDot", "WinAppDot", "DotNetState", "WinAppState", "StepInstall", "StepComponents", "StepDone", "StepInstallText", "StepComponentsText", "StepDoneText", "LiveLog", "FinalActions", "RunButton", "OpenFolderButton", "FinishCloseButton", "FooterHint", "InstallerContent", "InstallHeading", "InstallDescription", "InstallBadge", "ErrorOverlay", "ErrorHeading", "ErrorSummary", "ErrorGuidance", "ErrorDetails", "ErrorClose", "ErrorDismiss", "ErrorLog", "ErrorRetry" };
			foreach (string name in required)
			{
				if (ui.FindName(name) == null) return 11;
			}
			Application smokeApp = new Application();
			InstallerWindow smokeWindow = new InstallerWindow();
			smokeWindow.Close();
			return 0;
		}
		return null;
	}

	internal static int? TryRunWindowSmokeTest(string[] args)
	{
		if (args.Length != 0 && string.Equals(args[0], "--window-smoketest", StringComparison.OrdinalIgnoreCase))
		{
			Application smokeApp = new Application();
			InstallerWindow smokeWindow = new InstallerWindow();
			smokeWindow.Close();
			return 0;
		}
		if (args.Length != 0 && string.Equals(args[0], "--detect-dotnet", StringComparison.OrdinalIgnoreCase))
		{
			return (!HasRequiredDotNet(out _)) ? 30 : 0;
		}
		return null;
	}
}
