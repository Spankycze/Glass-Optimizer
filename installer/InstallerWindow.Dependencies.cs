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
	private void RefreshDependencies()
	{
		bool dotnet = Program.HasRequiredDotNet(out string? installedRuntime);
		bool webview = InstallerPrerequisites.HasWebView2(out string? webviewVersion);
		SetDependency(_dotNetCard, _dotNetDot, _dotNetState, dotnet,
			dotnet ? Program.RequiredRuntimeLabel + ": " + installedRuntime :
				Program.RequiredRuntimeLabel + " se doinstaluje");
		SetDependency(_winAppCard, _winAppDot, _winAppState, ready: true,
			"Windows App SDK: součástí aplikace");
		AppendLiveLog(dotnet ? Program.RequiredRuntimeLabel + " připraven: " + installedRuntime :
			Program.RequiredRuntimeLabel + " bude doinstalován, pokud chybí.");
		AppendLiveLog(webview ? "WebView2 připraven: " + webviewVersion :
			"Microsoft WebView2 bude doinstalován, pokud chybí.");
		AppendLiveLog("Windows App SDK je součástí instalovaného balíčku.");
	}

	private static void SetDependency(Border card, Border dot, TextBlock text, bool ready, string state)
	{
		SolidColorBrush color = ready ? DependencyReady : DependencyWarning;
		dot.Background = color;
		text.Foreground = color;
		text.Text = state;
		card.BorderBrush = ready ? DependencyReadyBorder : DependencyWarningBorder;
	}

	private async Task EnsurePrerequisites()
	{
		AppendLiveLog("Kontroluji " + Program.RequiredRuntimeLabel + ", Microsoft WebView2 a Windows App SDK.");
		await Program.EnsureRuntimePrerequisitesAsync(
			(percentage, message) => SetProgress(percentage, "ZÁVISLOSTI", message),
			(kind, message) =>
			{
				AppendLiveLog(message);
				switch (kind)
				{
					case "dotnet":
						SetDependency(_dotNetCard, _dotNetDot, _dotNetState,
							message.StartsWith(Program.RequiredRuntimeLabel + ":", StringComparison.Ordinal), message);
						break;
					case "webview2":
						break;
				}
			});
		SetDependency(_winAppCard, _winAppDot, _winAppState, ready: true,
			"Windows App SDK: součástí aplikace");
		SetProgress(51, "SYSTÉM PŘIPRAVEN", "Všechny požadované součásti jsou připravené.");
	}
}
