using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Notch.App.Shell;
using Notch.Core.Settings;
using Notch.Platform.Display;

namespace Notch.App.Settings;

// The style picker in Settings > Appearance: a small notch in each style, drawn from that style's own dictionaries. The
// notch and this window take the picked one on at once, and go back when the window closes without saving.
public partial class SettingsWindow
{
    private NotchLook _chosenLook;

    /// <summary>The accent swatch that leaves the colour to the style.</summary>
    private RadioButton? _ownAccent;

    private NotchTheme ChosenTheme => (NotchTheme)Math.Max(0, Theme.SelectedIndex);

    private void ShowLooks(NotchLook chosen)
    {
        _chosenLook = chosen;
        FillLooks();
        Theme.SelectionChanged += (_, _) =>
        {
            FillLooks();
            ShowOwnAccent();
            ThemeManager.Preview(_chosenLook, ChosenTheme);
        };
    }

    private void ShowOwnAccent()
    {
        if (_ownAccent is not null)
        {
            bool light = NotchThemes.IsLight(ChosenTheme, SystemTheme.AppsUseLightTheme);
            _ownAccent.Background = ThemeManager.SampleOf(_chosenLook, light)["AccentBrush"] as Brush ?? Foreground;
        }
    }

    private void FillLooks()
    {
        bool light = NotchThemes.IsLight(ChosenTheme, SystemTheme.AppsUseLightTheme);
        LookTiles.Children.Clear();
        foreach ((NotchLook look, string name) in new[]
        {
            (NotchLook.Minimal, "Ultra minimal"),
            (NotchLook.Glassy, "Glassy & vivid"),
            (NotchLook.Playful, "Playful & bold"),
            (NotchLook.Techy, "Sharp & techy"),
        })
        {
            var tile = new RadioButton
            {
                Style = (Style)FindResource("LookTile"),
                Content = Sample(look, light),
                Tag = name,
                IsChecked = look == _chosenLook,
            };
            System.Windows.Automation.AutomationProperties.SetName(tile, name);
            tile.Checked += (_, _) =>
            {
                _chosenLook = look;
                ShowOwnAccent();
                ThemeManager.Preview(look, ChosenTheme);
            };
            LookTiles.Children.Add(tile);
        }
    }

    /// <summary>A corner of an open notch in the look: a tile with the time in its figures, and a bar.</summary>
    private static Border Sample(NotchLook look, bool light)
    {
        ResourceDictionary style = ThemeManager.SampleOf(look, light);
        FontFamily figures = (style["FigureFontFamily"] ?? style["DisplayFontFamily"]) as FontFamily ?? new FontFamily("Segoe UI");
        bool coloured = style["TileBrush1"] is Brush;
        Brush ink = coloured ? Brushes.Black : (Brush)style["TextBrush"];
        Brush quiet = coloured ? Brushes.Black : (Brush)style["SecondaryTextBrush"];

        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = "Tue 22", FontFamily = (FontFamily)style["UiFontFamily"], FontSize = 9, Foreground = quiet });
        content.Children.Add(new TextBlock
        {
            Text = "14:32",
            FontFamily = figures,
            FontWeight = (FontWeight)style["FigureFontWeight"],
            FontSize = 23,
            Foreground = ink,
        });
        var bar = new Grid { Height = Math.Max(2, (double)style["MediaBarHeight"] * 0.8), Margin = new Thickness(0, 5, 0, 0) };
        bar.Children.Add(new Border { Background = coloured ? new SolidColorBrush(Color.FromArgb(0x33, 0, 0, 0)) : (Brush)style["TrackBrush"], CornerRadius = new CornerRadius(1) });
        bar.Children.Add(new Border { Background = coloured ? Brushes.Black : (Brush)style["AccentBrush"], CornerRadius = new CornerRadius(1), Width = 34, HorizontalAlignment = HorizontalAlignment.Left });
        content.Children.Add(bar);

        double corner = Math.Min(16, ((CornerRadius)style["CardRadius"]).TopLeft * 0.7);
        var card = new Border
        {
            Background = coloured ? (Brush)style["TileBrush1"] : (Brush)style["CardBrush"],
            BorderBrush = (Brush)style["CardBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(corner),
            Padding = new Thickness(10, 7, 10, 9),
            Child = content,
        };
        var island = new Border
        {
            Background = (Brush)style["IslandBrush"],
            CornerRadius = new CornerRadius(0, 0, corner + 5, corner + 5),
            Padding = new Thickness(7),
            Margin = new Thickness(10, 0, 10, 12),
            Child = card,
        };

        // On a little desktop, so the glass shows as glass.
        var desktop = new LinearGradientBrush(Color.FromRgb(0x8A, 0x5A, 0x9E), Color.FromRgb(0x3F, 0x66, 0x9E), 45);
        desktop.Freeze();
        return new Border { Background = desktop, CornerRadius = new CornerRadius(8), Height = 102, Child = island };
    }
}
