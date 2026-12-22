using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Notch.App.Terminal;

/// <summary>
/// Hosts the xterm.js page (Assets/terminal) in a WebView2 and exchanges JSON messages with
/// it. The composition control is used because a classic WebView2 is a child HWND, which
/// cannot draw inside the notch's transparent layered window.
/// </summary>
internal sealed class TerminalBridge
{
    private const string HostName = "terminal.notch";

    private TaskCompletionSource _pageLoaded = new();
    private Task? _initialization;
    private bool _light;
    private JsonObject? _palette;
    private System.Drawing.Color? _background;
    private bool _hidden = true;
    private bool _suspend;

    /// <summary>
    /// Made only when the first session opens: creating it loads the WebView2 assemblies, which the
    /// notch does not need to draw its first frame. Null before that, and again after <see cref="Release"/>.
    /// </summary>
    public WebView2CompositionControl? Control { get; private set; }

    /// <summary>Where the control is put once it is made; the Terminal tab's area.</summary>
    public System.Windows.Controls.Decorator? Host { get; set; }

    /// <summary>The page created a terminal and measured it: id, columns, rows.</summary>
    public event Action<string, int, int>? Created;

    public event Action<string, int, int>? Resized;

    /// <summary>Keystrokes and pastes, already encoded as terminal input.</summary>
    public event Action<string, string>? Input;

    public event Action<string>? Bell;

    /// <summary>Safe to call repeatedly; the WebView2 is only created once.</summary>
    public Task InitializeAsync() => _initialization ??= InitializeCoreAsync();

    public void Create(string id) => Post(new JsonObject { ["type"] = "create", ["id"] = id });

    public void Activate(string id) => Post(new JsonObject { ["type"] = "activate", ["id"] = id });

    public void Close(string id) => Post(new JsonObject { ["type"] = "close", ["id"] = id });

    public void Write(string id, ReadOnlySpan<byte> data) =>
        Post(new JsonObject { ["type"] = "output", ["id"] = id, ["data"] = Convert.ToBase64String(data) });

    /// <summary>Switches every terminal, and the ones opened later, between the dark and light colours.</summary>
    /// <param name="palette">xterm theme colours and a <c>fontFamily</c> from a plugin theme, laid over the dark or light ones; null for none.</param>
    /// <param name="background">The palette's background, for the area around the page; null when there is no palette.</param>
    public void SetTheme(bool light, JsonObject? palette = null, System.Drawing.Color? background = null)
    {
        _light = light;
        _palette = palette;
        _background = background;

        if (Control is not null)
        {
            Control.DefaultBackgroundColor = BackgroundColor;
        }

        Post(new JsonObject { ["type"] = "theme", ["light"] = light, ["palette"] = palette?.DeepClone() });
    }

    public void Focus()
    {
        Control?.Focus();
        Post(new JsonObject { ["type"] = "focus" });
    }

    /// <summary>
    /// The Terminal tab went out of sight or came back. Out of sight the page is asked to use less memory
    /// and stops blinking its cursor. With <paramref name="suspend"/> (no sessions, so nothing on the page is
    /// running) it is also frozen; with sessions it keeps running, because their output and bells still matter.
    /// </summary>
    public void SetHidden(bool hidden, bool suspend)
    {
        _hidden = hidden;
        _suspend = hidden && suspend;
        if (_initialization is { IsCompletedSuccessfully: true })
        {
            _ = ApplyVisibilityAsync();
        }
    }

    /// <summary>
    /// Closes the WebView2 and its browser processes; the next <see cref="InitializeAsync"/> makes a new one.
    /// Only for when there are no sessions, whose terminals would be lost with the page.
    /// </summary>
    public void Release()
    {
        if (_initialization is not { IsCompletedSuccessfully: true } || Control is null)
        {
            return;
        }

        if (Host is not null && ReferenceEquals(Host.Child, Control))
        {
            Host.Child = null;
        }

        Control.Dispose();
        Control = null;
        _initialization = null;
        _pageLoaded = new TaskCompletionSource();
    }

