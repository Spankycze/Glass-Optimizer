using System;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using WinRT.Interop;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void UpdateHeroDragRegionsPhase(double scale, int width, int barHeight, bool overview, int heroHeight, int sidebar)
    {
        try
        {
            var appWindow = _cachedCaptionAppWindow ??
                AppWindow.GetFromWindowId(
                    Microsoft.UI.Win32Interop.GetWindowIdFromWindow(
                        WindowNative.GetWindowHandle(this)));
            _cachedCaptionAppWindow = appWindow;
            var titleBar = _cachedCaptionTitleBar ?? appWindow.TitleBar;
            _cachedCaptionTitleBar = titleBar;
            // Keep the three Windows caption buttons (and their Snap Layout
            // hover hit testing) outside the titlebar drag region. Native
            // inset can change independently of client geometry/DPI.
            int captionButtons = Math.Max(
                (int)Math.Ceiling(AppTitleBar.Padding.Right * scale),
                titleBar.RightInset);
            var signature = (width, barHeight, heroHeight, sidebar, captionButtons, overview);
            if (_heroDragSignature == signature) return;

            var regions = BuildHeaderDragRectangles(
                width, barHeight, heroHeight, sidebar, captionButtons);
            var pointerSource = _cachedHeroDragPointerSource;
            if (pointerSource == null)
            {
                pointerSource = InputNonClientPointerSource.GetForWindowId(appWindow.Id);
                _cachedHeroDragPointerSource = pointerSource;
                _heroDragPointerSourceAcquireCount++;
            }
            pointerSource.SetRegionRects(NonClientRegionKind.Caption, regions);
            ApplyTopUpdaterPassthroughRects(pointerSource, scale);
            _heroDragSignature = signature;
        }
        catch (Exception ex)
        {
            // A platform-specific failure must not remove the original
            // SetTitleBar behavior. Retry after the next real layout change.
            _heroDragSignature = null;
            _cachedHeroDragPointerSource = null;
            SpankyhoOptimizer.Services.LogService.Error(
                "window", "Extended Overview caption region not available", ex);
        }
    }
}
