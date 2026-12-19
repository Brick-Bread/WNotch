using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace BreakReminder;

/// <summary>
/// The reminder's own closed view in the pill: a cup whose steam rises, and the words, in the theme's colours.
/// Notch calls <c>PillView</c> on the UI thread, so this is built there; its animation runs by itself.
/// </summary>
internal sealed class BreakPillView : Grid
{
    public BreakPillView()
    {
        VerticalAlignment = VerticalAlignment.Center;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // The cup, with three wisps of steam that rise and fade in turn.
        var cup = new Grid { Width = 20, Height = 20 };
        var glyph = new TextBlock
        {
            Text = "",
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0x6B, 0xFF)),
        };
        glyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        cup.Children.Add(glyph);

        for (int i = 0; i < 3; i++)
        {
            var rise = new TranslateTransform(-3 + (3 * i), 0);
            var wisp = new Ellipse
            {
                Width = 2.2,
                Height = 2.2,
                Fill = new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                RenderTransform = rise,
            };
            cup.Children.Add(wisp);

            TimeSpan start = TimeSpan.FromSeconds(0.45 * i);
            var up = new DoubleAnimation(6, -2, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = start };
            var fade = new DoubleAnimation(0.9, 0, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = start };

            // The pill's endless animations run at 30 frames a second; so should a plugin's.
            Timeline.SetDesiredFrameRate(up, 30);
            Timeline.SetDesiredFrameRate(fade, 30);
            rise.BeginAnimation(TranslateTransform.YProperty, up);
            wisp.BeginAnimation(OpacityProperty, fade);
        }

        Children.Add(cup);

        var words = new TextBlock
        {
            Text = "Time for a break",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(9, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        words.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        SetColumn(words, 1);
        Children.Add(words);

        var hint = new TextBlock { Text = "stretch, look away", FontSize = 11, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        SetColumn(hint, 2);
        Children.Add(hint);
    }
}
