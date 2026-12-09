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
	private static readonly SolidColorBrush StepSelectedBackground = FreezeBrush(Color.FromArgb(78, 58, 142, 188));
	private static readonly SolidColorBrush StepCompletedBackground = FreezeBrush(Color.FromArgb(56, 38, 108, 128));
	private static readonly SolidColorBrush StepIdleBackground = FreezeBrush(Color.FromArgb(32, 42, 76, 98));
	private static readonly SolidColorBrush StepSelectedBorder = FreezeBrush(Color.FromArgb(160, 126, 211, 245));
	private static readonly SolidColorBrush StepCompletedBorder = FreezeBrush(Color.FromArgb(132, 88, 185, 202));
	private static readonly SolidColorBrush StepIdleBorder = FreezeBrush(Color.FromArgb(96, 112, 158, 188));
	private static readonly SolidColorBrush StepSelectedText = FreezeBrush(Color.FromRgb(245, 240, 250));
	private static readonly SolidColorBrush StepCompletedText = FreezeBrush(Color.FromRgb(104, 224, 158));
	private static readonly SolidColorBrush StepIdleText = FreezeBrush(Color.FromRgb(174, 180, 194));
	private static readonly SolidColorBrush DependencyReady = FreezeBrush(Color.FromRgb(65, 221, 151));
	private static readonly SolidColorBrush DependencyWarning = FreezeBrush(Color.FromRgb(255, 185, 84));
	private static readonly SolidColorBrush DependencyReadyBorder = FreezeBrush(Color.FromArgb(150, 74, 154, 130));
	private static readonly SolidColorBrush DependencyWarningBorder = FreezeBrush(Color.FromArgb(150, 170, 120, 68));

	private static readonly CubicEase IosEase = CreateIosEase();

	private static CubicEase CreateIosEase()
	{
		var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
		if (ease.CanFreeze) ease.Freeze();
		return ease;
	}

	private static SolidColorBrush FreezeBrush(Color color)
	{
		var brush = new SolidColorBrush(color);
		if (brush.CanFreeze) brush.Freeze();
		return brush;
	}

	private static void AnimateDouble(DependencyObject target, DependencyProperty property, double to, int milliseconds)
	{
		var animation = new DoubleAnimation
		{
			To = to,
			Duration = TimeSpan.FromMilliseconds(milliseconds),
			EasingFunction = IosEase,
			FillBehavior = FillBehavior.HoldEnd
		};
		if (target is UIElement ui)
			ui.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
		else if (target is Animatable animatable)
			animatable.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
	}

	private static void AttachIosMotion(FrameworkElement element, double hoverScale = 1.012, double pressedScale = 0.985)
	{
		// Respect Windows "Animation effects" and reduce event handlers/GC
		// allocations entirely when the user chooses reduced motion.
		if (!SystemParameters.ClientAreaAnimation) return;
		if (element.RenderTransform is not ScaleTransform scale)
		{
			scale = new ScaleTransform(1, 1);
			element.RenderTransform = scale;
			element.RenderTransformOrigin = new Point(0.5, 0.5);
		}

		void ScaleTo(double value, int ms)
		{
			AnimateDouble(scale, ScaleTransform.ScaleXProperty, value, ms);
			AnimateDouble(scale, ScaleTransform.ScaleYProperty, value, ms);
		}

		element.MouseEnter += (_, _) => { ScaleTo(hoverScale, 145); AnimateDouble(element, OpacityProperty, 1.0, 120); };
		element.MouseLeave += (_, _) => { ScaleTo(1.0, 170); AnimateDouble(element, OpacityProperty, 0.98, 140); };
		element.PreviewMouseLeftButtonDown += (_, _) => ScaleTo(pressedScale, 90);
		element.PreviewMouseLeftButtonUp += (_, _) => ScaleTo(element.IsMouseOver ? hoverScale : 1.0, 150);
	}

	private void AttachInstallerMotion()
	{
		AttachIosMotion(_close, 1.06, 0.92);
		AttachIosMotion(_minimize, 1.04, 0.94);
		AttachIosMotion(_browse);
		AttachIosMotion(_install, 1.018, 0.975);
		AttachIosMotion(_cancelButton);
		AttachIosMotion(_runButton, 1.018, 0.975);
		AttachIosMotion(_openFolderButton);
		AttachIosMotion(_finishCloseButton);
		AttachIosMotion(_desktop, 1.008, 0.985);
		AttachIosMotion(_launch, 1.008, 0.985);

		// Avoid hover-triggered layout/animation work on large glass panels.
		// Only real interactive controls receive lightweight one-shot motion.
	}

	private void AnimateInstallerIn()
	{
		if (!SystemParameters.ClientAreaAnimation) return;
		// A single lightweight entrance transform avoids repainting multiple
		// translucent panels independently inside the layered WPF window.
		_ui.Opacity = 0.97;
		var translate = new TranslateTransform(0, 4);
		_ui.RenderTransform = translate;
		AnimateDouble(_ui, OpacityProperty, 1.0, 145);
		AnimateDouble(translate, TranslateTransform.YProperty, 0, 175);
	}
}
