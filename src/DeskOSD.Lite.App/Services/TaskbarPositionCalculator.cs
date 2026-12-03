namespace DeskOSD.Lite.App.Services;

public enum TaskbarEdge
{
    Bottom,
    Top,
    Left,
    Right
}

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool IntersectsWith(PixelRect other) =>
        !IsEmpty && !other.IsEmpty
        && Left < other.Right && Right > other.Left
        && Top < other.Bottom && Bottom > other.Top;
}

public readonly record struct DipRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public double CenterX => Left + (Width / 2.0);
    public double CenterY => Top + (Height / 2.0);
}

public sealed record TaskbarLayoutSnapshot(
    bool IsTaskbarVisible,
    bool IsFullscreenOccluded,
    TaskbarEdge Edge,
    PixelRect PrimaryMonitorBounds,
    PixelRect PrimaryWorkArea,
    PixelRect TaskbarRect,
    PixelRect TrayNotifyRect,
    IReadOnlyList<PixelRect> SiblingWidgetRects,
    double DpiScale);

public sealed record WidgetAnchorResult(
    bool IsVisible,
    DipRect WidgetRect,
    TaskbarEdge Edge);

public static class TaskbarPositionCalculator
{
    public const double HorizontalWidgetWidthDip = 32.0;
    public const double HorizontalWidgetHeightDip = 36.0;
    public const double VerticalWidgetWidthDip = 36.0;
    public const double VerticalWidgetHeightDip = 32.0;
    public const double SiblingGapDip = 4.0;
    public const double TaskbarEdgeMarginDip = 4.0;
    public const double FlyoutTaskbarGapDip = 8.0;
    public const double WorkAreaEdgeMarginDip = 8.0;
    private const double FallbackTrayExtentDip = 220.0;
    private const int MaxSiblingShiftIterations = 16;

    public static WidgetAnchorResult CalculateWidgetPosition(
        TaskbarLayoutSnapshot snapshot,
        double manualOffsetDip)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (!snapshot.IsTaskbarVisible || snapshot.IsFullscreenOccluded || snapshot.TaskbarRect.IsEmpty)
        {
            return new WidgetAnchorResult(false, default, snapshot.Edge);
        }

        var scale = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
        var taskbarDip = ToDipRect(snapshot.TaskbarRect, scale);
        var trayDip = snapshot.TrayNotifyRect.IsEmpty ? (DipRect?)null : ToDipRect(snapshot.TrayNotifyRect, scale);

        var isHorizontal = snapshot.Edge is TaskbarEdge.Bottom or TaskbarEdge.Top;

