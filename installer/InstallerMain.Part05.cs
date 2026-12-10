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
	internal static bool ResumeFanAgentForInstalledTarget(string target, Func<bool> startTask)
	{
		try
		{
			if (!string.Equals(
				Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar),
				Path.GetFullPath(DefaultDirectory).TrimEnd(Path.DirectorySeparatorChar),
				StringComparison.OrdinalIgnoreCase))
				return false; // Never touch a real task from an isolated test installation.
			bool started = startTask();
			Log("FAN_AGENT_POST_INSTALL restart=" + (started ? "scheduled" : "unavailable"));
			return started;
		}
		catch (Exception ex)
		{
			// Agent recovery must not invalidate a successfully committed installation.
			Log("FAN_AGENT_POST_INSTALL failed: " + ex.Message);
			return false;
		}
	}

	private static bool TryStartRegisteredFanAgentTask()
	{
		string schtasksExe = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe");
		using Process? process = Process.Start(new ProcessStartInfo(schtasksExe)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			ArgumentList = { "/Run", "/TN", @"\SpankyhoOptimizer-FanAgent" }
		});
		if (process == null) return false;
		if (!process.WaitForExit(5000))
		{
			try { process.Kill(entireProcessTree: true); } catch { }
			return false;
		}
		return process.ExitCode == 0;
	}

	// ProgramData is machine-wide. Its default inherited ACL lets BUILTIN\Users
	// write, which would let a standard user replace the SYSTEM power-plan guard
	// script or a local update payload. Harden it during a real install; isolated
	// test destinations must never touch the live machine-wide folder.
	private static void HardenDataRootAclIfRealInstall(string target)
	{
		try
		{
			string normalizedTarget = Path.GetFullPath(target)
				.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			string normalizedDefault = Path.GetFullPath(DefaultDirectory)
				.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			if (!string.Equals(normalizedTarget, normalizedDefault, StringComparison.OrdinalIgnoreCase))
				return;

			string root = Path.Combine(
				Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
				"SpankyhoOptimizer");
			Directory.CreateDirectory(root);
			string icaclsExe = Path.Combine(
				Environment.GetFolderPath(Environment.SpecialFolder.System), "icacls.exe");
			using Process? process = Process.Start(new ProcessStartInfo(icaclsExe)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				ArgumentList =
				{
					root, "/inheritance:r",
					"/grant:r", "*S-1-5-18:(OI)(CI)F",
					"*S-1-5-32-544:(OI)(CI)F",
					"*S-1-5-32-545:(OI)(CI)RX"
				}
			});
			if (process == null)
			{
				Log("DATA_ROOT_ACL_START_FAILED");
				return;
			}
			if (!process.WaitForExit(15000))
			{
				try { process.Kill(entireProcessTree: true); } catch { }
				Log("DATA_ROOT_ACL_TIMEOUT");
				return;
			}
			Log(process.ExitCode == 0
				? "DATA_ROOT_ACL_OK users=read"
				: "DATA_ROOT_ACL_FAILED exit=" + process.ExitCode);
		}
		catch (Exception ex)
		{
			Log("DATA_ROOT_ACL_ERROR " + ex.Message);
		}
	}

	// Single source of truth for what the installation leaves on the machine. The
	// generated uninstall script is built from these arrays, so a renamed shortcut
	// or a new autorun value can no longer survive an uninstall unnoticed.
	internal static readonly string[] InstalledShortcutNames = { "Glass Optimizer.lnk" };

	// Shortcuts written by older builds; the link name changed with the product
	// rename while the uninstall script still removed only the old name.
	internal static readonly string[] LegacyShortcutNames = { "Spankyho Optimizer.lnk" };

	// HKCU autorun values the installed application registers while it runs
	// (BackgroundUpdateService, FanProfileService). They point into the install
	// directory, so after an uninstall Windows would retry a missing executable
	// at every sign-in.
	internal static readonly string[] AutorunValueNames =
	{
		"GlassOptimizerBackgroundUpdate",
		"Glass Optimizer AI Agent",
		"Spankyho Fan Agent",
		"Spankyho Fan Watchdog"
	};

	// The startup manager disables foreign autostart entries by moving them into
	// a reversible SpankyhoDisabled subkey / subfolder. Uninstall must hand them
	// back, otherwise the user's other applications stay disabled forever.
	internal const string DisabledStartupContainerName = "SpankyhoDisabled";

	// The startup manager reads and parks entries in both registry views, so the
	// uninstall has to walk both: the 64-bit Run/RunOnce and their WOW6432Node
	// counterparts, which is where a 32-bit application's autostart lives.
	internal static readonly string[] AutorunRootPaths =
	{
		@"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
		@"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
		@"HKCU:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
		@"HKCU:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce"
	};

	internal static void FinishInstall(string target, bool desktop)
	{
		HardenDataRootAclIfRealInstall(target);
		string text = Path.Combine(target, "SpankyhoOptimizer.exe");
		if (!File.Exists(text))
		{
			throw new FileNotFoundException("Po instalaci nebyla nalezena aplikace.", text);
		}
		string text2 = Path.Combine(target, "Uninstall-SpankyhoOptimizer.ps1");
		// The byte-order mark is what makes the file agree with the UTF-8 bytes
		// this method writes: without it the registered uninstall reported its
		// Czech path-guard message through the ANSI codepage, and an install
		// directory outside the ASCII range resolved to a path other than the
		// one being deleted.
		File.WriteAllText(text2, BuildUninstallScript(target), UninstallScriptEncoding);
		foreach (string linkName in InstalledShortcutNames)
		{
			CreateShortcut(Path.Combine(Environment.GetFolderPath(
				Environment.SpecialFolder.CommonPrograms), linkName), text);
			if (desktop)
			{
				CreateShortcut(Path.Combine(Environment.GetFolderPath(
					Environment.SpecialFolder.CommonDesktopDirectory), linkName), text);
			}
		}
		MigrateObsoleteDataDirectories();
		CleanupObsoleteUninstallEntries();
		using RegistryKey registryKey = Registry.LocalMachine.CreateSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\SpankyhoOptimizer");
		if (registryKey == null)
		{
			throw new InvalidOperationException("Nelze zaregistrovat odinstalaci.");
		}
		string text3 = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + text2 + "\"";
		registryKey.SetValue("DisplayName", "Glass Optimizer");
		registryKey.SetValue("DisplayVersion", Version);
		registryKey.SetValue("Publisher", "Spankyho");
		registryKey.SetValue("InstallLocation", target);
		registryKey.SetValue("DisplayIcon", text);
		registryKey.SetValue("UninstallString", text3);
		registryKey.SetValue("QuietUninstallString", text3 + " -Silent");
		registryKey.SetValue("EstimatedSize", CalculateInstalledSizeKb(target), RegistryValueKind.DWord);
		registryKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
		registryKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
	}


	internal static bool ProvisionHardwareBridge(string target)
	{
		try
		{
			string exe = Path.Combine(target, "SpankyhoOptimizer.exe");
			if (!File.Exists(exe)) return false;

			using Process? process = Process.Start(new ProcessStartInfo
			{
				FileName = exe,
				Arguments = "--provision-hardware-bridge",
				UseShellExecute = false,
				CreateNoWindow = true,
				WindowStyle = ProcessWindowStyle.Hidden
			});
			if (process == null) return false;
			if (!process.WaitForExit(12000))
			{
				try { process.Kill(entireProcessTree: true); } catch { }
				return false;
			}
			return process.ExitCode == 0;
		}
		catch (Exception ex)
		{
			Log("Hardware bridge provisioning failed: " + ex.Message);
			return false;
		}
	}


	// The PowerShell uninstall script uses CRLF regardless of the source file's
	// own line endings.
	internal const string UninstallEol = "\r\n";

	// The uninstall script is executed by Windows PowerShell 5.1 through the
	// registered UninstallString, and 5.1 only treats a file as UTF-8 when the
	// byte-order mark is present. Without the mark every non-ASCII character is
	// decoded through the ANSI codepage instead: the Czech path-guard message
	// reaches the user garbled, and an install directory outside the ASCII range
	// becomes a different path than the one being removed.
	internal static readonly UTF8Encoding UninstallScriptEncoding =
		new(encoderShouldEmitUTF8Identifier: true);


	internal static string[] StartupFolderExpressions => new[]
	{
		"[Environment]::GetFolderPath('Startup')",
		"[Environment]::GetFolderPath('CommonStartup')"
	};


    private static readonly object SetupLogGate = new();
    private const long SetupLogLimitBytes = 2L * 1024 * 1024;


}
