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

    public static void EnableTouch<T>(DataGrid grid, Func<object, T?> getRow, Action<T, Point> drop) where T : class
    {
        TouchDevice? device = null;
        T? row = null;
        Point origin = default;
        bool moved = false;
        grid.PreviewTouchDown += (_, e) =>
        {
            if (device is not null || getRow(e.OriginalSource) is not { } target || !e.TouchDevice.Capture(grid))
                return;
            device = e.TouchDevice;
            row = target;
            origin = e.GetTouchPoint(grid).Position;
            moved = false;
            grid.SelectedItem = row;
            e.Handled = true;
        };
        grid.PreviewTouchMove += (_, e) =>
        {
            if (e.TouchDevice != device)
                return;
            moved |= PastThreshold(origin, e.GetTouchPoint(grid).Position);
            e.Handled = true;
        };
        grid.PreviewTouchUp += (_, e) =>
        {
            if (e.TouchDevice != device || row is not { } target)
                return;
            Point position = e.GetTouchPoint(grid).Position;
            bool dragged = moved || PastThreshold(origin, position);
            device = null;
            row = null;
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
        };
    }
}