        if (isHorizontal)
        {
            var widgetWidth = HorizontalWidgetWidthDip;
            var widgetHeight = Math.Min(HorizontalWidgetHeightDip, Math.Max(20.0, taskbarDip.Height - 4.0));
            var widgetTop = taskbarDip.Top + ((taskbarDip.Height - widgetHeight) / 2.0);

            var anchorRight = trayDip.HasValue
                ? trayDip.Value.Left
                : taskbarDip.Right - FallbackTrayExtentDip;

            var proposedLeft = anchorRight - SiblingGapDip - widgetWidth;
            proposedLeft = AvoidSiblingsHorizontal(proposedLeft, widgetTop, widgetWidth, widgetHeight, snapshot.SiblingWidgetRects, scale);

            var finalLeft = proposedLeft + manualOffsetDip;
            var minLeft = taskbarDip.Left + TaskbarEdgeMarginDip;
            var maxLeft = Math.Max(minLeft, taskbarDip.Right - widgetWidth - TaskbarEdgeMarginDip);
            finalLeft = Math.Clamp(finalLeft, minLeft, maxLeft);

            return new WidgetAnchorResult(
                true,
                new DipRect(finalLeft, widgetTop, widgetWidth, widgetHeight),
                snapshot.Edge);
        }
        else
        {
            var widgetWidth = Math.Min(VerticalWidgetWidthDip, Math.Max(20.0, taskbarDip.Width - 4.0));
            var widgetHeight = VerticalWidgetHeightDip;
            var widgetLeft = taskbarDip.Left + ((taskbarDip.Width - widgetWidth) / 2.0);

            var anchorBottom = trayDip.HasValue
                ? trayDip.Value.Top
                : taskbarDip.Bottom - FallbackTrayExtentDip;

            var proposedTop = anchorBottom - SiblingGapDip - widgetHeight;
            proposedTop = AvoidSiblingsVertical(widgetLeft, proposedTop, widgetWidth, widgetHeight, snapshot.SiblingWidgetRects, scale);

            var finalTop = proposedTop + manualOffsetDip;
            var minTop = taskbarDip.Top + TaskbarEdgeMarginDip;
            var maxTop = Math.Max(minTop, taskbarDip.Bottom - widgetHeight - TaskbarEdgeMarginDip);
            finalTop = Math.Clamp(finalTop, minTop, maxTop);

            return new WidgetAnchorResult(
                true,
                new DipRect(widgetLeft, finalTop, widgetWidth, widgetHeight),
                snapshot.Edge);
        }
    }

    public static DipRect CalculateFlyoutPosition(
        TaskbarLayoutSnapshot snapshot,
        DipRect widgetRectDip,
        double flyoutWidthDip,
        double flyoutHeightDip)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var scale = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
        var taskbarDip = ToDipRect(snapshot.TaskbarRect, scale);
        var workAreaDip = snapshot.PrimaryWorkArea.IsEmpty
            ? ToDipRect(snapshot.PrimaryMonitorBounds, scale)
            : ToDipRect(snapshot.PrimaryWorkArea, scale);

        double left;
        double top;

        switch (snapshot.Edge)
        {
            case TaskbarEdge.Top:
                left = widgetRectDip.CenterX - (flyoutWidthDip / 2.0);
                top = taskbarDip.Bottom + FlyoutTaskbarGapDip;
                left = ClampAxis(left, workAreaDip.Left + WorkAreaEdgeMarginDip, workAreaDip.Right - flyoutWidthDip - WorkAreaEdgeMarginDip);
                top = ClampAxis(top, workAreaDip.Top + WorkAreaEdgeMarginDip, workAreaDip.Bottom - flyoutHeightDip - WorkAreaEdgeMarginDip);
                break;

            case TaskbarEdge.Left:
                left = taskbarDip.Right + FlyoutTaskbarGapDip;
                top = widgetRectDip.CenterY - (flyoutHeightDip / 2.0);
                left = ClampAxis(left, workAreaDip.Left + WorkAreaEdgeMarginDip, workAreaDip.Right - flyoutWidthDip - WorkAreaEdgeMarginDip);
                top = ClampAxis(top, workAreaDip.Top + WorkAreaEdgeMarginDip, workAreaDip.Bottom - flyoutHeightDip - WorkAreaEdgeMarginDip);
                break;

            case TaskbarEdge.Right:
                left = taskbarDip.Left - FlyoutTaskbarGapDip - flyoutWidthDip;
                top = widgetRectDip.CenterY - (flyoutHeightDip / 2.0);
                left = ClampAxis(left, workAreaDip.Left + WorkAreaEdgeMarginDip, workAreaDip.Right - flyoutWidthDip - WorkAreaEdgeMarginDip);
                top = ClampAxis(top, workAreaDip.Top + WorkAreaEdgeMarginDip, workAreaDip.Bottom - flyoutHeightDip - WorkAreaEdgeMarginDip);
                break;

            case TaskbarEdge.Bottom:
            default:
                left = widgetRectDip.CenterX - (flyoutWidthDip / 2.0);
                top = taskbarDip.Top - FlyoutTaskbarGapDip - flyoutHeightDip;
                left = ClampAxis(left, workAreaDip.Left + WorkAreaEdgeMarginDip, workAreaDip.Right - flyoutWidthDip - WorkAreaEdgeMarginDip);
                top = ClampAxis(top, workAreaDip.Top + WorkAreaEdgeMarginDip, workAreaDip.Bottom - flyoutHeightDip - WorkAreaEdgeMarginDip);
                break;
        }

        return new DipRect(left, top, flyoutWidthDip, flyoutHeightDip);
    }

    private static double AvoidSiblingsHorizontal(
        double proposedLeftDip,
        double widgetTopDip,
        double widgetWidthDip,
        double widgetHeightDip,
        IReadOnlyList<PixelRect>? siblingRects,
        double scale)
    {
        if (siblingRects is null || siblingRects.Count == 0)
        {
            return proposedLeftDip;
        }

        var left = proposedLeftDip;
        for (var iteration = 0; iteration < MaxSiblingShiftIterations; iteration++)
        {
            var candidatePx = ToPixelRect(left, widgetTopDip, widgetWidthDip, widgetHeightDip, scale);
            var shifted = false;

            foreach (var sibling in siblingRects)
            {
                if (candidatePx.IntersectsWith(sibling))
                {
                    var siblingLeftDip = sibling.Left / scale;
                    var nextLeft = siblingLeftDip - SiblingGapDip - widgetWidthDip;
                    if (nextLeft < left)
                    {
                        left = nextLeft;
                        shifted = true;
                    }
                }
            }

            if (!shifted)
            {
                break;
            }
        }

        return left;
    }

    private static double AvoidSiblingsVertical(
        double widgetLeftDip,
        double proposedTopDip,
        double widgetWidthDip,
        double widgetHeightDip,
        IReadOnlyList<PixelRect>? siblingRects,
        double scale)
    {
        if (siblingRects is null || siblingRects.Count == 0)
        {
            return proposedTopDip;
        }

        var top = proposedTopDip;
        for (var iteration = 0; iteration < MaxSiblingShiftIterations; iteration++)
        {
            var candidatePx = ToPixelRect(widgetLeftDip, top, widgetWidthDip, widgetHeightDip, scale);
            var shifted = false;

            foreach (var sibling in siblingRects)
            {
                if (candidatePx.IntersectsWith(sibling))
                {
                    var siblingTopDip = sibling.Top / scale;
                    var nextTop = siblingTopDip - SiblingGapDip - widgetHeightDip;
                    if (nextTop < top)
                    {
                        top = nextTop;
                        shifted = true;
                    }
                }
            }

            if (!shifted)
            {
                break;
            }
        }

        return top;
    }

    private static DipRect ToDipRect(PixelRect rect, double scale) =>
        new(rect.Left / scale, rect.Top / scale, rect.Width / scale, rect.Height / scale);

    public static PixelRect ToPhysicalPixelRect(DipRect rect, double dpiScale)
    {
        var scale = dpiScale > 0.1 ? dpiScale : 1.0;
        var left = (int)Math.Round(rect.Left * scale);
        var top = (int)Math.Round(rect.Top * scale);
        var width = Math.Max(1, (int)Math.Round(rect.Width * scale));
        var height = Math.Max(1, (int)Math.Round(rect.Height * scale));
        return new PixelRect(left, top, left + width, top + height);
    }

    private static PixelRect ToPixelRect(double leftDip, double topDip, double widthDip, double heightDip, double scale) =>
        new(
            (int)Math.Floor(leftDip * scale),
            (int)Math.Floor(topDip * scale),
            (int)Math.Ceiling((leftDip + widthDip) * scale),
            (int)Math.Ceiling((topDip + heightDip) * scale));

    private static double ClampAxis(double value, double min, double max) =>
        max < min ? min : Math.Clamp(value, min, max);
}
