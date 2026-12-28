using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Contrôles modernes (PER-14) : les gabarits se construisent dans les trois apparences et gardent les cibles de PER-02.</summary>
[Collection(RealWindowCollection.Name)]
public sealed class ControlStylesTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("Theme.Light.xaml")]
    [InlineData("Theme.HighContrast.xaml")]
    public void FieldsExposeTheirPartsAndStayTouchSized(string? palette) => OnStaThread(() =>
    {
        var host = Host(palette);
        var text = Add(host, new TextBox { Text = "x" });
        var password = Add(host, new PasswordBox());
        var combo = Add(host, new ComboBox { ItemsSource = new[] { "Premier", "Second" }, SelectedIndex = 0 });
        var date = Add(host, new DatePicker());
        Arrange(host);

        Assert.NotNull(text.Template.FindName("PART_ContentHost", text));
        Assert.NotNull(password.Template.FindName("PART_ContentHost", password));
        Assert.NotNull(combo.Template.FindName("PART_Popup", combo));
        Assert.NotNull(date.Template.FindName("PART_Popup", date));
        var dateButton = Assert.IsType<Button>(date.Template.FindName("PART_Button", date));
        foreach (FrameworkElement control in new FrameworkElement[] { text, password, combo, date, dateButton })
            Assert.True(control.ActualHeight >= TouchTargets.Minimum, control.GetType().Name);
        Assert.True(dateButton.ActualWidth >= TouchTargets.Minimum);
        Assert.Same(host.FindResource("SurfaceBrush"), text.Background);
    });

    [Theory]
    [InlineData(Orientation.Vertical)]
    [InlineData(Orientation.Horizontal)]
    public void ScrollBarsAreThinWithAThumbThatCanBeGrabbed(Orientation orientation) => OnStaThread(() =>
    {
        var host = Host(null);
        bool vertical = orientation == Orientation.Vertical;
        var bar = Add(host, new ScrollBar { Orientation = orientation, Maximum = 100_000, ViewportSize = 10 });
        if (vertical)
            bar.Height = 400;
        else
            bar.Width = 400;
        Arrange(host);

        var track = Assert.IsType<Track>(bar.Template.FindName("PART_Track", bar));
        Assert.Equal(14, vertical ? bar.ActualWidth : bar.ActualHeight);
        Assert.True((vertical ? track.Thumb.ActualHeight : track.Thumb.ActualWidth) >= TouchTargets.Minimum);
        Assert.Equal(vertical, track.IsDirectionReversed);
    });

    [Fact]
    public void MenusAndCalendarDaysStayTouchSized() => OnStaThread(() =>
    {
        var host = Host(null);
        var menu = Add(host, new StackPanel());
        var item = Add(menu, new MenuItem { Header = "Élément", IsChecked = true });
        var calendar = Add(host, new Calendar { Style = (Style)host.FindResource("ThemedCalendar"), DisplayDate = new DateTime(2026, 12, 1) });
        Arrange(host);

        Assert.True(item.ActualHeight >= TouchTargets.Minimum);
        Assert.NotNull(item.Template.FindName("PART_Popup", item));
        var days = Descendants(calendar).OfType<CalendarDayButton>().ToArray();
        Assert.Equal(42, days.Length);
        Assert.All(days, day => Assert.Equal((TouchTargets.Minimum, TouchTargets.Minimum), (day.ActualWidth, day.ActualHeight)));
        var arrows = Descendants(calendar).OfType<System.Windows.Shapes.Path>().ToArray();
        Assert.Equal(2, arrows.Length);
        Assert.All(arrows, arrow => Assert.False(arrow.Data.IsEmpty()));
        var months = Descendants(calendar).OfType<CalendarButton>().First();
        Assert.False(IsShown(months, calendar));

        calendar.DisplayMode = CalendarMode.Year;
        Arrange(host);
        Assert.True(IsShown(months, calendar));
        Assert.False(IsShown(days[0], calendar));
    });

    [Fact]
    public void PopupControlsHaveAThemedTemplate() => OnStaThread(() =>
    {
        var host = Host(null);
        foreach (var type in new[] { typeof(ContextMenu), typeof(ToolTip) })
        {
            var control = (Control)Activator.CreateInstance(type)!;
            control.Style = (Style)host.FindResource(type);
            Assert.True(control.ApplyTemplate(), type.Name);
        }
    });

    private static Grid Host(string? palette)
    {
        var host = new Grid();
        foreach (var file in new[] { "Theme.xaml", "Controls.xaml" })
            host.Resources.MergedDictionaries.Add(Load(file));
        if (palette is not null)
            ThemeApplier.ApplyPalette(host.Resources, Load(palette));
        return host;
    }

    // Depuis le source et non depuis la ressource compilée : après l'arrêt de l'Application d'un autre test, WPF refuse d'en
    // charger une dans le même processus.
    private static ResourceDictionary Load(string file, [System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        string path = Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "AntennaLive.App", file);
        string xaml = File.ReadAllText(path).Replace("clr-namespace:AntennaLive.App\"", "clr-namespace:AntennaLive.App;assembly=AntennaLive.App\"");
        return (ResourceDictionary)XamlReader.Parse(xaml);
    }

    private static T Add<T>(Panel panel, T element)
        where T : FrameworkElement
    {
        // Empilés sans étirement : chaque contrôle prend sa taille naturelle.
        element.HorizontalAlignment = HorizontalAlignment.Left;
        element.VerticalAlignment = VerticalAlignment.Top;
        panel.Children.Add(element);
        return element;
    }

    private static void Arrange(FrameworkElement host)
    {
        host.Measure(new Size(800, 800));
        host.Arrange(new Rect(0, 0, 800, 800));
        host.UpdateLayout();
    }

    // IsVisible reste faux sans fenêtre : on remonte la visibilité déclarée de chaque parent.
    private static bool IsShown(DependencyObject element, DependencyObject root)
    {
        for (var current = element; current != root; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible })
                return false;
        }
        return true;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var deeper in Descendants(child))
                yield return deeper;
        }
    }

    private static void OnStaThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "Gabarits non construits en 60 s.");
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
