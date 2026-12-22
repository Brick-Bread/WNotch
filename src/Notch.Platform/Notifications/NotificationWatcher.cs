using Notch.Core.Shell;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Notch.Platform.Notifications;

/// <summary>
/// Reports new Windows notifications. Windows lets an app read them only when the user has allowed
/// it under Settings, Privacy and security, Notifications; <see cref="StartAsync"/> says whether that is so.
/// </summary>
public sealed class NotificationWatcher : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>After this many looks in a row without anything new, Windows is asked less often, until something comes.</summary>
    private const int QuietPolls = 5;
    private static readonly TimeSpan QuietPollInterval = TimeSpan.FromSeconds(4);

    private readonly NotificationDiff _diff = new();

    /// <summary>
    /// Notifications already read, by id: one stays in the action centre for many polls, and reading its texts
    /// is several calls into Windows each, so only ones with a new id are read.
    /// </summary>
    private readonly Dictionary<uint, NotificationInfo> _described = [];
    private readonly HashSet<uint> _present = [];
    private readonly List<NotificationInfo> _current = [];
    private CancellationTokenSource? _stop;

    /// <summary>Raised on a background thread for each new notification.</summary>
    public event Action<NotificationInfo>? Received;

    public bool IsRunning => _stop is not null;

    /// <summary>Starts watching. Returns null when it works, or what the user needs to know when Windows says no.</summary>
    public async Task<string?> StartAsync()
    {
        Stop();
        try
        {
            UserNotificationListener listener = UserNotificationListener.Current;
            UserNotificationListenerAccessStatus status = listener.GetAccessStatus();
            if (status != UserNotificationListenerAccessStatus.Allowed)
            {
                status = await listener.RequestAccessAsync();
            }

            if (status != UserNotificationListenerAccessStatus.Allowed)
            {
                return "Windows has not allowed Notch to read notifications. Turn it on under Settings > Privacy & security > Notifications.";
            }

            _diff.Reset();
            _described.Clear();
            _stop = new CancellationTokenSource();
            CancellationToken token = _stop.Token;
            _ = Task.Run(() => PollAsync(listener, token), token);
            return null;
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return "Windows would not let Notch read notifications: " + e.Message;
        }
    }

    public void Stop()
    {
        _stop?.Cancel();
        _stop?.Dispose();
        _stop = null;
    }

    public void Dispose() => Stop();

    private async Task PollAsync(UserNotificationListener listener, CancellationToken token)
    {
        int quiet = 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                IReadOnlyList<UserNotification> toasts = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                IReadOnlyList<NotificationInfo> fresh = _diff.Fresh(Current(toasts));
                foreach (NotificationInfo notification in fresh)
                {
                    Received?.Invoke(notification);
                }

                quiet = fresh.Count > 0 ? 0 : quiet + 1;
            }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                // Windows may refuse for a moment (the session is locked, say); try again at the next tick.
            }

            try
            {
                await Task.Delay(quiet >= QuietPolls ? QuietPollInterval : PollInterval, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// What is in the action centre now, as the diff wants it. A notification read before is taken from
    /// <see cref="_described"/>; one that could not be read is tried again next time, as before.
    /// </summary>
    private List<NotificationInfo> Current(IReadOnlyList<UserNotification> toasts)
    {
        _current.Clear();
        _present.Clear();
        foreach (UserNotification toast in toasts)
        {
            uint id;
            try
            {
                id = toast.Id;
            }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                continue;
            }

            _present.Add(id);
            if (!_described.TryGetValue(id, out NotificationInfo? info))
            {
                info = Describe(toast);
                if (info is null)
                {
                    continue;
                }

                _described[id] = info;
            }

            _current.Add(info);
        }

        // Forget ones that were dismissed, so the cache does not grow and an id that comes back is read again.
        foreach (uint gone in _described.Keys)
        {
            if (!_present.Contains(gone))
            {
                _described.Remove(gone);
            }
        }

        return _current;
    }

    private static NotificationInfo? Describe(UserNotification notification)
    {
        try
        {
            string app = notification.AppInfo?.DisplayInfo?.DisplayName ?? "";
            NotificationBinding? binding = notification.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            string[] texts = binding is null ? [] : [.. binding.GetTextElements().Select(t => t.Text)];
            return new NotificationInfo(notification.Id, app, texts.FirstOrDefault() ?? "", texts.Length > 1 ? string.Join(" ", texts.Skip(1)) : null);
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
