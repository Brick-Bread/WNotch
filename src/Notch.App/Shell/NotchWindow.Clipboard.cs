using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Notch.Core.Activities;
using Notch.Core.Clipboard;
using Notch.Platform.Clipboard;

namespace Notch.App.Shell;

// The Clipboard tab: what was copied lately, to copy again. Off until the user turns it on in settings.
public partial class NotchWindow
{
    private const double ClipboardTabHeight = 430;
    private const string ExcludeFormat = "ExcludeClipboardContentFromMonitorProcessing";
    private const string CanIncludeFormat = "CanIncludeInClipboardHistory";

    private readonly ClipboardHistory _clipboard = new();
    private readonly string _clipboardPinsFile = System.IO.Path.Combine(
        Notch.Core.Settings.DataFolders.Roaming, "clipboard-pins.json");

    private bool _clipboardRegistered;

    /// <summary>A picture too large to keep whole is made no larger than this on its longest side, so it is kept at all.</summary>
    private const int MaxClipboardPicture = 1920;

    /// <summary>Set when the history changed while the Clipboard tab was not on screen; it is listed again when it shows.</summary>
    private bool _clipboardTabStale;

    /// <summary>What the tab lists now, and for which search, so a change that leaves it the same leaves the list alone.</summary>
    private ClipboardItem[] _clipboardListed = [];
    private string? _clipboardListedFilter;

    /// <summary>The rows made for items, kept while the items are listed so their thumbnails are decoded once.</summary>
    private Dictionary<ClipboardItem, ClipboardRow> _clipboardRows = new(ReferenceEqualityComparer.Instance);

    /// <summary>Set only while the website's pictures are made, so the tab can be shown with made-up content.</summary>
    private bool _clipboardDemo;
    private uint _ownClipboardChange;

    private void InitializeClipboard()
    {
        _clipboard.Changed += () => Dispatcher.BeginInvoke(UpdateClipboardList);
        ClipboardSearch.TextChanged += (_, _) =>
        {
            ClipboardSearchHint.Visibility = ClipboardSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateClipboardList();
        };
        ClipboardClear.Click += (_, _) =>
        {
            _clipboard.Clear();
            SaveClipboardPins();
        };
        TabClipboard.Checked += (_, _) => SelectTab(NotchTab.Clipboard);

        // The tab's list is only made while it can be seen (the open notch, on this tab); see UpdateClipboardList.
        ClipboardPanel.IsVisibleChanged += (_, _) =>
        {
            if (ClipboardPanel.IsVisible && _clipboardTabStale)
            {
                UpdateClipboardList();
            }
        };
    }

    /// <summary>Starts or stops keeping the history to match the setting. Called when the window is made and after settings are saved.</summary>
    private void ApplyClipboardSetting()
    {
        bool want = _settings.ClipboardHistory;
        _clipboardTabAvailable = want;
        UpdateTabs();

        if (want && !_clipboardRegistered && _hwnd != 0)
        {
            _clipboardRegistered = ClipboardListener.Register(_hwnd);
            _clipboard.Restore(ClipboardPins.Load(_clipboardPinsFile));
        }
        else if (!want && _clipboardRegistered)
        {
            ClipboardListener.Unregister(_hwnd);
            _clipboardRegistered = false;

            // Switching it off forgets it all, pins included, and takes the file with it.
            _clipboard.Clear(includePinned: true);
            ClipboardPins.Save(_clipboardPinsFile, []);
            if (_tab == NotchTab.Clipboard)
            {
                TabHome.IsChecked = true;
            }
        }
    }

    /// <summary>Forgets the whole history, pins included.</summary>
    public void ClearClipboardHistory()
    {
        _clipboard.Clear(includePinned: true);
        ClipboardPins.Save(_clipboardPinsFile, []);
    }

    private void OnClipboardUpdate()
    {
        if (!_clipboardRegistered || ClipboardListener.SequenceNumber == _ownClipboardChange)
        {
            return;
        }

        string? source = ClipboardListener.OwnerProgram();

        // The program that copied may still hold the clipboard open a moment; try again shortly.
        _ = ReadClipboardAsync(source);
    }

