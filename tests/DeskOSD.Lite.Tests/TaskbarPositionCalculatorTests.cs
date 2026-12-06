using DeskOSD.Lite.App.Services;

namespace DeskOSD.Lite.Tests;

public sealed class TaskbarPositionCalculatorTests
{
    private static TaskbarLayoutSnapshot CreateBottomSnapshot(
        PixelRect? trayRect = null,
        IReadOnlyList<PixelRect>? siblings = null,
        double dpiScale = 1.0,
        bool isTaskbarVisible = true,
        bool isFullscreen = false)
    {
        var width = (int)(1920 * dpiScale);
        var height = (int)(1080 * dpiScale);
        var barHeight = (int)(48 * dpiScale);
        var defaultTray = new PixelRect((int)(1660 * dpiScale), height - barHeight, width, height);

        return new TaskbarLayoutSnapshot(
            IsTaskbarVisible: isTaskbarVisible,
            IsFullscreenOccluded: isFullscreen,
            Edge: TaskbarEdge.Bottom,
            PrimaryMonitorBounds: new PixelRect(0, 0, width, height),
            PrimaryWorkArea: new PixelRect(0, 0, width, height - barHeight),
            TaskbarRect: new PixelRect(0, height - barHeight, width, height),
            TrayNotifyRect: trayRect ?? defaultTray,
            SiblingWidgetRects: siblings ?? [],
            DpiScale: dpiScale);
    }

    [Fact]
    public void BottomTaskbar_AnchorsImmediatelyLeftOfTrayNotifyWnd()
    {
        var snapshot = CreateBottomSnapshot();

        var result = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, manualOffsetDip: 0);

