using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using H.NotifyIcon;
using Notch.Core.Settings;
using Drawing = System.Drawing;

namespace Notch.App.Shell;

internal static class TrayIcon
{
    public static TaskbarIcon Create(Action openSettings, Func<NotchTheme> getTheme, Action<NotchTheme> setTheme, Action quit)
    {
        var settingsItem = new MenuItem { Header = "Settings…" };
        settingsItem.Click += (_, _) => openSettings();

        var themeItem = new MenuItem { Header = "Theme" };
        foreach ((NotchTheme theme, string name) in new[]
        {
            (NotchTheme.Dark, "Dark"),
            (NotchTheme.Light, "Light"),
            (NotchTheme.System, "Follow Windows"),
        })
        {
            var item = new MenuItem { Header = name, Tag = theme };
            item.Click += (_, _) => setTheme(theme);
            themeItem.Items.Add(item);
        }

        // The tick is set each time the menu opens, as settings can change the theme too.
        themeItem.SubmenuOpened += (_, _) =>
        {
            foreach (MenuItem item in themeItem.Items)
            {
                item.IsChecked = (NotchTheme)item.Tag == getTheme();
            }
        };

        var quitItem = new MenuItem { Header = "Quit Notch" };
        quitItem.Click += (_, _) => quit();

        var icon = new TaskbarIcon
        {
            ToolTipText = "Notch",
            Icon = LoadIcon(),
            ContextMenu = new ContextMenu { Items = { settingsItem, themeItem, new Separator(), quitItem } },
        };
        icon.TrayLeftMouseUp += (_, _) => openSettings();

        // Efficiency mode would throttle the animation timers of the whole process.
        icon.ForceCreate(enablesEfficiencyMode: false);
        return icon;
    }

    private static Drawing.Icon LoadIcon()
    {
        // tray.ico holds a pill at each tray size; take the one the taskbar shows at the current scale
        // rather than letting Windows shrink a big one.
        int size = GetSystemMetrics(SmCxSmIcon);
        using Stream stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("Notch.tray.ico")
            ?? throw new InvalidOperationException("The tray icon is missing from the assembly.");
        return new Drawing.Icon(stream, size > 0 ? size : 16, size > 0 ? size : 16);
    }

    private const int SmCxSmIcon = 49;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
