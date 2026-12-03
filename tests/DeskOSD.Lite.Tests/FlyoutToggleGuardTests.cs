using DeskOSD.Lite.App.Services;

namespace DeskOSD.Lite.Tests;

public sealed class FlyoutToggleGuardTests
{
    [Fact]
    public void ShouldSuppressOpen_ReturnsTrueWithin250Ms_WhenDismissedByWidgetClick()
    {
        var guard = new FlyoutToggleGuard();
        var t0 = new DateTimeOffset(2026, 12, 3, 19, 0, 0, TimeSpan.Zero);

        guard.RecordDismissal(t0, cursorWasOverWidget: true);

        Assert.True(guard.ShouldSuppressOpen(t0.AddMilliseconds(100)));
        Assert.True(guard.ShouldSuppressOpen(t0.AddMilliseconds(249)));
    }

    [Fact]
    public void ShouldSuppressOpen_ReturnsFalseAfter250Ms_WhenDismissedByWidgetClick()
    {
        var guard = new FlyoutToggleGuard();
        var t0 = new DateTimeOffset(2026, 12, 3, 19, 0, 0, TimeSpan.Zero);

        guard.RecordDismissal(t0, cursorWasOverWidget: true);

        Assert.False(guard.ShouldSuppressOpen(t0.AddMilliseconds(260)));
    }

    [Fact]
    public void ShouldSuppressOpen_ReturnsFalse_WhenDismissedByOutsideClick()
    {
        var guard = new FlyoutToggleGuard();
        var t0 = new DateTimeOffset(2026, 12, 3, 19, 0, 0, TimeSpan.Zero);

        guard.RecordDismissal(t0, cursorWasOverWidget: false);

        Assert.False(guard.ShouldSuppressOpen(t0.AddMilliseconds(10)));
    }
}
