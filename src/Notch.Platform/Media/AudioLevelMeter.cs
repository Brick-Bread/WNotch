using NAudio.CoreAudioApi;

namespace Notch.Platform.Media;

/// <summary>
/// Reads how loud the default output is right now (the peak meter the volume mixer shows).
/// Cheap enough to call every frame; it does not capture any audio.
/// </summary>
/// <remarks>
/// Finding the output device is a call into the audio service that can take a while, and the device can change at
/// any time. So the meter is read on a background thread of its own, which also looks the device up, while the
/// caller only picks up the last reading. The thread runs while someone reads, and ends a moment after they stop.
/// </remarks>
public sealed class AudioLevelMeter : IDisposable
{
    // The default device can change at any time; re-resolving it occasionally is simpler than watching for it.
    private static readonly TimeSpan DeviceRefresh = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan DeviceRetry = TimeSpan.FromSeconds(1);

    // About twice the rate the glow reads at, so a reading is never much older than a frame.
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(25);

    // How long the thread keeps going after the last read.
    private const long IdleMilliseconds = 1000;

    private readonly object _gate = new();
    private volatile float _peak;
    private long _lastReadAt;
    private bool _polling;
    private volatile bool _disposed;

    /// <summary>Peak level the meter last saw, 0..1. Zero when there is no output device, and at first, until the meter has been read.</summary>
    public float Read()
    {
        Volatile.Write(ref _lastReadAt, Environment.TickCount64);
        lock (_gate)
        {
            if (!_polling && !_disposed)
            {
                _polling = true;
                new Thread(Poll) { IsBackground = true, Name = "Audio level meter" }.Start();
            }
        }

        return _peak;
    }

    public void Dispose() => _disposed = true;

    private void Poll()
    {
        MMDeviceEnumerator? enumerator = null;
        MMDevice? device = null;
        DateTime refreshAt = default;
        bool handedBack = false;
        try
        {
            while (!_disposed)
            {
                lock (_gate)
                {
                    if (Environment.TickCount64 - Volatile.Read(ref _lastReadAt) > IdleMilliseconds)
                    {
                        // Under the lock, so a read that comes now sees the thread gone and starts another.
                        _polling = false;
                        handedBack = true;
                        _peak = 0;
                        return;
                    }
                }

                try
                {
                    if (DateTime.UtcNow >= refreshAt)
                    {
                        enumerator ??= new MMDeviceEnumerator();
                        device?.Dispose();
                        device = enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out MMDevice found) ? found : null;

                        // With nothing to play through, looked for again soon, but not on every pass.
                        refreshAt = DateTime.UtcNow + (device is null ? DeviceRetry : DeviceRefresh);
                    }

                    _peak = device?.AudioMeterInformation.MasterPeakValue ?? 0;
                }
                catch (Exception)
                {
                    // The device disappeared mid-read; look it up again on the next pass.
                    device = null;
                    refreshAt = DateTime.UtcNow + DeviceRetry;
                    _peak = 0;
                }

                Thread.Sleep(PollInterval);
            }
        }
        finally
        {
            // The audio objects are released on the thread that made them.
            device?.Dispose();
            enumerator?.Dispose();

            // Left by dispose or a failure; a thread that went idle already said so, and a new one may be running.
            if (!handedBack)
            {
                lock (_gate)
                {
                    _polling = false;
                }
            }
        }
    }
}