    private async Task ReadClipboardAsync(string? source)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                ReadClipboardOnce(source);
                return;
            }
            catch (COMException)
            {
                await Task.Delay(50 * (attempt + 1));
            }
        }
    }

    private void ReadClipboardOnce(string? source)
    {
        IDataObject? data = Clipboard.GetDataObject();
        if (data is null)
        {
            return;
        }

        bool excluded = data.GetDataPresent(ExcludeFormat);
        int? canInclude = null;
        if (data.GetDataPresent(CanIncludeFormat) && data.GetData(CanIncludeFormat) is MemoryStream stream && stream.Length >= 4)
        {
            canInclude = BitConverter.ToInt32(stream.ToArray(), 0);
        }

        if (ClipboardPrivacy.ShouldSkip(excluded, canInclude, source))
        {
            return;
        }

        DateTime now = DateTime.Now;
        if (Clipboard.ContainsFileDropList())
        {
            _clipboard.AddFiles(Clipboard.GetFileDropList().Cast<string>(), now, source);
        }
        else if (Clipboard.ContainsImage())
        {
            if (Clipboard.GetImage() is { } image)
            {
                _ = AddPictureAsync(image, now, source);
            }
        }
        else if (Clipboard.ContainsText())
        {
            _clipboard.AddText(Clipboard.GetText(), now, source);
        }
    }

    /// <summary>
    /// Keeps a copied picture. Making the PNG of a large screenshot takes a while, so it is done off the UI thread,
    /// which a frozen bitmap may be handed to. It keeps the time it was copied at, so it still sorts where it belongs.
    /// </summary>
    private async Task AddPictureAsync(BitmapSource image, DateTime copiedAt, string? source)
    {
        byte[]? png;
        if (image.CanFreeze)
        {
            image.Freeze();
            png = await Task.Run(() => EncodePng(image));
        }
        else
        {
            png = EncodePng(image);
        }

        // Switched off while the picture was being made: the history was forgotten, and must stay so.
        if (_clipboardRegistered)
        {
            _clipboard.AddImage(png, copiedAt, source);
        }
    }

    /// <summary>
    /// The picture as PNG, exactly as copied, so it pastes back as it was. Only one that comes out larger than the
    /// history takes is made smaller, to <see cref="MaxClipboardPicture"/> on its longest side.
    /// </summary>
    private static byte[]? EncodePng(BitmapSource image)
    {
        try
        {
            byte[] whole = Encode(image);
            if (whole.Length <= ClipboardHistory.MaxImageBytes)
            {
                return whole;
            }

            int longest = Math.Max(image.PixelWidth, image.PixelHeight);
            if (longest > MaxClipboardPicture)
            {
                double scale = (double)MaxClipboardPicture / longest;
                image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
            }

            return Encode(image);
        }
        catch (Exception e) when (e is IOException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return null;
        }

        static byte[] Encode(BitmapSource picture)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using var buffer = new MemoryStream();
            encoder.Save(buffer);
            return buffer.ToArray();
        }
    }

    private void UpdateClipboardList()
    {
        // The tab's list, with a template and thumbnail for each item, is only made while it shows; a copy made
        // with the notch closed just marks it. The Home widget keeps up, as its rows set how tall Home opens.
        if (ClipboardPanel.IsVisible)
        {
            _clipboardTabStale = false;
            ListClipboard();
        }
        else
        {
            _clipboardTabStale = true;
        }

        foreach (HomeView view in HomeViewsOf<ClipboardView>())
        {
            view.Refresh();
        }

        HomeContentChanged();
    }

    private void ListClipboard()
    {
        string? filter = ClipboardSearch.Text;
        ClipboardItem[] items = [.. _clipboard.Snapshot(filter)];
        ClipboardEmpty.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClipboardEmpty.Text = string.IsNullOrWhiteSpace(filter) ? "Things you copy will show up here" : "Nothing matches";

        // Items are records that change by being replaced, so the same items in the same order list the same.
        if (filter == _clipboardListedFilter && items.AsSpan().SequenceEqual(_clipboardListed, ReferenceEqualityComparer.Instance))
        {
            return;
        }

        _clipboardListed = items;
        _clipboardListedFilter = filter;
        var rows = new Dictionary<ClipboardItem, ClipboardRow>(items.Length, ReferenceEqualityComparer.Instance);
        foreach (ClipboardItem item in items)
        {
            rows[item] = _clipboardRows.TryGetValue(item, out ClipboardRow? row) ? row : new ClipboardRow(item);
        }

        _clipboardRows = rows;
        ClipboardList.ItemsSource = items.Select(item => rows[item]).ToList();
    }

    private void SaveClipboardPins() => ClipboardPins.Save(_clipboardPinsFile, _clipboard.Snapshot());

    private void OnClipboardRowClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ClipboardRow row })
        {
            e.Handled = true;
            CopyAgain(row.Item);
        }
    }

    private void OnClipboardPinClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ClipboardRow row })
        {
            e.Handled = true;
            _clipboard.SetPinned(row.Item.Id, !row.Item.Pinned);
            SaveClipboardPins();
        }
    }

    private void OnClipboardDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ClipboardRow row })
        {
            e.Handled = true;
            _clipboard.Remove(row.Item.Id);
            SaveClipboardPins();
        }
    }

    private void OnClipboardShelfClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ClipboardRow { Item.Files: { } files } })
        {
            e.Handled = true;
            _shelf.Add(files);
        }
    }

    /// <summary>Puts an item back on the clipboard, without it being listed as a new copy.</summary>
    private void CopyAgain(ClipboardItem item)
    {
        try
        {
            switch (item.Kind)
            {
                case ClipboardKind.Text:
                    Clipboard.SetText(item.Text!);
                    break;
                case ClipboardKind.Files:
                    var list = new System.Collections.Specialized.StringCollection();
                    list.AddRange([.. item.Files!]);
                    Clipboard.SetFileDropList(list);
                    break;
                default:
                    var picture = new BitmapImage();
                    picture.BeginInit();
                    picture.StreamSource = new MemoryStream(item.Image!);
                    picture.CacheOption = BitmapCacheOption.OnLoad;
                    picture.EndInit();
                    Clipboard.SetImage(picture);
                    break;
            }

            _ownClipboardChange = ClipboardListener.SequenceNumber;
            _activities.Publish(new Activity
            {
                Id = "notice.clipboard",
                Tier = ActivityTier.Transient,
                Title = "Copied again",
                Detail = item.Preview,
                Glyph = "",
                Lifetime = TimeSpan.FromSeconds(1.5),
            });
        }
        catch (COMException)
        {
            // Another program has the clipboard open; clicking again will work.
        }
    }

    /// <summary>A decoded thumbnail, or none when the picture would not decode.</summary>
    private sealed record DecodedThumbnail(ImageSource? Picture);

    /// <summary>One row of the clipboard list.</summary>
    private sealed class ClipboardRow(ClipboardItem item)
    {
        public ClipboardItem Item { get; } = item;

        public string Preview => Item.Preview;

        public string Subtitle => (Item.Source is { Length: > 0 } source ? source + "  ·  " : "") + When(Item.CopiedAt);

        public string Glyph => Item.Kind switch
        {
            ClipboardKind.Image => "",
            ClipboardKind.Files => "",
            _ => "",
        };

        /// <summary>
        /// A small copy of the picture, decoded the first time it is asked for and then kept with its bytes: pinning
        /// an item makes a new item with the same picture, which keeps its thumbnail.
        /// </summary>
        public ImageSource? Thumbnail
        {
            get
            {
                if (Item.Kind != ClipboardKind.Image || Item.Image is null)
                {
                    return null;
                }

                return Thumbnails.GetValue(Item.Image, Decode).Picture;
            }
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], DecodedThumbnail> Thumbnails = new();

        private static DecodedThumbnail Decode(byte[] png)
        {
            try
            {
                var picture = new BitmapImage();
                picture.BeginInit();
                picture.StreamSource = new MemoryStream(png);
                picture.DecodePixelWidth = 64;
                picture.CacheOption = BitmapCacheOption.OnLoad;
                picture.EndInit();
                picture.Freeze();
                return new DecodedThumbnail(picture);
            }
            catch (Exception e) when (e is NotSupportedException or IOException or InvalidOperationException)
            {
                // Remembered as having none, so a picture that will not decode is not tried again on every look.
                return new DecodedThumbnail(null);
            }
        }

        public string PinGlyph => Item.Pinned ? "" : "";

        public string PinTip => Item.Pinned ? "Unpin" : "Pin: keep it, even after Notch restarts";

        public Visibility ShelfVisibility => Item.Kind == ClipboardKind.Files ? Visibility.Visible : Visibility.Collapsed;

        private static string When(DateTime time)
        {
            TimeSpan age = DateTime.Now - time;
            return age.TotalMinutes < 1 ? "just now"
                : age.TotalHours < 1 ? $"{(int)age.TotalMinutes} min ago"
                : time.Date == DateTime.Today ? time.ToString("t")
                : time.ToString("g");
        }
    }
}
