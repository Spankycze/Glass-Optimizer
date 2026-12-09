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
	private int _lastProgressValue = -1;
	private string _lastProgressPhase = string.Empty;
	private string _lastProgressStatus = string.Empty;
	private readonly object _pendingProgressLock = new();
	private bool _progressDispatchQueued;
	private long _progressRevision;
	private int _queuedProgressValue;
	private string _queuedProgressPhase = string.Empty;
	private string _queuedProgressStatus = string.Empty;
	private long _queuedProgressRevision;
	private int _queuedProgressAttempt = -1;
	// Count dispatcher posts in isolated UI tests, not incoming file callbacks.
	private int _progressDispatchScheduledCount;

	private void SetProgress(int value, string phase, string status) =>
		SetProgressCore(value, phase, status, attempt: -1);

	private void SetInstallProgress(int value, string phase, string status, int attempt) =>
		SetProgressCore(value, phase, status, attempt);

	private void SetProgressCore(int value, string phase, string status, int attempt)
	{
		if (attempt >= 0 &&
			(attempt != System.Threading.Volatile.Read(ref _attemptGeneration) || _windowClosed))
			return;
		int clamped = Math.Clamp(value, 0, 100);
		long revision = System.Threading.Interlocked.Increment(ref _progressRevision);
		if (Dispatcher.CheckAccess())
		{
			if (attempt < 0 || (_busy && attempt == _attemptGeneration))
				ApplyProgress(clamped, phase, status);
			return;
		}
		lock (_pendingProgressLock)
		{
			if (revision < _queuedProgressRevision) return; // concurrent producer completed out of order
			_queuedProgressValue = clamped;
			_queuedProgressPhase = phase;
			_queuedProgressStatus = status;
			_queuedProgressRevision = revision;
			_queuedProgressAttempt = attempt;
			if (_progressDispatchQueued) return;
			_progressDispatchQueued = true;
		}
		// Thousands of streamed file updates result in only one pending
		// dispatcher callback. Never schedule per-file work on the UI thread.
		System.Threading.Interlocked.Increment(ref _progressDispatchScheduledCount);
		_ = Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
		{
			int latest, latestAttempt;
			string latestPhase, latestStatus;
			long latestRevision;
			lock (_pendingProgressLock)
			{
				latest = _queuedProgressValue;
				latestPhase = _queuedProgressPhase;
				latestStatus = _queuedProgressStatus;
				latestRevision = _queuedProgressRevision;
				latestAttempt = _queuedProgressAttempt;
				_progressDispatchQueued = false;
			}
			if (!_windowClosed &&
				latestRevision == System.Threading.Interlocked.Read(ref _progressRevision) &&
				(latestAttempt < 0 || (_busy && latestAttempt == _attemptGeneration)))
				ApplyProgress(latest, latestPhase, latestStatus);
		}));
	}

	private void ApplyProgress(int clamped, string phase, string status)
	{
		if (clamped == _lastProgressValue &&
			string.Equals(phase, _lastProgressPhase, StringComparison.Ordinal) &&
			string.Equals(status, _lastProgressStatus, StringComparison.Ordinal)) return;
		_lastProgressValue = clamped;
		_lastProgressPhase = phase;
		_lastProgressStatus = status;
		_progressArea.Visibility = Visibility.Visible;
		bool showProgressStage = clamped > 0 ||
			(!string.Equals(phase, "PŘIPRAVENO", StringComparison.Ordinal) &&
			 !string.Equals(phase, "CHYBA", StringComparison.Ordinal));
		var installCard = Find<FrameworkElement>("InstallCard");
		installCard.Opacity = showProgressStage ? 0.0 : 1.0;
		installCard.IsHitTestVisible = !showProgressStage;
		_readySection.Opacity = showProgressStage ? 0.0 : 1.0;
		_readySection.IsHitTestVisible = !showProgressStage;
		_efficiencyCard.Opacity = showProgressStage ? 1.0 : 0.0;
		_efficiencyCard.IsHitTestVisible = showProgressStage;
		if (_ui.FindName("ProgressLogoBadge") is FrameworkElement progressLogo)
			progressLogo.Opacity = Math.Clamp(0.32 + (0.68 * (clamped / 100.0)), 0.32, 1.0);
		if (showProgressStage && clamped < 100)
		{
			_install.Visibility = Visibility.Collapsed;
			_cancelButton.Visibility = Visibility.Collapsed;
		}
		else if (!showProgressStage)
		{
			_install.Visibility = Visibility.Visible;
			_cancelButton.Visibility = Visibility.Visible;
		}
		// The reported percent is authoritative. Animate only the short visible
		// transition toward that value; never run a fake progress timer or
		// delay the final 100% completion and error/reset states.
		double prior = _progress.Value;
		_progress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
		_progress.Value = clamped;
		if (SystemParameters.ClientAreaAnimation && clamped > prior && clamped < 100)
		{
			var transition = new DoubleAnimation
			{
				From = prior,
				To = clamped,
				Duration = TimeSpan.FromMilliseconds(170),
				EasingFunction = IosEase,
				FillBehavior = FillBehavior.Stop
			};
			_progress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty,
				transition, HandoffBehavior.SnapshotAndReplace);
		}
		_progressPercent.Text = clamped.ToString(System.Globalization.CultureInfo.InvariantCulture) + " %";
		_phase.Text = phase;
		_status.Text = status;
	}
}
