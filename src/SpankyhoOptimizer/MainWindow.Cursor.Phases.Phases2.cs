using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildCursorShellPhase(CursorPageState state)
    {
        state.ActivePreviewRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        state.StatusText = new TextBlock
        {
            Text = _cursorStatusText,
            FontSize = 11.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        state.Body.Children.Add(state.ActivePackText);
        state.Body.Children.Add(state.ActivePreviewRow);
        state.Body.Children.Add(state.StatusText);
        state.Body.Children.Add(new TextBlock
        {
            Text = "Zeleně označené packy jsou animované a jsou seřazené nahoře.",
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
    }
}
