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
	private static bool RepairRegistration(string target)
	{
		try
		{
			string exe = Path.Combine(target, "SpankyhoOptimizer.exe");
			if (!File.Exists(exe)) return false;
			MigrateObsoleteDataDirectories();
			CleanupObsoleteUninstallEntries();
			using RegistryKey? key = Registry.LocalMachine.CreateSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\SpankyhoOptimizer");
			if (key == null) return false;
			string uninstall = Path.Combine(target, "Uninstall-SpankyhoOptimizer.ps1");
			string command = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + uninstall + "\"";
			key.SetValue("DisplayName", "Glass Optimizer");
			key.SetValue("DisplayVersion", Version);
			key.SetValue("Publisher", "Spankyho");
			key.SetValue("InstallLocation", target);
			key.SetValue("DisplayIcon", exe);
			key.SetValue("UninstallString", command);
			key.SetValue("QuietUninstallString", command + " -Silent");
			key.SetValue("EstimatedSize", CalculateInstalledSizeKb(target), RegistryValueKind.DWord);
			key.SetValue("NoModify", 1, RegistryValueKind.DWord);
			key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
			return true;
		}
		catch { return false; }
	}

	internal static bool VerifyUpdateReadback(string target, string? registeredVersion, string? registeredPath)
	{
		try
		{
			var expected = new Version(Version + ".0");
			string exe = Path.Combine(target, "SpankyhoOptimizer.exe");
			string dll = Path.Combine(target, "SpankyhoOptimizer.dll");
			return File.Exists(exe) && File.Exists(dll) &&
				System.Version.TryParse(FileVersionInfo.GetVersionInfo(exe).FileVersion, out var actual) && actual == expected &&
				AssemblyName.GetAssemblyName(dll).Version == expected &&
				string.Equals(registeredVersion, Version, StringComparison.Ordinal) &&
				!string.IsNullOrWhiteSpace(registeredPath) &&
				string.Equals(Path.GetFullPath(registeredPath).TrimEnd(Path.DirectorySeparatorChar),
					Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
		}
		catch { return false; }
	}

	private static int CalculateInstalledSizeKb(string target)
	{
		long bytes = 0;
		try
		{
			foreach (string file in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories))
			{
				try { bytes += new FileInfo(file).Length; } catch { }
			}
		}
		catch { }
		long kb = Math.Max(1L, (bytes + 1023L) / 1024L);
		return (int)Math.Min(int.MaxValue, kb);
	}

	private static void MigrateObsoleteDataDirectories()
	{
		foreach (Environment.SpecialFolder folder in new[]
		{
			Environment.SpecialFolder.CommonApplicationData,
			Environment.SpecialFolder.LocalApplicationData,
			Environment.SpecialFolder.ApplicationData
		})
		{
			string root = Environment.GetFolderPath(folder);
			if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
				continue;

			string target = Path.Combine(root, "SpankyhoOptimizer");
			Directory.CreateDirectory(target);

			foreach (string source in Directory.EnumerateDirectories(root, "Spankyho*", SearchOption.TopDirectoryOnly))
			{
				if (string.Equals(source.TrimEnd(Path.DirectorySeparatorChar), target.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
					!IsRecognizedLegacyDataRoot(source))
					continue;

				try
				{
					foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
					{
						string relative = Path.GetRelativePath(source, directory);
						Directory.CreateDirectory(Path.Combine(target, relative));
					}
					foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
					{
						string relative = Path.GetRelativePath(source, file);
						string destination = Path.Combine(target, relative);
						Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
						if (!File.Exists(destination) || File.GetLastWriteTimeUtc(file) > File.GetLastWriteTimeUtc(destination))
							File.Copy(file, destination, overwrite: true);
					}
					Directory.Delete(source, recursive: true);
					Log("DATA_MIGRATION removed obsolete path=" + source);
				}
				catch (Exception ex)
				{
					Log("DATA_MIGRATION skip path=" + source + " reason=" + ex.Message);
				}
			}
		}
	}

	private static bool IsRecognizedLegacyDataRoot(string path)
	{
		string name = Path.GetFileName(path);
		if (name.StartsWith("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase))
			return true;

		try
		{
			return File.Exists(Path.Combine(path, "terminal-bg.png"));
		}
		catch
		{
			return false;
		}
	}

	private static void CleanupObsoleteUninstallEntries()
	{
		foreach (RegistryKey hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
		{
			try
			{
				using RegistryKey? uninstall = hive.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall", writable: true);
				if (uninstall == null) continue;
				foreach (string name in uninstall.GetSubKeyNames())
				{
					if (!name.StartsWith("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase) ||
						name.Equals("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase)) continue;
					try { uninstall.DeleteSubKeyTree(name, throwOnMissingSubKey: false); } catch { }
				}
			}
			catch { }
		}
		try { Registry.LocalMachine.DeleteSubKeyTree("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{D37F4278-6135-4A1B-9A9D-0D59B44B0D21}_is1", false); } catch { }
	}

	private static void CreateShortcut(string linkPath, string targetPath)
	{
		Type? typeFromProgID = Type.GetTypeFromProgID("WScript.Shell");
		if (typeFromProgID == null)
		{
			throw new InvalidOperationException("Windows Script Host není dostupný.");
		}
		object? obj = Activator.CreateInstance(typeFromProgID);
		dynamic val = ((dynamic)(obj ?? throw new InvalidOperationException("Windows Script Host nelze vytvořit."))).CreateShortcut(linkPath);
		val.TargetPath = targetPath;
		val.WorkingDirectory = Path.GetDirectoryName(targetPath) ?? AppContext.BaseDirectory;
		val.IconLocation = Path.Combine(Path.GetDirectoryName(targetPath) ?? AppContext.BaseDirectory, "Assets", "App.ico") + ",0";
		val.Save();
	}

	internal static string PowerShellLiteral(string value) =>
		"'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

	// Element expressions are inserted verbatim into a PowerShell array literal, so
	// a caller passes either already-quoted paths or native [Environment] calls.
	internal static string PowerShellArray(IEnumerable<string> elementExpressions) =>
		"@(" + string.Join(",", elementExpressions) + ")";

	// The uninstall has to undo exactly what the installation created, so every
	// block is generated from the constants above. Each block is built by its own
	// method so the disposable probe and the UI tests can run or inspect it without
	// launching a real uninstall.
	internal static string BuildShortcutCleanupBlock(IEnumerable<string> shortcutNames) =>
		string.Join(UninstallEol,
			"$spankyLinks = " + PowerShellArray(shortcutNames.Select(PowerShellLiteral)),
			"foreach ($folder in @([Environment]::GetFolderPath('CommonDesktopDirectory'),[Environment]::GetFolderPath('CommonPrograms'))) {",
			"    foreach ($link in $spankyLinks) { Remove-Item -LiteralPath ([IO.Path]::Combine($folder,$link)) -Force -ErrorAction SilentlyContinue }",
			"}",
			"");

	// Restores the reversible SpankyhoDisabled parking entries the startup manager
	// created for OTHER applications, then removes our own autorun values. A parked
	// value is handed back only when the live key has no value of that name, so a
	// user edit made after disabling is never overwritten. Entries that still point
	// into the install directory (including our own disabled ones) are dropped
	// instead of restored, because that executable is being deleted. $resolved (the
	// normalized install directory) is defined by the script preamble.
	internal static string BuildAutorunCleanupBlock(IEnumerable<string> runRootExpressions) =>
		string.Join(UninstallEol,
			"$spankyAutorunValues = " + PowerShellArray(AutorunValueNames.Select(PowerShellLiteral)),
			"foreach ($run in " + PowerShellArray(runRootExpressions) + ") {",
			"    try {",
			"        $parkedRun = [IO.Path]::Combine($run, " + PowerShellLiteral(DisabledStartupContainerName) + ")",
			"        if (Test-Path -LiteralPath $parkedRun) {",
			"            $parkedKey = Get-Item -LiteralPath $parkedRun",
			"            foreach ($name in @($parkedKey.GetValueNames())) {",
			"                $data = $parkedKey.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)",
			"                $ours = ($spankyAutorunValues -contains $name) -or ([string]$data).IndexOf($resolved, [StringComparison]::OrdinalIgnoreCase) -ge 0",
			"                if ($ours) { Remove-ItemProperty -LiteralPath $parkedRun -Name $name -Force -ErrorAction SilentlyContinue; continue }",
			"                $runKey = Get-Item -LiteralPath $run -ErrorAction SilentlyContinue",
			"                if ($runKey -and (@($runKey.GetValueNames()) -contains $name)) { continue }",
			"                $kind = 'String'",
			"                try { $kind = [string]$parkedKey.GetValueKind($name) } catch { }",
			"                if (@('String','ExpandString','MultiString','DWord','QWord','Binary') -notcontains $kind) { $kind = 'String' }",
			"                New-ItemProperty -LiteralPath $run -Name $name -PropertyType $kind -Value $data -Force | Out-Null",
			"                Remove-ItemProperty -LiteralPath $parkedRun -Name $name -Force -ErrorAction SilentlyContinue",
			"            }",
			"            $left = Get-Item -LiteralPath $parkedRun -ErrorAction SilentlyContinue",
			"            if ($left -and @($left.GetValueNames()).Count -eq 0) { Remove-Item -LiteralPath $parkedRun -Recurse -Force -ErrorAction SilentlyContinue }",
			"        }",
			"    } catch { }",
			"    foreach ($value in $spankyAutorunValues) { Remove-ItemProperty -LiteralPath $run -Name $value -Force -ErrorAction SilentlyContinue }",
			"}",
			"");

	// File-system autostart is parked the same reversible way. A shortcut whose
	// target lives in the install directory is ours, so it is dropped rather than
	// restored. The park folder is removed only when it is empty, so a shortcut the
	// user put back by hand (a name collision) is never overwritten or destroyed.
	internal static string BuildStartupFolderCleanupBlock(IEnumerable<string> folderExpressions) =>
		string.Join(UninstallEol,
			"foreach ($folder in " + PowerShellArray(folderExpressions) + ") {",
			"    try {",
			"        $parkedFolder = [IO.Path]::Combine($folder, " + PowerShellLiteral(DisabledStartupContainerName) + ")",
			"        if ([IO.Directory]::Exists($parkedFolder)) {",
			"            $linkShell = $null",
			"            foreach ($file in @([IO.Directory]::GetFiles($parkedFolder))) {",
			"                $destination = [IO.Path]::Combine($folder, [IO.Path]::GetFileName($file))",
			"                try {",
			"                    if ($file.EndsWith('.lnk', [StringComparison]::OrdinalIgnoreCase)) {",
			"                        if (-not $linkShell) { $linkShell = New-Object -ComObject WScript.Shell }",
			"                        $target = $linkShell.CreateShortcut($file).TargetPath",
			"                        if ($target -and $target.IndexOf($resolved, [StringComparison]::OrdinalIgnoreCase) -ge 0) { [IO.File]::Delete($file); continue }",
			"                    }",
			"                    if (-not [IO.File]::Exists($destination)) { [IO.File]::Move($file, $destination) }",
			"                } catch { }",
			"            }",
			"            if ($linkShell) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($linkShell) }",
			"            if (@([IO.Directory]::GetFileSystemEntries($parkedFolder)).Count -eq 0) { [IO.Directory]::Delete($parkedFolder) }",
			"        }",
			"    } catch { }",
			"}",
			"");

	// The uninstall may only stop the executables it is about to delete. Matching
	// by process base name alone also force-kills a developer build or a portable
	// copy running outside the install directory, which can tear a live registry
	// transaction in the middle of an apply, and it misses payload helpers that
	// carry another name (the WindowsAppSDK restart agent ships in the same
	// folder). The script has already verified it runs elevated, so every payload
	// process exposes its module path and the install-directory prefix is the only
	// rule needed; an unreadable path means the process is not ours to kill.
	internal static string BuildProcessStopBlock() =>
		string.Join(UninstallEol,
			"$spankyInstallPrefix = $resolved + [IO.Path]::DirectorySeparatorChar",
			"$spankyPids = @()",
			"foreach ($proc in @(Get-Process)) {",
			"    $procPath = $null",
			"    try { $procPath = $proc.Path } catch { $procPath = $null }",
			"    if ($procPath -and $procPath.StartsWith($spankyInstallPrefix, [StringComparison]::OrdinalIgnoreCase)) { $spankyPids += $proc.Id }",
			"}",
			"foreach ($spankyPid in $spankyPids) { Stop-Process -Id $spankyPid -Force -ErrorAction SilentlyContinue }",
			"for ($i = 0; $i -lt 50; $i++) {",
			"    $spankyAlive = $false",
			"    foreach ($spankyPid in $spankyPids) { if (Get-Process -Id $spankyPid -ErrorAction SilentlyContinue) { $spankyAlive = $true } }",
			"    if (-not $spankyAlive) { break }",
			"    Start-Sleep -Milliseconds 100",
			"}",
			"");

	internal static string BuildUninstallScript(string target)
	{
		string text = target.Replace("'", "''");
		return "param([switch]$Silent)\r\n$ErrorActionPreference = 'Stop'\r\n$installDir = '" + text + "'\r\n$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)\r\nif (-not $isAdmin) {\r\n    $extra = if ($Silent) { ' -Silent' } else { '' }\r\n    $a = '-NoProfile -ExecutionPolicy Bypass -File \"' + $PSCommandPath + '\"' + $extra\r\n    $p = Start-Process powershell.exe -Verb RunAs -ArgumentList $a -Wait -PassThru\r\n    exit $p.ExitCode\r\n}\r\n$resolved = [IO.Path]::GetFullPath($installDir).TrimEnd([IO.Path]::DirectorySeparatorChar)\r\nif ([IO.Path]::GetFileName($resolved) -ne " + PowerShellLiteral(Path.GetFileName(DefaultDirectory)) + ") { throw 'Bezpečnostní kontrola cesty odinstalace selhala.' }\r\nif (-not $Silent) {\r\n    Add-Type -AssemblyName PresentationFramework\r\n    if ([Windows.MessageBox]::Show('Opravdu odinstalovat Glass Optimizer?', 'Odinstalace', 'YesNo', 'Question') -ne 'Yes') { exit 0 }\r\n}" + UninstallEol + BuildProcessStopBlock() + "$tasks = @('\\SpankyhoOptimizer-PowerPlanGuard','\\SpankyhoOptimizer-PowerPlanGuard-Boot','\\SpankyhoOptimizer-FanAgent','\\SpankyhoOptimizer-FanAgent-Watchdog','\\SpankyhoOptimizer-HardwareTelemetryBridge','\\SpankyhoOptimizer-RuntimeHost-Watchdog','\\SpankyhoOptimizer-RuntimeHost-Watchdog-User')\r\nforeach ($task in $tasks) { & schtasks.exe /Delete /TN $task /F 2>$null | Out-Null }" + UninstallEol + BuildShortcutCleanupBlock(InstalledShortcutNames.Concat(LegacyShortcutNames)) + BuildAutorunCleanupBlock(AutorunRootPaths.Select(PowerShellLiteral)) + BuildStartupFolderCleanupBlock(StartupFolderExpressions) + "Remove-Item -LiteralPath 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\SpankyhoOptimizer' -Recurse -Force -ErrorAction SilentlyContinue\r\nRemove-Item -LiteralPath 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{D37F4278-6135-4A1B-9A9D-0D59B44B0D21}_is1' -Recurse -Force -ErrorAction SilentlyContinue\r\n$quoted = '\"' + $resolved + '\"'\r\nStart-Process cmd.exe -WindowStyle Hidden -ArgumentList ('/c timeout /t 2 /nobreak >nul & rmdir /s /q ' + $quoted)\r\n";
	}

    // The old setup.log was unbounded (21.3 MB on the release host). Keep
    // only the most recent 2 MB in each of two archives. Never load an
    // unbounded historical log into RAM during an installer operation.
    internal static bool RotateSetupLogIfNeeded(string logPath, long maxBytes = SetupLogLimitBytes)
    {
        if (maxBytes < 1024) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        var info = new FileInfo(logPath);
        if (!info.Exists || info.Length < maxBytes) return false;
        string archive = Path.ChangeExtension(logPath, ".1.log");
        string previousArchive = Path.ChangeExtension(logPath, ".2.log");
        string staging = logPath + ".rotate";
        try
        {
            using (var input = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var output = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                input.Seek(Math.Max(0, input.Length - maxBytes), SeekOrigin.Begin);
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            if (File.Exists(archive)) File.Move(archive, previousArchive, overwrite: true);
            File.Move(staging, archive, overwrite: true);
            File.Delete(logPath);
            return true;
        }
        finally
        {
            try { if (File.Exists(staging)) File.Delete(staging); } catch { }
        }
    }

    internal static void Log(string text)
    {
        try
        {
            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "SpankyhoOptimizer");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "setup.log");
            lock (SetupLogGate)
            {
                RotateSetupLogIfNeeded(path);
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                    " " + text + Environment.NewLine);
            }
        }
        catch
        {
            // A logging failure must not fail an otherwise valid installation.
        }
    }
}
