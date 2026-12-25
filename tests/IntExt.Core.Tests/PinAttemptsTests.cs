using IntExt.Core.Security;

namespace IntExt.Core.Tests;

public class PinAttemptsTests
{
    [Fact]
    public void Wait_starts_after_five_errors_grows_and_ends_only_with_time_or_the_right_pin()
    {
        var now = TimeSpan.FromHours(1);
        var attempts = new PinAttempts(() => now);
        for (var i = 1; i < PinAttempts.Free; i++) attempts.Failed();
        Assert.Equal(TimeSpan.Zero, attempts.Wait);

        attempts.Failed();
        Assert.Equal(TimeSpan.FromSeconds(5), attempts.Wait);
        now += TimeSpan.FromSeconds(2);
        Assert.Equal(TimeSpan.FromSeconds(3), attempts.Wait); // una finestra riaperta trova l'attesa che resta
        now += TimeSpan.FromSeconds(3);
        Assert.Equal(TimeSpan.Zero, attempts.Wait);

        attempts.Failed();
        Assert.Equal(TimeSpan.FromSeconds(6), attempts.Wait);
        for (var i = 0; i < 200; i++) attempts.Failed();
        Assert.Equal(PinAttempts.MaxWait, attempts.Wait);

        attempts.Reset();
        Assert.Equal(TimeSpan.Zero, attempts.Wait);
        attempts.Failed();
        Assert.Equal(TimeSpan.Zero, attempts.Wait);
    }
}
