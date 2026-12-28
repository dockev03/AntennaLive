using System.Windows;
using System.Windows.Controls;

namespace AntennaLive.App;

/// <summary>Indique au gabarit des menus qu'un élément porte une pastille (PER-14) : un déclencheur ne sait pas tester « non nul ».</summary>
public static class MenuIcons
{
    public static readonly DependencyProperty HasIconProperty =
        DependencyProperty.RegisterAttached("HasIcon", typeof(bool), typeof(MenuIcons), new PropertyMetadata(false));

    public static bool GetHasIcon(MenuItem item) => (bool)item.GetValue(HasIconProperty);

    public static void SetHasIcon(MenuItem item, bool value) => item.SetValue(HasIconProperty, value);
}
