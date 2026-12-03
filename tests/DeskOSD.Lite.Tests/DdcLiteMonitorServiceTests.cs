using DeskOSD.Lite.Core.Models;
using DeskOSD.Lite.Core.Native;
using DeskOSD.Lite.Core.Services;

namespace DeskOSD.Lite.Tests;

public sealed class DdcLiteMonitorServiceTests
{
    [Fact]
    public async Task GetMonitorsAsync_DisambiguatesDuplicateFriendlyNamesWithNumberSuffix()
    {
        var backend = new FakeDdcBackend(
            new EnumeratedPhysicalMonitor("DISPLAY1#0", "LG 27GL850", "LG 27GL850", @"\\.\DISPLAY1", true, new IntPtr(101)),
            new EnumeratedPhysicalMonitor("DISPLAY2#0", "LG 27GL850", "LG 27GL850", @"\\.\DISPLAY2", false, new IntPtr(102)));

        await using var service = new DdcLiteMonitorService(backend, commandPacing: TimeSpan.Zero);
        var monitors = await service.GetMonitorsAsync();

        Assert.Equal(2, monitors.Count);
        Assert.Equal("LG 27GL850 #1", monitors[0].FriendlyName);
        Assert.Equal("LG 27GL850 #2", monitors[1].FriendlyName);
    }

    [Fact]
    public async Task ReadBrightnessContrastAsync_ReadsVcp0x10And0x12()
    {
        var handle = new IntPtr(201);
        var backend = new FakeDdcBackend(
            new EnumeratedPhysicalMonitor("DISPLAY1#0", "Dell U2723QE", "Dell U2723QE", @"\\.\DISPLAY1", true, handle));
        backend.SetReadResponse(handle, 0x10, new VcpReadResult(true, 75, 100));
        backend.SetReadResponse(handle, 0x12, new VcpReadResult(true, 50, 100));

        await using var service = new DdcLiteMonitorService(backend, commandPacing: TimeSpan.Zero);
        var monitors = await service.GetMonitorsAsync();
        var state = await service.ReadBrightnessContrastAsync(monitors[0].Id);

        Assert.True(state.SupportsDdcCi);
        Assert.Null(state.ErrorMessage);
        Assert.True(state.Brightness.IsSupported);
        Assert.Equal((ushort)75, state.Brightness.CurrentValue);
        Assert.Equal((ushort)100, state.Brightness.MaxValue);
        Assert.True(state.Contrast.IsSupported);
        Assert.Equal((ushort)50, state.Contrast.CurrentValue);
        Assert.Equal((ushort)100, state.Contrast.MaxValue);
    }

    [Fact]
    public async Task ReadBrightnessContrastAsync_DefaultsMaxTo100WhenHardwareReportsZero()
    {
        var handle = new IntPtr(202);
        var backend = new FakeDdcBackend(
            new EnumeratedPhysicalMonitor("DISPLAY1#0", "ASUS PA279", "ASUS PA279", @"\\.\DISPLAY1", true, handle));
        backend.SetReadResponse(handle, 0x10, new VcpReadResult(true, 40, 0));
        backend.SetReadResponse(handle, 0x12, new VcpReadResult(true, 60, 0));

        await using var service = new DdcLiteMonitorService(backend, commandPacing: TimeSpan.Zero);
        var monitors = await service.GetMonitorsAsync();
        var state = await service.ReadBrightnessContrastAsync(monitors[0].Id);

        Assert.Equal((ushort)100, state.Brightness.MaxValue);
        Assert.Equal((ushort)100, state.Contrast.MaxValue);
    }

    [Fact]
    public async Task ReadBrightnessContrastAsync_SupportsPartialFeatureAvailability()
    {
        var handle = new IntPtr(203);
        var backend = new FakeDdcBackend(
            new EnumeratedPhysicalMonitor("DISPLAY1#0", "Monitor A", "Monitor A", @"\\.\DISPLAY1", true, handle));
        backend.SetReadResponse(handle, 0x10, new VcpReadResult(true, 80, 100));
        backend.SetReadResponse(handle, 0x12, new VcpReadResult(false, 0, 0, "Unsupported"));

        await using var service = new DdcLiteMonitorService(backend, commandPacing: TimeSpan.Zero);
        var monitors = await service.GetMonitorsAsync();
        var state = await service.ReadBrightnessContrastAsync(monitors[0].Id);

        Assert.True(state.SupportsDdcCi);
        Assert.True(state.Brightness.IsSupported);
        Assert.False(state.Contrast.IsSupported);
    }

    [Fact]
    public async Task ReadBrightnessContrastAsync_MarksUnsupportedWhenBothFail()
    {
        var handle = new IntPtr(204);
        var backend = new FakeDdcBackend(
            new EnumeratedPhysicalMonitor("DISPLAY1#0", "Internal Panel", "Generic PnP Monitor", @"\\.\DISPLAY1", true, handle));

        await using var service = new DdcLiteMonitorService(backend, commandPacing: TimeSpan.Zero);
        var monitors = await service.GetMonitorsAsync();
        var state = await service.ReadBrightnessContrastAsync(monitors[0].Id);

        Assert.False(state.SupportsDdcCi);
        Assert.NotNull(state.ErrorMessage);
        Assert.Contains("DDC/CI", state.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("laptop", state.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SetBrightnessAsync_And_SetContrastAsync_WriteExpectedVcpCodes()
    {
        var handle = new IntPtr(205);
        var backend = new FakeDdcBackend(
            new EnumeratedPhysicalMonitor("DISPLAY1#0", "Dell U2723QE", "Dell U2723QE", @"\\.\DISPLAY1", true, handle));

        await using var service = new DdcLiteMonitorService(backend, commandPacing: TimeSpan.Zero);
        var monitors = await service.GetMonitorsAsync();

        var bOk = await service.SetBrightnessAsync(monitors[0].Id, 65, coalesce: false);
        var cOk = await service.SetContrastAsync(monitors[0].Id, 42, coalesce: false);

        Assert.True(bOk);
        Assert.True(cOk);
        Assert.Contains((handle, (byte)0x10, (ushort)65), backend.Writes);
        Assert.Contains((handle, (byte)0x12, (ushort)42), backend.Writes);
    }

    private sealed class FakeDdcBackend(params EnumeratedPhysicalMonitor[] monitors) : IDdcBackend
    {
        private readonly Dictionary<(IntPtr Handle, byte Code), VcpReadResult> _reads = new();
        public List<(IntPtr Handle, byte Code, ushort Value)> Writes { get; } = [];
        public List<IntPtr> DestroyedHandles { get; } = [];

        public void SetReadResponse(IntPtr handle, byte code, VcpReadResult result)
        {
            _reads[(handle, code)] = result;
        }

        public IReadOnlyList<EnumeratedPhysicalMonitor> EnumerateMonitors() => monitors;

        public void DestroyMonitorHandle(IntPtr handle) => DestroyedHandles.Add(handle);

        public VcpReadResult GetVcpFeature(IntPtr handle, byte vcpCode) =>
            _reads.TryGetValue((handle, vcpCode), out var result)
                ? result
                : new VcpReadResult(false, 0, 0, "Not supported");

        public bool SetVcpFeature(IntPtr handle, byte vcpCode, ushort newValue)
        {
            Writes.Add((handle, vcpCode, newValue));
            return true;
        }
    }
}
