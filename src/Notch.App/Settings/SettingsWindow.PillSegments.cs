using System.Windows;
using System.Windows.Controls;
using Notch.Core.Shell;

namespace Notch.App.Settings;

// The info strip's list in Settings > Pill: a tick box per segment, and buttons to move it up and down.
public partial class SettingsWindow
{
    /// <summary>The list as edited; saved with the rest.</summary>
    private List<PillSegmentSetting> _pillSegments = PillInfo.Defaults();

    private void ShowPillSegments()
    {
        PillSegmentList.Children.Clear();
        for (int i = 0; i < _pillSegments.Count; i++)
        {
            PillSegmentSetting segment = _pillSegments[i];
            int index = i;
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1), LastChildFill = true };

            Button Move(string glyph, string tip, int by)
            {
                var button = new Button
                {
                    Content = glyph,
                    ToolTip = tip,
                    Width = 28,
                    Height = 24,
                    Padding = new Thickness(0),
                    Margin = new Thickness(4, 0, 0, 0),
                    FontSize = 10,
                    IsEnabled = index + by >= 0 && index + by < _pillSegments.Count,
                };
                button.SetResourceReference(FontFamilyProperty, "IconFont");
                button.Click += (_, _) =>
                {
                    (_pillSegments[index], _pillSegments[index + by]) = (_pillSegments[index + by], _pillSegments[index]);
                    ShowPillSegments();
                };
                DockPanel.SetDock(button, Dock.Right);
                return button;
            }

            row.Children.Add(Move("", "Move down", 1));
            row.Children.Add(Move("", "Move up", -1));
            var tick = new CheckBox { Content = PillInfo.Name(segment.Kind), IsChecked = segment.Enabled, VerticalAlignment = VerticalAlignment.Center };
            tick.Checked += (_, _) => segment.Enabled = true;
            tick.Unchecked += (_, _) => segment.Enabled = false;
            row.Children.Add(tick);
            PillSegmentList.Children.Add(row);
        }
    }
}
