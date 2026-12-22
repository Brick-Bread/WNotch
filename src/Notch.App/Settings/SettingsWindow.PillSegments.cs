using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Notch.Core.Shell;

namespace Notch.App.Settings;

// The closed pill's editor in Settings > Pill: a live preview, then three lanes to drag chips between (left, centre and
// right) and a fourth with what is not shown. A chip that is clicked shows its options, and buttons that move it for
// anyone who would rather not drag. The centre lane holds what may take the middle, in order.
public partial class SettingsWindow
{
    /// <summary>The segments as edited; saved with the rest.</summary>
    private List<PillSegmentSetting> _pillSegments = PillInfo.Defaults();

    /// <summary>What may take the middle, as edited; saved with the rest.</summary>
    private List<PillCentreSetting> _pillCentre = PillCentre.Defaults();

    /// <summary>The segment whose options show, by kind so it survives the lanes being filled again.</summary>
    private PillSegmentKind? _chosenSegment;

    private Point _chipPressed;

    /// <summary>The line that shows where a dragged chip would land.</summary>
    private readonly Border _dropMark = new() { Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(2, 1, 2, 1), IsHitTestVisible = false };

    private enum Lane
    {
        Left,
        Right,
        Off,
    }

    private void InitializePillEditor()
    {
        _dropMark.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        AcceptChips(PillLeftLane, PillLeftChips, Lane.Left);
        AcceptChips(PillRightLane, PillRightChips, Lane.Right);
        AcceptChips(PillOffLane, PillOffChips, Lane.Off);
        AcceptCentre();
        PillInfoStrip.Checked += (_, _) => ShowPillPreview();
        PillInfoStrip.Unchecked += (_, _) => ShowPillPreview();
        PillSeparators.SelectionChanged += (_, _) => ShowPillPreview();
        ShowPillEditor();
    }

    private void ShowPillEditor()
    {
        FillLane(PillLeftChips, Lane.Left);
        FillLane(PillRightChips, Lane.Right);
        FillLane(PillOffChips, Lane.Off);
        FillCentre();
        ShowSegmentOptions();
        ShowPillPreview();
    }

    private static Lane LaneOf(PillSegmentSetting segment) =>
        !segment.Enabled ? Lane.Off : segment.Side == PillSide.Right ? Lane.Right : Lane.Left;

    private void FillLane(Panel chips, Lane lane)
    {
        chips.Children.Clear();
        foreach (PillSegmentSetting segment in _pillSegments.Where(s => LaneOf(s) == lane))
        {
            bool chosen = segment.Kind == _chosenSegment;
            Button chip = Chip(PillInfo.ShortName(segment.Kind), chosen);
            chip.ToolTip = PillInfo.Name(segment.Kind);
            if (lane == Lane.Off)
            {
                chip.Margin = new Thickness(0, 0, 6, 6);
            }

            chip.Click += (_, _) =>
            {
                _chosenSegment = chosen ? null : segment.Kind;
                ShowPillEditor();
            };
            Draggable(chip, segment);
            chips.Children.Add(chip);
        }
    }

    /// <summary>A chip: a grip and a name, in a small rounded box; the chosen one has an accent edge.</summary>
    private Button Chip(string name, bool chosen, UIElement? end = null)
    {
        var row = new DockPanel();
        if (end is not null)
        {
            DockPanel.SetDock(end, Dock.Right);
            row.Children.Add(end);
        }

        var grip = new TextBlock { Text = "\uE76F", FontSize = 11, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        grip.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        grip.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        row.Children.Add(grip);
        row.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });

        var chip = new Button
        {
            Style = (Style)FindResource("Chip"),
            Content = row,
            Margin = new Thickness(0, 0, 0, 6),
        };
        System.Windows.Automation.AutomationProperties.SetName(chip, name);
        if (chosen)
        {
            chip.SetResourceReference(BorderBrushProperty, "AccentBrush");
        }

