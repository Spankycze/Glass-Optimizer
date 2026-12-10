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
	internal static async Task EnsureRuntimePrerequisitesAsync(
		Action<int, string>? progress = null, Action<string, string>? onStatus = null)
	{
		if (!InstallerPrerequisites.IsSupportedWindows(
				System.Runtime.InteropServices.RuntimeInformation.OSArchitecture ==
					System.Runtime.InteropServices.Architecture.X64,
				Environment.OSVersion.Version.Build))
			throw new PlatformNotSupportedException(
				"Glass Optimizer potřebuje 64bit Windows 10 (build 19041+) nebo Windows 11.");

		onStatus?.Invoke("windows", "Windows x64: připraveno");
		bool runtimeRestartRequired = false;
		bool webviewRestartRequired = false;
		if (!HasRequiredDotNet(out var runtimeVersion))
		{
			string file = Path.Combine(Path.GetTempPath(), "spanky-dotnet" +
				InstallerPrerequisites.RequiredRuntimeMajor + "-" +
				Guid.NewGuid().ToString("N") + ".exe");
			try
			{
				onStatus?.Invoke("dotnet", "Stahuji " + RequiredRuntimeLabel + " x64…");
				await DownloadAsync(DotNetUrl, file,
					p => progress?.Invoke(5 + p / 5, "Stahuji " + RequiredRuntimeLabel + "…"));
				VerifySha512(file, DotNetSha512);
				onStatus?.Invoke("dotnet", "Instaluji " + RequiredRuntimeLabel + "…");
				progress?.Invoke(26, "Instaluji " + RequiredRuntimeLabel + "…");
				int runtimeExit = await RunPackageAsync(file, "/install /quiet /norestart");
				if (runtimeExit == 1641 || runtimeExit == 3010)
				{
					runtimeRestartRequired = true;
					onStatus?.Invoke("dotnet", "Instalátor požaduje restart Windows.");
				}
			}
			finally
			{
				try { File.Delete(file); } catch { }
			}
			if (!HasRequiredDotNet(out runtimeVersion))
				throw new InvalidOperationException(
					(runtimeRestartRequired ? "Instalace .NET vyžaduje restart Windows. Poté spusť instalátor znovu." : RequiredRuntimeLabel + " po instalaci nebyl nalezen. Zkus instalaci znovu."));
		}
		onStatus?.Invoke("dotnet", RequiredRuntimeLabel + ": " + runtimeVersion);

		if (!InstallerPrerequisites.HasWebView2(out var webviewVersion))
		{
			string file = Path.Combine(Path.GetTempPath(), "spanky-webview2-" +
				Guid.NewGuid().ToString("N") + ".exe");
			try
			{
				onStatus?.Invoke("webview2", "Stahuji Microsoft WebView2…");
				await DownloadAsync(WebView2Url, file,
					p => progress?.Invoke(30 + p / 10, "Stahuji WebView2…"));
				await VerifyMicrosoftSignatureAsync(file);
				onStatus?.Invoke("webview2", "Instaluji Microsoft WebView2…");
				progress?.Invoke(43, "Instaluji Microsoft WebView2…");
				int webviewExit = await RunPackageAsync(file, "/silent /install");
				if (webviewExit == 1641 || webviewExit == 3010)
				{
					webviewRestartRequired = true;
					onStatus?.Invoke("webview2", "Instalátor požaduje restart Windows.");
				}
			}
			finally
			{
				try { File.Delete(file); } catch { }
			}
			if (!InstallerPrerequisites.HasWebView2(out webviewVersion))
				throw new InvalidOperationException(
					(webviewRestartRequired ? "Instalace WebView2 vyžaduje restart Windows. Poté spusť instalátor znovu." : "Microsoft WebView2 nebyl po instalaci nalezen. Zkus instalaci znovu."));
		}
		onStatus?.Invoke("webview2", "WebView2: " + webviewVersion);
		onStatus?.Invoke("bundled", "Windows App SDK: součástí balíčku");
		progress?.Invoke(51, "Všechny požadované systémové komponenty jsou připravené.");
	}

	internal static void VerifySha512(string file, string expected)
	{
		using SHA512 sHA = SHA512.Create();
		using FileStream inputStream = File.OpenRead(file);
		if (!string.Equals(BitConverter.ToString(sHA.ComputeHash(inputStream)).Replace("-", "").ToLowerInvariant(), expected, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("Kontrolní součet staženého .NET instalátoru nesouhlasí.");
		}
	}

	internal static bool IsSuccessfulInstallerExitCode(int code) => code == 0 || code == 1641 || code == 3010;

	internal static void WaitForUpdateSourceExit()
	{
		if (UpdateFromPid <= 0)
			return;

		try
		{
			using Process process = Process.GetProcessById(UpdateFromPid);
			if (!process.HasExited && !process.WaitForExit(2500))
				Log("Update source still running after 2.5s; continuing to bounded process cleanup.");
		}
		catch
		{
		}
	}

	internal static void StopRunningOptimizer(bool preserveUserRuntimeHosts = false)
	{
		IEnumerable<Process> runtimeHosts = Process.GetProcessesByName("SpankyhoOptimizer.RuntimeHost");
		if (preserveUserRuntimeHosts)
			runtimeHosts = runtimeHosts.Where(IsProgramFilesProcess);

		Process[] processes = Process.GetProcessesByName("SpankyhoOptimizer")
			.Concat(runtimeHosts)
			.GroupBy(p => p.Id)
			.Select(g => g.First())
			.ToArray();
		if (processes.Length == 0)
			return;

		Log("Stopping optimizer processes: " + string.Join(", ", processes.Select(p => p.ProcessName + "#" + p.Id)));

		try
		{
			foreach (Process process in processes)
			{
				try
				{
					if (!process.HasExited)
						process.CloseMainWindow();
				}
				catch
				{
				}
			}

			var grace = Stopwatch.StartNew();
			while (grace.ElapsedMilliseconds < 1800)
			{
				bool anyRunning = false;
				foreach (Process process in processes)
				{
					try
					{
						if (!process.HasExited) { anyRunning = true; break; }
					}
					catch
					{
					}
				}
				if (!anyRunning)
					return;
				System.Threading.Thread.Sleep(50);
			}

			foreach (Process process in processes)
			{
				try
				{
					if (!process.HasExited)
					{
						Log($"Force-stopping stale optimizer PID {process.Id}.");
						process.Kill(entireProcessTree: true);
					}
				}
				catch
				{
				}
			}

			var force = Stopwatch.StartNew();
			while (force.ElapsedMilliseconds < 1200)
			{
				bool anyRunning = false;
				foreach (Process process in processes)
				{
					try
					{
						if (!process.HasExited) { anyRunning = true; break; }
					}
					catch
					{
					}
				}
				if (!anyRunning)
					return;
				System.Threading.Thread.Sleep(40);
			}
		}
		finally
		{
			foreach (Process process in processes)
				process.Dispose();
		}
	}

	private static bool IsProgramFilesProcess(Process process)
	{
		try
		{
			string? executable = process.MainModule?.FileName;
			if (string.IsNullOrWhiteSpace(executable))
				return false;

			string fullPath = Path.GetFullPath(executable);
			string[] roots =
			{
				Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
				Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
			};

			return roots
				.Where(root => !string.IsNullOrWhiteSpace(root))
				.Select(root => Path.GetFullPath(root)
					.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
				.Any(root => fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase));
		}
		catch
		{
			return false;
		}
	}

	internal static void MoveDirectoryWithRetry(string source, string destination)
	{
		Exception? last = null;
		for (int attempt = 1; attempt <= 20; attempt++)
		{
			try
			{
				Directory.Move(source, destination);
				return;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				last = ex;
				Log($"Directory move retry {attempt}/20: {ex.Message}");
				if (attempt % 4 == 0)
					StopRunningOptimizer(preserveUserRuntimeHosts: true);
				System.Threading.Thread.Sleep(150);
			}
		}
		throw new IOException("Instalační soubory jsou stále používány jiným procesem.", last);
	}
}
