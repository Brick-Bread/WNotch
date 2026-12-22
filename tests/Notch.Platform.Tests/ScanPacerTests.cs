using Notch.Platform.Agents;

namespace Notch.Platform.Tests;

public class ScanPacerTests
{
    private static readonly TimeSpan Fast = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(10);
    private static readonly DateTime T = new(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Slows_down_once_nothing_changed_for_a_while_and_speeds_up_on_a_change()
    {
        var pacer = new ScanPacer(Fast, Slow, TimeSpan.FromSeconds(30));
        Assert.Equal(Fast, pacer.Next(1, watching: false, T));
        Assert.Equal(Fast, pacer.Next(1, watching: false, T.AddSeconds(29)));
        Assert.Equal(Slow, pacer.Next(1, watching: false, T.AddSeconds(30)));
        Assert.Equal(Fast, pacer.Next(2, watching: false, T.AddSeconds(40)));
    }

    [Fact]
    public void Stays_fast_while_something_is_watched()
    {
        var pacer = new ScanPacer(Fast, Slow, TimeSpan.FromSeconds(30));
        pacer.Next(1, watching: true, T);
        Assert.Equal(Fast, pacer.Next(1, watching: true, T.AddMinutes(5)));
    }
}