    /// <summary>Shows around the page and before it has loaded; matches the island (Themes/*.xaml).</summary>
    private System.Drawing.Color BackgroundColor => _background ?? (_light
        ? System.Drawing.Color.FromArgb(0xF3, 0xF3, 0xF5)
        : System.Drawing.Color.Black);

    private async Task ApplyVisibilityAsync()
    {
        if (Control?.CoreWebView2 is not { } webView)
        {
            return;
        }

        try
        {
            Post(new JsonObject { ["type"] = "visible", ["visible"] = !_hidden });
            webView.MemoryUsageTargetLevel = _hidden ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
            if (_suspend)
            {
                if (!webView.IsSuspended)
                {
                    await webView.TrySuspendAsync();

                    // A session may have opened, or the tab come back, while it was being suspended.
                    if (!_suspend && webView.IsSuspended)
                    {
                        webView.Resume();
                    }
                }
            }
            else if (webView.IsSuspended)
            {
                webView.Resume();
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            // Suspending is refused while the page counts as visible, and fails once it is closed; it only saves memory.
        }
    }

    private async Task InitializeCoreAsync()
    {
        var control = new WebView2CompositionControl
        {
            DefaultBackgroundColor = BackgroundColor,
            Focusable = true,

            // A file dropped on the page would make the browser open it in place of the terminal.
            AllowExternalDrop = false,
        };
        Control = control;
        if (Host is not null)
        {
            Host.Child = control;
        }

        string dataFolder = Path.Combine(Notch.Core.Settings.DataFolders.Local, "WebView2");
        CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, dataFolder);
        await control.EnsureCoreWebView2Async(environment);

        CoreWebView2 webView = control.CoreWebView2;
        webView.Settings.AreDefaultContextMenusEnabled = false;
        webView.Settings.AreDevToolsEnabled = false;
        webView.Settings.IsStatusBarEnabled = false;
        webView.Settings.IsZoomControlEnabled = false;

        // Otherwise Ctrl+R, F5 and friends act on the page instead of reaching the terminal.
        webView.Settings.AreBrowserAcceleratorKeysEnabled = false;

        webView.PermissionRequested += (_, e) =>
        {
            if (e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead)
            {
                e.State = CoreWebView2PermissionState.Allow;
            }
        };
        webView.WebMessageReceived += OnMessage;

        // Serve the bundled page from disk under a fake host, so it gets a normal https origin.
        string assets = Path.Combine(AppContext.BaseDirectory, "Assets", "terminal");
        webView.SetVirtualHostNameToFolderMapping(HostName, assets, CoreWebView2HostResourceAccessKind.Deny);
        webView.Navigate($"https://{HostName}/index.html");

        await _pageLoaded.Task;
        SetTheme(_light, _palette, _background);

        // Made for a session that is about to open, so never frozen here; only told whether it is out of sight.
        _suspend = false;
        if (_hidden)
        {
            _ = ApplyVisibilityAsync();
        }
    }

    private void Post(JsonObject message)
    {
        if (Control?.CoreWebView2 is { } webView)
        {
            webView.PostWebMessageAsJson(message.ToJsonString());
        }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonNode? message;
        try
        {
            message = JsonNode.Parse(e.WebMessageAsJson);
        }
        catch (JsonException)
        {
            return;
        }

        string id = (string?)message?["id"] ?? "";
        switch ((string?)message?["type"])
        {
            case "loaded":
                _pageLoaded.TrySetResult();
                break;
            case "created":
                Created?.Invoke(id, (int)message!["cols"]!, (int)message["rows"]!);
                break;
            case "resize":
                Resized?.Invoke(id, (int)message!["cols"]!, (int)message["rows"]!);
                break;
            case "input":
                Input?.Invoke(id, (string?)message!["data"] ?? "");
                break;
            case "bell":
                Bell?.Invoke(id);
                break;
        }
    }
}
