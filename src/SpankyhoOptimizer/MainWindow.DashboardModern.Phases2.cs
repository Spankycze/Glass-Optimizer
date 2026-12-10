using System;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Grid BuildDashboardMetricGridPhase(Grid grid, int currentColumns, params FrameworkElement[] tiles)
    {
        void Arrange(int columns)
        {
            columns = Math.Min(Math.Max(1, tiles.Length), columns);
            if (columns == currentColumns) return;
            currentColumns = columns;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition());
            int rows = (tiles.Length + columns - 1) / columns;
            for (int i = 0; i < rows; i++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < tiles.Length; i++)
            {
                Grid.SetColumn(tiles[i], i % columns);
                Grid.SetRow(tiles[i], i / columns);
            }
        }

        Arrange(Math.Min(4, Math.Max(1, tiles.Length)));
        grid.SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width;
            if (width <= 0) return;
            int columns = width < 480 ? 2 : width < 760 ? 3 : 4;
            // Four equal cards look better as two balanced rows than 3 + 1.
            if (tiles.Length == 4 && columns == 3) columns = 2;
            Arrange(columns);
        };
        return grid;
    }
}
