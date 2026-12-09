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
	private readonly FrameworkElement _ui;

	private readonly TextBox _path;

	private readonly CheckBox _desktop;

	private readonly CheckBox _launch;

	private readonly ProgressBar _progress;

	private readonly TextBlock _status;

	private readonly TextBlock _phase;

	private readonly Button _install;

	private readonly Button _browse;

	private readonly Button _close;
	private readonly Button _minimize;
	private readonly TextBlock _progressPercent;

	private readonly Border _dotNetCard;

	private readonly Border _winAppCard;

	private readonly Border _dotNetDot;

	private readonly Border _winAppDot;

	private readonly TextBlock _dotNetState;

	private readonly TextBlock _winAppState;

	private readonly TextBox _liveLog;

	private readonly Border _stepInstall;

	private readonly Border _stepComponents;

	private readonly Border _stepDone;

	private readonly TextBlock _stepInstallText;

	private readonly TextBlock _stepComponentsText;

	private readonly TextBlock _stepDoneText;

	private readonly StackPanel _finalActions;

	private readonly Button _runButton;

	private readonly Button _openFolderButton;

	private readonly Button _finishCloseButton;

	private readonly TextBlock _footerHint;

	private readonly Button _cancelButton;

	private readonly FrameworkElement _progressArea;

	private readonly FrameworkElement _readySection;

	private readonly Border _efficiencyCard;


	private string? _installedTarget;

	private bool _busy;
	private readonly Queue<string> _liveLogLines = new(40);









	private void Ui(Action action, DispatcherPriority priority = DispatcherPriority.Background)
	{
		if (base.Dispatcher.CheckAccess()) action();
		else _ = base.Dispatcher.BeginInvoke(priority, action);
	}

	// Unit-testable, monotone "fit only" policy with enough reserved space
	// for Windows borders, taskbar and potential remote-desktop work areas.
	internal static double ComputeCompactWindowScale(double availableWidth, double availableHeight)
	{
		if (!double.IsFinite(availableWidth) || !double.IsFinite(availableHeight) ||
			availableWidth <= 0 || availableHeight <= 0) return 1;
		return Math.Clamp(Math.Min((availableWidth - 24) / 712.0, (availableHeight - 24) / 486.0),
			0.50, 1.0);
	}

	internal InstallerWindow()
	{
		base.Title = $"Glass Optimizer V{Program.DisplayVersion} Setup";
		// Keep the 712x486 layout but shrink proportionally if a small laptop
		// display, elevated DPI, or constrained remote desktop cannot fit it.
		// Never enlarge: oversized installer windows were a frequent regression.
		double fit = ComputeCompactWindowScale(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
		base.Width = 712.0 * fit;
		base.Height = 486.0 * fit;
		base.ResizeMode = ResizeMode.NoResize;
		base.WindowStartupLocation = WindowStartupLocation.CenterScreen;
		base.WindowStyle = WindowStyle.None;
		// Retain per-pixel alpha for clean rounded HWND corners; the visible
		// installer content is now dark and readable, not see-through wallpaper.
		base.AllowsTransparency = true;
		base.Background = Brushes.Transparent;
		base.UseLayoutRounding = true;
		base.SnapsToDevicePixels = true;
		// AccentPolicy/DWM acrylic do not reliably compose with a layered WPF
		// window. Do not stack incompatible backdrops over real per-pixel alpha.
		if (!base.AllowsTransparency)
			base.SourceInitialized += (_, _) => TryEnableGlassBackdrop();
		_ui = Program.LoadUi();
		if (fit < 1.0)
			_ui.LayoutTransform = new ScaleTransform(fit, fit);
		base.Content = _ui;
		_path = Find<TextBox>("InstallPath");
		_desktop = Find<CheckBox>("DesktopShortcut");
		_launch = Find<CheckBox>("LaunchAfter");
		_progress = Find<ProgressBar>("InstallProgress");
		_status = Find<TextBlock>("StatusText");
		_phase = Find<TextBlock>("PhaseText");
		_install = Find<Button>("InstallButton");
		_browse = Find<Button>("BrowseButton");
		_close = Find<Button>("CloseButton");
		_minimize = Find<Button>("MinimizeButton");
		_progressPercent = Find<TextBlock>("ProgressPercent");
		_dotNetCard = Find<Border>("DotNetCard");
		_winAppCard = Find<Border>("WinAppCard");
		_dotNetDot = Find<Border>("DotNetDot");
		_winAppDot = Find<Border>("WinAppDot");
		_dotNetState = Find<TextBlock>("DotNetState");
		_winAppState = Find<TextBlock>("WinAppState");
		_liveLog = Find<TextBox>("LiveLog");
		_stepInstall = Find<Border>("StepInstall");
		_stepComponents = Find<Border>("StepComponents");
		_stepDone = Find<Border>("StepDone");
		_stepInstallText = Find<TextBlock>("StepInstallText");
		_stepComponentsText = Find<TextBlock>("StepComponentsText");
		_stepDoneText = Find<TextBlock>("StepDoneText");
		_finalActions = Find<StackPanel>("FinalActions");
		_runButton = Find<Button>("RunButton");
		_openFolderButton = Find<Button>("OpenFolderButton");
		_finishCloseButton = Find<Button>("FinishCloseButton");
		_footerHint = Find<TextBlock>("FooterHint");
		_cancelButton = Find<Button>("CancelButton");
		_progressArea = Find<FrameworkElement>("ProgressArea");
		_readySection = Find<FrameworkElement>("ReadySection");
		_efficiencyCard = Find<Border>("EfficiencyCard");
		_path.Text = Program.DefaultDirectory;
		_desktop.IsChecked = true;
		_launch.IsChecked = true;
		_close.Click += delegate
		{
			if (!_busy)
			{
				Close();
			}
		};
		_minimize.Click += (_, _) => WindowState = WindowState.Minimized;
		_browse.Click += BrowseClick;
		_install.Click += InstallClick;
		_cancelButton.Click += delegate { if (!_busy) Close(); };
		// The progress region is a fixed-size part of the layout in every phase.
		// Never add another row during installation (avoids overflow/scrollbars).
		_progressArea.Visibility = Visibility.Visible;
		AttachInstallerMotion();
		_runButton.Click += delegate
		{
			if (TryLaunchInstalledApp())
				Close();
		};
		_openFolderButton.Click += delegate { OpenInstalledFolder(); };
		_finishCloseButton.Click += delegate { if (!_busy) Close(); };
		AppendLiveLog("Setup V" + Program.DisplayVersion + " připraven.");
		SetStepState(0);
		Find<FrameworkElement>("DragArea").MouseLeftButtonDown += (_, e) =>
		{
			if (e.LeftButton != MouseButtonState.Pressed ||
				!CanDragFromCaption(e.OriginalSource as DependencyObject)) return;
			try { DragMove(); }
			catch (InvalidOperationException) { } // window may be closing mid-drag
		};
		PreviewKeyDown += (_, e) =>
		{
			if (e.Handled || e.Key != Key.Escape || _busy ||
				Find<Grid>("ErrorOverlay").Visibility == Visibility.Visible) return;
			e.Handled = true;
			Close();
		};
		base.Loaded += delegate
		{
			AnimateInstallerIn();
			base.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
			{
				RefreshDependencies();
			}));
		};
		InitializeErrorSurface();
		base.Closing += OnClosing;
	}

	// Bubble events from Close/Minimize were previously dragging the entire
	// frameless window and could swallow button clicks. Only true caption
	// surfaces may start a window drag.
	private static bool CanDragFromCaption(DependencyObject? source)
	{
		for (var current = source; current != null; current = VisualTreeHelper.GetParent(current))
		{
			if (current is System.Windows.Controls.Primitives.ButtonBase ||
				current is TextBox) return false;
		}
		return source != null;
	}


	private T Find<T>(string name) where T : FrameworkElement
	{
		return (_ui.FindName(name) as T) ?? throw new InvalidOperationException("Prvek instalátoru nebyl nalezen: " + name);
	}

	private void AppendLiveLog(string text)
	{
		Program.Log(text);
		Ui(() =>
		{
			string line = DateTime.Now.ToString("HH:mm:ss") + "  " + text;
			if (_liveLogLines.Count == 40) _liveLogLines.Dequeue();
			_liveLogLines.Enqueue(line);
			if (!_liveLog.IsVisible) return;
			_liveLog.Text = string.Join(Environment.NewLine, _liveLogLines);
			_liveLog.CaretIndex = _liveLog.Text.Length;
			_liveLog.ScrollToEnd();
		});
	}

	private void SetStepState(int active)
	{
		Ui(() =>
		{
			Border[] borders = { _stepInstall, _stepComponents, _stepDone };
			TextBlock[] labels = { _stepInstallText, _stepComponentsText, _stepDoneText };
			for (int i = 0; i < borders.Length; i++)
			{
				bool selected = i == active;
				bool completed = i < active;
				borders[i].Background = selected ? StepSelectedBackground : completed ? StepCompletedBackground : StepIdleBackground;
				borders[i].BorderBrush = selected ? StepSelectedBorder : completed ? StepCompletedBorder : StepIdleBorder;
				labels[i].Foreground = selected ? StepSelectedText : completed ? StepCompletedText : StepIdleText;
			}
		});
	}








	// Only reports belonging to the current installation may update UI. The
	// generation is checked again when the coalesced dispatcher work actually
	// executes, so an in-flight worker callback cannot overwrite success/retry.




}
