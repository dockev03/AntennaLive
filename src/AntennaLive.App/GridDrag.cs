using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace AntennaLive.App;

internal static class GridDrag
{
    public static bool PastThreshold(Point origin, Point position) =>
        Math.Abs(position.X - origin.X) >= SystemParameters.MinimumHorizontalDragDistance ||
        Math.Abs(position.Y - origin.Y) >= SystemParameters.MinimumVerticalDragDistance;

    public static DataGridCell? Cell(DataGrid grid, object? source) =>
        Ancestor<DataGridCell>(grid, source);

    public static T? Ancestor<T>(DataGrid grid, object? source) where T : DependencyObject
    {
        var element = source as DependencyObject;
        while (element is not null && element != grid)
        {
            if (element is T result)
                return result;
            element = element is Visual or Visual3D ? VisualTreeHelper.GetParent(element) :
                LogicalTreeHelper.GetParent(element);
        }
        return null;
    }

    public static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer)
                return viewer;
            if (FindScrollViewer(child) is { } nested)
                return nested;
        }
        return null;
    }

    /// <summary>
    /// Touche une ligne : un appui sélectionne, un glissement vertical immédiat fait défiler la liste, un appui maintenu
    /// (ou un geste horizontal) lance le glisser-déposer (PER-02). Le défilement est pris en charge ici, car la capture du
    /// doigt par la liste empêche celui de WPF.
    /// </summary>
    public static void EnableTouch<T>(DataGrid grid, Func<object, T?> getRow, Action<T, Point> drop) where T : class
    {
        VirtualizingPanel.SetScrollUnit(grid, ScrollUnit.Pixel);
        TouchDevice? device = null;
        T? row = null;
        var tracker = new TouchGestureTracker();
        Point origin = default;
        double startOffset = 0;
        ScrollViewer? viewer = null;
        static TimeSpan Now() => TimeSpan.FromMilliseconds(Environment.TickCount64);

        grid.PreviewTouchDown += (_, e) =>
        {
            if (device is not null || getRow(e.OriginalSource) is not { } target || !e.TouchDevice.Capture(grid))
                return;
            device = e.TouchDevice;
            row = target;
            origin = e.GetTouchPoint(grid).Position;
            viewer = FindScrollViewer(grid);
            startOffset = viewer?.VerticalOffset ?? 0;
            tracker.Down(origin, Now());
            grid.SelectedItem = row;
            e.Handled = true;
        };
        grid.PreviewTouchMove += (_, e) =>
        {
            if (e.TouchDevice != device)
                return;
            var position = e.GetTouchPoint(grid).Position;
            if (tracker.Move(position, Now()) == TouchGestureKind.Pan)
                viewer?.ScrollToVerticalOffset(startOffset - (position.Y - origin.Y));
            e.Handled = true;
        };
        grid.PreviewTouchUp += (_, e) =>
        {
            if (e.TouchDevice != device || row is not { } target)
                return;
            var position = e.GetTouchPoint(grid).Position;
            bool dragged = tracker.Move(position, Now()) == TouchGestureKind.Drag;
            device = null;
            row = null;
            tracker.Up();
            e.TouchDevice.Capture(null);
            e.Handled = true;
            if (dragged)
                drop(target, grid.PointToScreen(position));
        };
        grid.LostTouchCapture += (_, e) =>
        {
            if (e.TouchDevice != device)
                return;
            device = null;
            row = null;
            tracker.Cancel();
        };
    }
}
