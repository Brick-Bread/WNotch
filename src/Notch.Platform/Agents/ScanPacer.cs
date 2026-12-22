namespace Notch.Platform.Agents;

/// <summary>
/// How long to wait before looking at the running programs again: often while something is going on or has
/// just changed, less often once everything has stayed as it was for a while, as it does most of the day.
/// </summary>
/// <param name="fast">The wait while something is happening.</param>
/// <param name="slow">The wait once all has been quiet for <paramref name="settle"/>.</param>
/// <param name="settle">How long nothing must change before the slow wait is used.</param>
public sealed class ScanPacer(TimeSpan fast, TimeSpan slow, TimeSpan settle)
{
    private int? _last;
    private DateTime _changedAt;

    /// <summary>The wait after a scan that found <paramref name="signature"/>, which differs whenever what it found does.</summary>
    /// <param name="watching">True while something found needs following closely, such as an agent at work.</param>
    public TimeSpan Next(int signature, bool watching, DateTime now)
    {
        if (_last != signature)
        {
            _last = signature;
            _changedAt = now;
        }

        return watching || now - _changedAt < settle ? fast : slow;
    }
}
