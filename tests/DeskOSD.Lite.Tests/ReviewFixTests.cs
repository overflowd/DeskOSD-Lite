using DeskOSD.Lite.App.Services;

namespace DeskOSD.Lite.Tests;

public sealed class ReviewFixTests
{
    [Theory]
    [InlineData("ApplicationFrameWindow", false)]
    [InlineData("Windows.UI.Core.CoreWindow", false)]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    public void FullscreenExemptClass_DoesNotExemptUwpAppsAndGames(string className, bool expectedExempt)
    {
        Assert.Equal(expectedExempt, Win32TaskbarAnchorService.IsFullscreenExemptClass(className));
    }

    [Fact]
    public void ToPhysicalPixelRect_ConvertsDipsAt150PercentWithoutRoundingDrift()
    {
        var dip = new DipRect(1624, 1038, 32, 36);
        var px = TaskbarPositionCalculator.ToPhysicalPixelRect(dip, 1.5);

        Assert.Equal(2436, px.Left);
        Assert.Equal(1557, px.Top);
        Assert.Equal(2484, px.Right);
        Assert.Equal(1611, px.Bottom);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void ShouldPromoteZOrder_SkipsWhenMenuOpenOrAlreadyAboveTaskbar(
        bool isOverlayPopupOpen,
        bool isAboveTaskbar,
        bool expectedPromote)
    {
        Assert.Equal(expectedPromote, Win32TaskbarAnchorService.ShouldPromoteZOrder(isOverlayPopupOpen, isAboveTaskbar));
    }

    [Fact]
    public void SingleInstanceService_RecoversFromAbandonedMutex()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var mutexName = $@"Local\DeskOSD_Lite_Test_Abandoned_{suffix}";
        var pipeName = $"DeskOSD_Lite_Test_Pipe_{suffix}";

        // Acquire the mutex on a background thread and let it terminate without releasing it
        var abandonThread = new Thread(() =>
        {
            var m = new Mutex(initiallyOwned: true, mutexName, out _);
            GC.KeepAlive(m);
        });
        abandonThread.Start();
        abandonThread.Join();

        using var service = new SingleInstanceService(mutexName, pipeName);
        Assert.True(service.TryAcquirePrimaryInstance());
    }

    [Theory]
    [InlineData("XamlExplorerHostIslandWindow", true)]
    [InlineData("MultitaskingViewFrame", true)]
    [InlineData("TaskSwitcherWnd", true)]
    [InlineData("TaskSwitcherOverlayWnd", true)]
    [InlineData("Windows.UI.Core.CoreWindow", false)]
    [InlineData("Shell_TrayWnd", false)]
    public void IsTaskSwitcherClass_MatchesWindowsAltTabOverlaysOnly(string className, bool expected)
    {
        Assert.Equal(expected, Win32TaskbarAnchorService.IsTaskSwitcherClass(className));
    }

    [Fact]
    public void IsAllowedSiblingRoot_AcceptsOnlyTopLevelOrTaskbarDescendant()
    {
        var tray = new IntPtr(65778);
        var widget = new IntPtr(1836298);
        var otherApp = new IntPtr(999999);

        Assert.True(Win32TaskbarAnchorService.IsAllowedSiblingRoot(widget, widget, tray));
        Assert.True(Win32TaskbarAnchorService.IsAllowedSiblingRoot(widget, tray, tray));
        Assert.False(Win32TaskbarAnchorService.IsAllowedSiblingRoot(widget, otherApp, tray));
        Assert.False(Win32TaskbarAnchorService.IsAllowedSiblingRoot(widget, IntPtr.Zero, tray));
    }

    [Fact]
    public void IsWithinTaskbarBand_AcceptsTaskbarWidgetAndRejectsFloatingBarAboveTaskbar()
    {
        var taskbar = new PixelRect(0, 1380, 2560, 1440);
        var batteryWidget = new PixelRect(2176, 1380, 2248, 1440);
        var floatingBarAbove = new PixelRect(1800, 1330, 2100, 1382);

        Assert.True(Win32TaskbarAnchorService.IsWithinTaskbarBand(batteryWidget, taskbar, TaskbarEdge.Bottom));
        Assert.False(Win32TaskbarAnchorService.IsWithinTaskbarBand(floatingBarAbove, taskbar, TaskbarEdge.Bottom));
    }
}
