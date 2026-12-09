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
	[StructLayout(LayoutKind.Sequential)]
	private struct Margins
	{
		public int Left;
		public int Right;
		public int Top;
		public int Bottom;
	}

	[DllImport("dwmapi.dll")]
	private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

	[StructLayout(LayoutKind.Sequential)]
	private struct AccentPolicy
	{
		public int AccentState;
		public int AccentFlags;
		public int GradientColor;
		public int AnimationId;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct WindowCompositionAttributeData
	{
		public int Attribute;
		public IntPtr Data;
		public int SizeOfData;
	}

	[DllImport("user32.dll")]
	private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

	private static bool TryEnableAcrylicFallback(IntPtr hwnd)
	{
		const int WCA_ACCENT_POLICY = 19;
		const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;
		var policy = new AccentPolicy
		{
			AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
			AccentFlags = 2,
			// AABBGGRR: low-alpha cool blue. The acrylic should reveal the desktop instead of
			// reading as an opaque charcoal sheet when WPF layers over the DWM backdrop.
			// AABBGGRR: electric azure tint at low alpha; never desaturated beige-gray.
			GradientColor = unchecked((int)0x14ED880B),
			AnimationId = 0
		};

		IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf<AccentPolicy>());
		try
		{
			Marshal.StructureToPtr(policy, ptr, false);
			var data = new WindowCompositionAttributeData
			{
				Attribute = WCA_ACCENT_POLICY,
				Data = ptr,
				SizeOfData = Marshal.SizeOf<AccentPolicy>()
			};
			return SetWindowCompositionAttribute(hwnd, ref data) != 0;
		}
		finally
		{
			Marshal.FreeHGlobal(ptr);
		}
	}

	// Verified on the user's Windows 11 with a real screen capture: DWM
	// transient backdrop returned S_OK but rendered as a flat gray WPF sheet.
	// AccentPolicy acrylic instead showed the wallpaper through the window.
	// Never layer both and never force glass when High Contrast is enabled.
	internal static bool ShouldPreferAcrylic(bool highContrast) => !highContrast;
	internal static bool ShouldUseDwmFallback(bool acrylicApplied, bool highContrast) =>
		!acrylicApplied && !highContrast;

	private void TryEnableGlassBackdrop()
	{
		try
		{
			var helper = new WindowInteropHelper(this);
			IntPtr hwnd = helper.Handle;
			if (hwnd == IntPtr.Zero) return;

			if (HwndSource.FromHwnd(hwnd) is HwndSource source && source.CompositionTarget != null)
				source.CompositionTarget.BackgroundColor = Colors.Transparent;

			var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
			_ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

			const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
			const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
			const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
			int enabled = 1;
			int round = 2;
			_ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref enabled, sizeof(int));
			_ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
			// The actual host screenshot showed AccentPolicy acrylic is visibly
			// translucent, while the successful DWM backdrop looked opaque.
			int noBackdrop = 0;
			_ = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref noBackdrop, sizeof(int));
			bool acrylicApplied = false;
			if (ShouldPreferAcrylic(SystemParameters.HighContrast))
			{
				try { acrylicApplied = TryEnableAcrylicFallback(hwnd); }
				catch (Exception) { acrylicApplied = false; }
			}
			if (ShouldUseDwmFallback(acrylicApplied, SystemParameters.HighContrast))
			{
				int transientWindowBackdrop = 3;
				_ = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE,
					ref transientWindowBackdrop, sizeof(int));
			}
		}
		catch
		{
			// The translucent XAML fallback stays active on systems without the Windows 11 backdrop API.
		}
	}
}
