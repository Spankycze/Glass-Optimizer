using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private (bool Handled, Windows.Foundation.Point FromOrigin, Windows.Foundation.Point ToOrigin) AnimateSidebarOriginsPhase(Button previous, Button current)
    {
            var fromOrigin = previous.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(0, 0));
            var toOrigin = current.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(0, 0));
            if (Math.Abs(toOrigin.Y - fromOrigin.Y) < 2)
                return (true, fromOrigin, toOrigin);
        return (false, fromOrigin, toOrigin);
    }

    private long AnimateSidebarLensPhase(Button current, Windows.Foundation.Point fromOrigin)
    {
            if (_sidebarLiquidLens == null || !ReferenceEquals(_sidebarLiquidLens.Parent, RootGrid))
            {
                var sheenBrush = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0.2, 0),
                    EndPoint = new Windows.Foundation.Point(0.8, 1)
                };
                sheenBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(62, 168, 224, 255), Offset = 0 });
                sheenBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(24, 62, 146, 212), Offset = 0.55 });
                sheenBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(14, 24, 72, 122), Offset = 1 });

                _sidebarLiquidLens = new Border
                {
                    IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    CornerRadius = new CornerRadius(_darkTheme ? 20 : 16),
                    BorderThickness = new Thickness(1),
                    Background = sheenBrush,
                    BorderBrush = BuildLiquidFresnelRimBrush(
                        Windows.UI.Color.FromArgb(196, 214, 244, 255),
                        Windows.UI.Color.FromArgb(98, 108, 198, 255),
                        Windows.UI.Color.FromArgb(46, 46, 124, 196)),
                    Visibility = Visibility.Collapsed
                };
                Canvas.SetZIndex(_sidebarLiquidLens, 41);
                ElementCompositionPreview.SetIsTranslationEnabled(_sidebarLiquidLens, true);
                RootGrid.Children.Add(_sidebarLiquidLens);
            }

            long gen = ++_sidebarLiquidGlideGen;
            var lens = _sidebarLiquidLens;
            lens.CornerRadius = new CornerRadius(_darkTheme ? 20 : 16);
            lens.Width = Math.Max(40, current.ActualWidth);
            lens.Height = Math.Max(32, current.ActualHeight);
            lens.Visibility = Visibility.Visible;

            var visual = ElementCompositionPreview.GetElementVisual(lens);
            visual.StopAnimation("Translation");
            visual.StopAnimation("Scale");
            visual.StopAnimation("Opacity");
            visual.CenterPoint = new Vector3((float)(lens.Width / 2), (float)(lens.Height / 2), 0);
            visual.Properties.InsertVector3("Translation", new Vector3((float)fromOrigin.X, (float)fromOrigin.Y, 0));
            visual.Scale = new Vector3(1.03f, 0.94f, 1f);
            visual.Opacity = 0.92f;
        return gen;
    }

    private void AnimateSidebarMotionPhase(long gen, Windows.Foundation.Point fromOrigin, Windows.Foundation.Point toOrigin)
    {
        var lens = _sidebarLiquidLens!;
        var visual = ElementCompositionPreview.GetElementVisual(lens);
        var compositor = visual.Compositor;
            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            try
            {
                batch.Completed += (sender, _) =>
                {
                    if (_sidebarLiquidGlideGen == gen && _sidebarLiquidLens != null)
                        _sidebarLiquidLens.Visibility = Visibility.Collapsed;
                    (sender as CompositionScopedBatch)?.Dispose();
                };

                var glide = CreateLiquidSpringAnimation(
                    compositor,
                    new Vector3((float)toOrigin.X, (float)toOrigin.Y, 0),
                    dampingRatio: 0.78f,
                    periodMs: 42);
                visual.StartAnimation("Translation", glide);

                var morph = CreateLiquidSpringAnimation(
                    compositor,
                    Vector3.One,
                    dampingRatio: 0.68f,
                    periodMs: 40);
                visual.StartAnimation("Scale", morph);

                var ease = CreateIosEase(compositor);
                var fade = compositor.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0f, 0.92f);
                fade.InsertKeyFrame(0.55f, 0.72f, ease);
                fade.InsertKeyFrame(1f, 0f, ease);
                fade.Duration = TimeSpan.FromMilliseconds(240);
                visual.StartAnimation("Opacity", fade);

                batch.End();
            }
            catch
            {
                batch.Dispose();
                throw;
            }
    }
}

