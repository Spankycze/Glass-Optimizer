using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SpankyhoOptimizer.ModernSetup;

internal sealed partial class InstallerWindow : Window
{
	private bool TryLaunchInstalledApp()
	{
		try
		{
			if (string.IsNullOrWhiteSpace(_installedTarget))
				throw new InvalidOperationException("Cílová instalace není připravená.");
			string exe = Path.Combine(_installedTarget, "SpankyhoOptimizer.exe");
			if (!File.Exists(exe))
				throw new FileNotFoundException("SpankyhoOptimizer.exe nebyl po instalaci nalezen.", exe);

			using Process? process = Process.Start(new ProcessStartInfo(exe)
			{
				WorkingDirectory = _installedTarget,
				UseShellExecute = true
			});
			if (process == null)
                throw new InvalidOperationException("Glass Optimizer se nepodařilo spustit.");

            AppendLiveLog($"Glass Optimizer spuštěn • PID {process.Id}.");
			return true;
		}
		catch (Exception ex)
		{
			Program.Log("LAUNCH ERROR " + ex);
			AppendLiveLog("CHYBA SPUŠTĚNÍ: " + ex.Message);
			_footerHint.Text = "Instalace je hotová • aplikaci se nepodařilo spustit";
			ShowError(ex, _installedTarget ?? string.Empty, false);
			return false;
		}
	}

	private void OpenInstalledFolder()
	{
		if (string.IsNullOrWhiteSpace(_installedTarget) || !Directory.Exists(_installedTarget)) return;
		try
		{
			string explorerExe = Path.Combine(
				Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
			using Process? _ = Process.Start(new ProcessStartInfo(explorerExe, "\"" + _installedTarget + "\"") { UseShellExecute = true });
		}
		catch (Exception ex)
		{
			Program.Log("OPEN FOLDER ERROR " + ex);
		}
	}

	private void OnClosing(object? sender, CancelEventArgs e)
	{
		if (_busy)
		{
			e.Cancel = true;
		}
	}

	private void BrowseClick(object? sender, RoutedEventArgs e)
	{
		OpenFolderDialog openFolderDialog = new OpenFolderDialog
		{
            Title = "Vyber složku pro Glass Optimizer",
			InitialDirectory = (Directory.Exists(_path.Text) ? _path.Text : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
		};
		if (openFolderDialog.ShowDialog(this) == true)
		{
			string folderName = openFolderDialog.FolderName;
			_path.Text = (string.Equals(Path.GetFileName(folderName), "Spankyho Optimizer", StringComparison.OrdinalIgnoreCase) ? folderName : Path.Combine(folderName, "Spankyho Optimizer"));
		}
	}

	private async void InstallClick(object? sender, RoutedEventArgs e) => await RunInstallAsync();
}