        Assert.True(result.IsVisible);
        Assert.Equal(TaskbarEdge.Bottom, result.Edge);
        Assert.Equal(32, result.WidgetRect.Width);
        Assert.Equal(36, result.WidgetRect.Height);
        // 1660 - 4 (gap) - 32 (width) = 1624
        Assert.Equal(1624, result.WidgetRect.Left, 1);
        // Vertically centered in 1032..1080 -> 1032 + (48 - 36)/2 = 1038
        Assert.Equal(1038, result.WidgetRect.Top, 1);
    }

    [Fact]
    public void ConvertsPhysicalPixelsToDipsAt150PercentScaling()
    {
        var snapshot = CreateBottomSnapshot(dpiScale: 1.5);

        var result = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, manualOffsetDip: 0);

        Assert.True(result.IsVisible);
        Assert.Equal(1624, result.WidgetRect.Left, 1);
        Assert.Equal(1038, result.WidgetRect.Top, 1);
        Assert.Equal(32, result.WidgetRect.Width, 1);
        Assert.Equal(36, result.WidgetRect.Height, 1);
    }

    [Fact]
    public void AvoidsSingleSiblingWidget()
    {
        var mouseBatteryWidget = new PixelRect(1570, 1036, 1654, 1076);
        var snapshot = CreateBottomSnapshot(siblings: [mouseBatteryWidget]);

        var result = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, manualOffsetDip: 0);

        Assert.True(result.IsVisible);
        // 1570 - 4 (gap) - 32 (width) = 1534
        Assert.Equal(1534, result.WidgetRect.Left, 1);
    }

    [Fact]
    public void AvoidsChainedSiblingWidgets()
    {
        var mouseWidget = new PixelRect(1580, 1036, 1654, 1076);
        var netWidget = new PixelRect(1500, 1036, 1574, 1076);
        var snapshot = CreateBottomSnapshot(siblings: [mouseWidget, netWidget]);

        var result = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, manualOffsetDip: 0);

        Assert.True(result.IsVisible);
        // 1500 - 4 - 32 = 1464
        Assert.Equal(1464, result.WidgetRect.Left, 1);
    }

    [Fact]
    public void AppliesManualOffsetAndClampsInsideTaskbarBounds()
    {
        var snapshot = CreateBottomSnapshot();

        var shifted = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, manualOffsetDip: -50);
        Assert.Equal(1574, shifted.WidgetRect.Left, 1);

        var clampedLeft = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, manualOffsetDip: -5000);
        Assert.Equal(4, clampedLeft.WidgetRect.Left, 1);

        var clampedRight = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, manualOffsetDip: 5000);
        Assert.Equal(1920 - 32 - 4, clampedRight.WidgetRect.Left, 1);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void HidesWidget_WhenTaskbarHiddenOrFullscreenOccluded(bool isVisible, bool isFullscreen)
    {
        var snapshot = CreateBottomSnapshot(isTaskbarVisible: isVisible, isFullscreen: isFullscreen);

        var result = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, manualOffsetDip: 0);

        Assert.False(result.IsVisible);
    }

    [Fact]
    public void TopLeftRightTaskbars_CalculateAxisAwareWidgetPositions()
    {
        var topSnapshot = new TaskbarLayoutSnapshot(
            true, false, TaskbarEdge.Top,
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(0, 48, 1920, 1080),
            new PixelRect(0, 0, 1920, 48),
            new PixelRect(1660, 0, 1920, 48),
            [], 1.0);
        var topResult = TaskbarPositionCalculator.CalculateWidgetPosition(topSnapshot, 0);
        Assert.Equal(1624, topResult.WidgetRect.Left, 1);
        Assert.Equal(6, topResult.WidgetRect.Top, 1);

        var leftSnapshot = new TaskbarLayoutSnapshot(
            true, false, TaskbarEdge.Left,
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(62, 0, 1920, 1080),
            new PixelRect(0, 0, 62, 1080),
            new PixelRect(0, 900, 62, 1080),
            [], 1.0);
        var leftResult = TaskbarPositionCalculator.CalculateWidgetPosition(leftSnapshot, 0);
        Assert.Equal(36, leftResult.WidgetRect.Width, 1);
        Assert.Equal(32, leftResult.WidgetRect.Height, 1);
        // 900 - 4 - 32 = 864
        Assert.Equal(864, leftResult.WidgetRect.Top, 1);
        // Centered horizontally in 0..62 -> (62 - 36)/2 = 13
        Assert.Equal(13, leftResult.WidgetRect.Left, 1);

        var rightSnapshot = new TaskbarLayoutSnapshot(
            true, false, TaskbarEdge.Right,
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(0, 0, 1858, 1080),
            new PixelRect(1858, 0, 1920, 1080),
            new PixelRect(1858, 900, 1920, 1080),
            [], 1.0);
        var rightResult = TaskbarPositionCalculator.CalculateWidgetPosition(rightSnapshot, 0);
        Assert.Equal(864, rightResult.WidgetRect.Top, 1);
        Assert.Equal(1858 + 13, rightResult.WidgetRect.Left, 1);
    }

    [Fact]
    public void CalculateFlyoutPosition_CentersAboveWidgetAndClampsToWorkAreaRightEdge()
    {
        var snapshot = CreateBottomSnapshot();
        var widgetNearCenter = new DipRect(1500, 1038, 32, 36);
        var flyout = TaskbarPositionCalculator.CalculateFlyoutPosition(snapshot, widgetNearCenter, 312, 190);

        // Centered on 1516 -> 1516 - 156 = 1360
        Assert.Equal(1360, flyout.Left, 1);
        // 1032 - 8 - 190 = 834
        Assert.Equal(834, flyout.Top, 1);

        // Widget very close to right edge -> clamped to 1920 - 312 - 8 = 1600
        var widgetNearRight = new DipRect(1850, 1038, 32, 36);
        var clamped = TaskbarPositionCalculator.CalculateFlyoutPosition(snapshot, widgetNearRight, 312, 190);
        Assert.Equal(1600, clamped.Left, 1);
    }

    [Fact]
    public void CalculateFlyoutPosition_HandlesTopLeftAndRightTaskbars()
    {
        var topSnapshot = new TaskbarLayoutSnapshot(
            true, false, TaskbarEdge.Top,
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(0, 48, 1920, 1080),
            new PixelRect(0, 0, 1920, 48),
            new PixelRect(1660, 0, 1920, 48),
            [], 1.0);
        var topFlyout = TaskbarPositionCalculator.CalculateFlyoutPosition(topSnapshot, new DipRect(1624, 6, 32, 36), 312, 190);
        Assert.Equal(48 + 8, topFlyout.Top, 1);

        var leftSnapshot = new TaskbarLayoutSnapshot(
            true, false, TaskbarEdge.Left,
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(62, 0, 1920, 1080),
            new PixelRect(0, 0, 62, 1080),
            new PixelRect(0, 900, 62, 1080),
            [], 1.0);
        var leftFlyout = TaskbarPositionCalculator.CalculateFlyoutPosition(leftSnapshot, new DipRect(13, 864, 36, 32), 312, 190);
        Assert.Equal(62 + 8, leftFlyout.Left, 1);

        var rightSnapshot = new TaskbarLayoutSnapshot(
            true, false, TaskbarEdge.Right,
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(0, 0, 1858, 1080),
            new PixelRect(1858, 0, 1920, 1080),
            new PixelRect(1858, 900, 1920, 1080),
            [], 1.0);
        var rightFlyout = TaskbarPositionCalculator.CalculateFlyoutPosition(rightSnapshot, new DipRect(1871, 864, 36, 32), 312, 190);
        Assert.Equal(1858 - 8 - 312, rightFlyout.Left, 1);
    }

    [Fact]
    public void AvoidsBatteryHubSiblingAt125PercentWhenFocusAssistExpandsTrayNotify()
    {
        var snapshot = new TaskbarLayoutSnapshot(
            IsTaskbarVisible: true,
            IsFullscreenOccluded: false,
            Edge: TaskbarEdge.Bottom,
            PrimaryMonitorBounds: new PixelRect(0, 0, 2560, 1440),
            PrimaryWorkArea: new PixelRect(0, 0, 2560, 1380),
            TaskbarRect: new PixelRect(0, 1380, 2560, 1440),
            TrayNotifyRect: new PixelRect(2251, 1380, 2560, 1440),
            SiblingWidgetRects: [new PixelRect(2176, 1380, 2248, 1440)],
            DpiScale: 1.25);

        var result = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, manualOffsetDip: 0);
        var phys = TaskbarPositionCalculator.ToPhysicalPixelRect(result.WidgetRect, snapshot.DpiScale);

        Assert.True(result.IsVisible);
        Assert.Equal(2131, phys.Left);
        Assert.Equal(2171, phys.Right);
    }
}