        return chip;
    }

    /// <summary>Starts a drag once the pressed pointer has moved further than a click does.</summary>
    private void Draggable(FrameworkElement chip, object carried)
    {
        chip.PreviewMouseLeftButtonDown += (_, e) => _chipPressed = e.GetPosition(this);
        chip.PreviewMouseMove += (_, e) =>
        {
            Vector moved = e.GetPosition(this) - _chipPressed;
            if (e.LeftButton != MouseButtonState.Pressed
                || (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance))
            {
                return;
            }

            chip.Opacity = 0.4;
            DragDrop.DoDragDrop(chip, new DataObject(carried.GetType(), carried), DragDropEffects.Move);
            chip.Opacity = 1;
            RemoveDropMark();
        };
    }

    private void RemoveDropMark() => (_dropMark.Parent as Panel)?.Children.Remove(_dropMark);

    /// <summary>Lets chips of one kind be dropped in a lane, showing where they would land while they are over it.</summary>
    private void AcceptDrops<T>(Border lane, Panel chips, Action<T, int> drop)
        where T : class
    {
        lane.AllowDrop = true;
        lane.DragOver += (_, e) =>
        {
            e.Handled = true;
            if (!e.Data.GetDataPresent(typeof(T)))
            {
                e.Effects = DragDropEffects.None;
                return;
            }

            e.Effects = DragDropEffects.Move;
            int index = IndexAt(e);

            // The mark lies between stacked chips; in a lane that wraps it would only push them about.
            if (chips is StackPanel && (_dropMark.Parent != chips || chips.Children.IndexOf(_dropMark) != index))
            {
                RemoveDropMark();
                chips.Children.Insert(Math.Min(index, chips.Children.Count), _dropMark);
            }
        };
        lane.DragLeave += (_, e) =>
        {
            Point at = e.GetPosition(lane);
            if (at.X < 0 || at.Y < 0 || at.X >= lane.ActualWidth || at.Y >= lane.ActualHeight)
            {
                RemoveDropMark();
            }
        };
        lane.Drop += (_, e) =>
        {
            e.Handled = true;
            int index = IndexAt(e);
            RemoveDropMark();
            if (e.Data.GetData(typeof(T)) is T carried)
            {
                drop(carried, index);
                ShowPillEditor();
            }
        };

        // How many of the lane's chips the pointer is past.
        int IndexAt(DragEventArgs e) => chips.Children.OfType<Button>().Count(chip =>
        {
            Point at = e.GetPosition(chip);
            return chips is StackPanel ? at.Y > chip.ActualHeight / 2 : at.Y > chip.ActualHeight || (at.Y > 0 && at.X > chip.ActualWidth / 2);
        });
    }

    private void AcceptChips(Border border, Panel chips, Lane lane) =>
        AcceptDrops<PillSegmentSetting>(border, chips, (segment, index) => PutSegment(segment, lane, index));

    private void AcceptCentre() => AcceptDrops<PillCentreSetting>(PillCentreLane, PillCentreChips, (item, index) =>
    {
        int from = _pillCentre.IndexOf(item);
        if (from >= 0)
        {
            _pillCentre.RemoveAt(from);
            _pillCentre.Insert(Math.Clamp(index > from ? index - 1 : index, 0, _pillCentre.Count), item);
        }
    });

    /// <summary>Moves a segment to a place in a lane, counted among the lane's chips as they were drawn.</summary>
    private void PutSegment(PillSegmentSetting segment, Lane lane, int index)
    {
        List<PillSegmentSetting> there = [.. _pillSegments.Where(s => LaneOf(s) == lane)];
        PillSegmentSetting? next = there.Skip(index).FirstOrDefault(s => s != segment);
        _pillSegments.Remove(segment);
        segment.Enabled = lane != Lane.Off;
        if (lane != Lane.Off)
        {
            segment.Side = lane == Lane.Right ? PillSide.Right : PillSide.Left;
        }

        _pillSegments.Insert(next is null ? _pillSegments.Count : _pillSegments.IndexOf(next), segment);
        _chosenSegment = segment.Kind;
    }

    private void FillCentre()
    {
        PillCentreChips.Children.Clear();
        for (int i = 0; i < _pillCentre.Count; i++)
        {
            PillCentreSetting item = _pillCentre[i];
            int index = i;
            var end = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
            end.Children.Add(Small("\uE70E", "Earlier", index > 0, () => (_pillCentre[index], _pillCentre[index - 1]) = (_pillCentre[index - 1], _pillCentre[index])));
            end.Children.Add(Small(item.Enabled ? "\uE73E" : "\uE711", item.Enabled ? "May take the middle; click to keep it out" : "Kept out of the middle; click to let it in", true, () => item.Enabled = !item.Enabled));
            Button chip = Chip(PillCentre.Name(item.Kind), chosen: false, end);
            chip.Focusable = false;
            if (!item.Enabled)
            {
                chip.Opacity = 0.5;
            }

            Draggable(chip, item);
            PillCentreChips.Children.Add(chip);
        }
    }

    /// <summary>A small icon button in a chip or beside the options.</summary>
    private Button Small(string glyph, string tip, bool enabled, Action act)
    {
        var button = new Button
        {
            Content = glyph,
            ToolTip = tip,
            Width = 22,
            Height = 20,
            Padding = new Thickness(0),
            FontSize = 9,
            Background = Brushes.Transparent,
            IsEnabled = enabled,
        };
        button.SetResourceReference(FontFamilyProperty, "IconFont");
        System.Windows.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, e) =>
        {
            e.Handled = true;
            act();
            ShowPillEditor();
        };
        return button;
    }

    /// <summary>The chosen segment's options, and where it goes.</summary>
    private void ShowSegmentOptions()
    {
        PillSegmentOptions.Children.Clear();
        if (_pillSegments.FirstOrDefault(s => s.Kind == _chosenSegment) is not { } segment)
        {
            PillSegmentOptions.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Help"),
                Text = "Drag what you want to see to the left or right of the pill, or click it for its options. In the centre, the first that has something to show takes the middle; when the pill runs out of room, what is nearest the middle goes first.",
            });
            return;
        }

        var head = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
        var moves = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(moves, Dock.Right);
        Lane lane = LaneOf(segment);
        List<PillSegmentSetting> there = [.. _pillSegments.Where(s => LaneOf(s) == lane)];
        int at = there.IndexOf(segment);
        if (lane != Lane.Off)
        {
            moves.Children.Add(Small("\uE70E", "Move up", at > 0, () => PutSegment(segment, lane, at - 1)));
            moves.Children.Add(Small("\uE70D", "Move down", at < there.Count - 1, () => PutSegment(segment, lane, at + 2)));
        }

        foreach ((Lane to, string name) in new[] { (Lane.Left, "Left"), (Lane.Right, "Right"), (Lane.Off, "Hide") })
        {
            if (to != lane)
            {
                var move = new Button { Content = name, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(6, 0, 0, 0), FontSize = 12 };
                move.Click += (_, _) =>
                {
                    PutSegment(segment, to, int.MaxValue);
                    ShowPillEditor();
                };
                moves.Children.Add(move);
            }
        }

        head.Children.Add(moves);
        head.Children.Add(new TextBlock { Text = PillInfo.Name(segment.Kind), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        PillSegmentOptions.Children.Add(head);
        foreach (PillSegmentOption option in PillInfo.Options(segment.Kind))
        {
            var tick = new CheckBox { Content = option.Label, IsChecked = segment.Has(option.Key), Padding = new Thickness(0, 5, 0, 5) };
            tick.Click += (_, _) =>
            {
                segment.Options[option.Key] = tick.IsChecked == true;
                ShowPillPreview();
            };
            PillSegmentOptions.Children.Add(tick);
        }
    }

    /// <summary>Draws the pill as it would be, with made-up contents, in the style the notch has now.</summary>
    private void ShowPillPreview()
    {
        // Filling in the window sets the switches this follows before the lists it draws.
        if (PillPreview is null)
        {
            return;
        }

        PillPreview.Children.Clear();
        bool strip = PillInfoStrip.IsChecked == true;
        bool stacked = PillSeparators.SelectedIndex == (int)Notch.Core.Shell.PillSeparators.StackedLeft;
        List<PillSegmentSetting> shown = strip ? [.. _pillSegments.Where(s => s.Enabled && SampleOf(s) is not null)] : [];
        IEnumerable<PillSegmentSetting> left = shown.Where(s => stacked || s.Side != PillSide.Right).OrderBy(s => s.Side == PillSide.Right);
        IEnumerable<PillSegmentSetting> right = shown.Where(s => !stacked && s.Side == PillSide.Right);
        foreach (PillSegmentSetting segment in left)
        {
            Add(SampleOf(segment)!);
        }

        if (_pillCentre.FirstOrDefault(c => c.Enabled) is { } centre)
        {
            Add(CentreSample(centre.Kind));
        }

        foreach (PillSegmentSetting segment in right)
        {
            Add(SampleOf(segment)!);
        }

        if (PillPreview.Children.Count == 0)
        {
            PillPreview.Children.Add(new Border { Width = 120 });
        }

        void Add(UIElement item)
        {
            if (PillPreview.Children.Count > 0)
            {
                var divider = new Border { Width = stacked ? 0 : 1, Height = 12, Margin = new Thickness(stacked ? 6 : 10, 0, stacked ? 6 : 10, 0), Opacity = 0.32 };
                if (PillSeparators.SelectedIndex == (int)Notch.Core.Shell.PillSeparators.Lines)
                {
                    divider.SetResourceReference(Border.BackgroundProperty, "SecondaryTextBrush");
                }

                PillPreview.Children.Add(divider);
            }

            PillPreview.Children.Add(item);
        }
    }

    private static StackPanel? SampleOf(PillSegmentSetting s) => s.Kind switch
    {
        PillSegmentKind.Clock => Sample(null, s.Has("seconds") ? "14:32:08" : "14:32", s.Has("date") ? "Sat 19" : null),
        PillSegmentKind.Weather => Sample(s.Has("icon") ? "\uE753" : null, "7°"),
        PillSegmentKind.Battery => Sample(s.Has("icon") ? "\uE858" : null, "84%"),
        PillSegmentKind.Agents => Sample("\uE99A", s.Has("needs") ? "1" : "2", s.Has("needs") ? "needs you" : "working"),
        PillSegmentKind.Event => Sample("\uE787", s.Has("title") ? "Stand-up" : "", "15:00"),
        PillSegmentKind.Deadline => Sample("\uE7C1", s.Has("title") ? "Report" : "", "3d"),
        PillSegmentKind.Timer => Sample("\uE916", "12:40", s.Has("name") ? "Focus" : null),
        PillSegmentKind.Media => !s.Has("title") && !s.Has("left") && !s.Has("bar") ? null : Sample("\uE768", s.Has("title") ? "Night Drive" : "", s.Has("left") ? "-1:24" : null, s.Has("bar")),
        PillSegmentKind.Stats => !s.Has("cpu") && !s.Has("memory") ? null : Sample(null, string.Join("  ", new[] { s.Has("cpu") ? "CPU 12%" : "", s.Has("memory") ? "RAM 48%" : "" }.Where(t => t.Length > 0))),
        _ => Sample("\uE71D", "Plugins"),
    };

    private static StackPanel CentreSample(PillCentreKind kind) => kind switch
    {
        PillCentreKind.AgentNeedsYou => Sample("\uE99A", "Claude", "Needs you", always: true),
        PillCentreKind.Timer => Sample("\uE916", "Focus", "12:40", always: true),
        PillCentreKind.Deadline => Sample("\uE7C1", "Report", "42m", always: true),
        PillCentreKind.Media => Sample("\uE8D6", "Night Drive", "Lena Ray", always: true),
        PillCentreKind.Agent => Sample("\uE99A", "Claude", "Working", always: true),
        _ => Sample("\uE71D", "A plugin", always: true),
    };

    private static StackPanel Sample(string? glyph, string text, string? detail = null, bool bar = false, bool always = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (glyph is not null && (always || Application.Current.TryFindResource("PillGlyphs") is not false))
        {
            Add(glyph, "IconFont", "SecondaryTextBrush", 12, FontWeights.Normal);
        }

        Add(text, "PillFontFamily", "TextBrush", null, FontWeights.SemiBold);
        if (bar)
        {
            var progress = new ProgressBar { Width = 36, Height = 4, Maximum = 1, Value = 0.6, Margin = new Thickness(2, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            progress.SetResourceReference(ForegroundProperty, "TextBrush");
            progress.SetResourceReference(BackgroundProperty, "TrackBrush");
            row.Children.Add(progress);
        }

        Add(detail ?? "", "PillFontFamily", "SecondaryTextBrush", null, FontWeights.Medium);
        if (row.Children[^1] is FrameworkElement last)
        {
            last.Margin = new Thickness(last.Margin.Left, 0, 0, 0);
        }

        return row;

        void Add(string what, string font, string brush, double? size, FontWeight weight)
        {
            if (what.Length == 0)
            {
                return;
            }

            var block = new TextBlock { Text = what, FontWeight = weight, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            block.SetResourceReference(TextBlock.FontFamilyProperty, font);
            block.SetResourceReference(TextBlock.ForegroundProperty, brush);
            if (size is { } fixedSize)
            {
                block.FontSize = fixedSize;
            }
            else
            {
                block.SetResourceReference(TextBlock.FontSizeProperty, "PillFontSize");
            }

            row.Children.Add(block);
        }
    }
}
