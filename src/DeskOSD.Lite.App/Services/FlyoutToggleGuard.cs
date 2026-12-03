namespace DeskOSD.Lite.App.Services;

public sealed class FlyoutToggleGuard
{
    private static readonly TimeSpan SuppressionWindow = TimeSpan.FromMilliseconds(250);

    private DateTimeOffset? _lastWidgetDismissalUtc;

    public void RecordDismissal(DateTimeOffset now, bool cursorWasOverWidget)
    {
        _lastWidgetDismissalUtc = cursorWasOverWidget ? now : null;
    }

    public bool ShouldSuppressOpen(DateTimeOffset now)
    {
        if (_lastWidgetDismissalUtc is null)
        {
            return false;
        }

        var elapsed = now - _lastWidgetDismissalUtc.Value;
        return elapsed >= TimeSpan.Zero && elapsed < SuppressionWindow;
    }
}
