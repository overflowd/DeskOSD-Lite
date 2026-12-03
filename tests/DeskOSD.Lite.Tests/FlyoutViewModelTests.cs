using DeskOSD.Lite.App.ViewModels;
using DeskOSD.Lite.Core.Models;
using DeskOSD.Lite.Core.Services;

namespace DeskOSD.Lite.Tests;

public sealed class FlyoutViewModelTests
{
    [Fact]
    public async Task InitializeAsync_ShowsEmptyState_WhenNoMonitorsDetected()
    {
        var service = new FakeLiteMonitorService();
        var store = new InMemorySettingsStore();
        using var vm = new FlyoutViewModel(service, store, TimeSpan.Zero);

        await vm.InitializeAsync();

        Assert.True(vm.ShowEmptyState);
        Assert.False(vm.ShowSliders);
        Assert.False(vm.ShowDdcWarning);
        Assert.Equal("No monitors detected.", vm.WarningMessage);
    }

    [Fact]
    public async Task InitializeAsync_SingleMonitor_HidesDropdownAndLoadsValues()
    {
        var monitor = new MonitorInfo("DISPLAY1#0", "Dell U2723QE", "Dell U2723QE", @"\\.\DISPLAY1", true);
        var service = new FakeLiteMonitorService(monitor);
        service.SetState(monitor.Id, new MonitorBrightnessContrast(
            monitor,
            new VcpValueState(true, 70, 100),
            new VcpValueState(true, 50, 100),
            SupportsDdcCi: true));

        using var vm = new FlyoutViewModel(service, new InMemorySettingsStore(), TimeSpan.Zero);
        await vm.InitializeAsync();

        Assert.False(vm.HasMultipleMonitors);
        Assert.Equal("Dell U2723QE", vm.SingleMonitorTitle);
        Assert.True(vm.ShowSliders);
        Assert.Equal((ushort)70, vm.Brightness);
        Assert.Equal((ushort)100, vm.BrightnessMax);
        Assert.Equal((ushort)50, vm.Contrast);
        Assert.Equal((ushort)100, vm.ContrastMax);
    }

    [Fact]
    public async Task InitializeAsync_MultipleMonitors_ShowsDropdownAndRestoresSavedSelection()
    {
        var m1 = new MonitorInfo("DISPLAY1#0", "LG 27GL850 #1", "LG", @"\\.\DISPLAY1", true);
        var m2 = new MonitorInfo("DISPLAY2#0", "LG 27GL850 #2", "LG", @"\\.\DISPLAY2", false);
        var service = new FakeLiteMonitorService(m1, m2);
        service.SetState(m1.Id, new MonitorBrightnessContrast(m1, new VcpValueState(true, 80, 100), new VcpValueState(true, 60, 100), true));
        service.SetState(m2.Id, new MonitorBrightnessContrast(m2, new VcpValueState(true, 35, 100), new VcpValueState(true, 45, 100), true));

        var store = new InMemorySettingsStore(new LiteSettings(SelectedMonitorId: m2.Id, ManualOffset: -20));
        using var vm = new FlyoutViewModel(service, store, TimeSpan.Zero);

        await vm.InitializeAsync();

        Assert.True(vm.HasMultipleMonitors);
        Assert.Equal(m2.Id, vm.SelectedMonitor?.Id);
        Assert.Equal((ushort)35, vm.Brightness);
        Assert.Equal((ushort)45, vm.Contrast);
    }

    [Fact]
    public async Task ChangingBrightnessAndContrast_DebouncesAndWritesCoalescedValues()
    {
        var monitor = new MonitorInfo("DISPLAY1#0", "Dell U2723QE", "Dell", @"\\.\DISPLAY1", true);
        var service = new FakeLiteMonitorService(monitor);
        service.SetState(monitor.Id, new MonitorBrightnessContrast(monitor, new VcpValueState(true, 50, 100), new VcpValueState(true, 50, 100), true));

        using var vm = new FlyoutViewModel(service, new InMemorySettingsStore(), TimeSpan.FromMilliseconds(25));
        await vm.InitializeAsync();

        vm.Brightness = 60;
        vm.Brightness = 72;
        vm.Brightness = 80;
        vm.Contrast = 40;
        vm.Contrast = 44;

        await Task.Delay(90);
        await vm.FlushPendingWritesAsync();

        Assert.Contains((monitor.Id, (byte)0x10, (ushort)80), service.Writes);
        Assert.DoesNotContain((monitor.Id, (byte)0x10, (ushort)60), service.Writes);
        Assert.Contains((monitor.Id, (byte)0x12, (ushort)44), service.Writes);
    }

    [Fact]
    public async Task FlushPendingWrites_SendsFinalValueImmediately()
    {
        var monitor = new MonitorInfo("DISPLAY1#0", "Dell U2723QE", "Dell", @"\\.\DISPLAY1", true);
        var service = new FakeLiteMonitorService(monitor);
        service.SetState(monitor.Id, new MonitorBrightnessContrast(monitor, new VcpValueState(true, 50, 100), new VcpValueState(true, 50, 100), true));

        using var vm = new FlyoutViewModel(service, new InMemorySettingsStore(), TimeSpan.FromMilliseconds(500));
        await vm.InitializeAsync();

        vm.Brightness = 91;
        await vm.FlushPendingWritesAsync();

        Assert.Single(service.Writes);
        Assert.Equal((monitor.Id, (byte)0x10, (ushort)91), service.Writes[0]);
    }

    [Fact]
    public async Task WriteFailure_RevertsSliderAndSetsEnglishStatusMessage()
    {
        var monitor = new MonitorInfo("DISPLAY1#0", "Dell U2723QE", "Dell", @"\\.\DISPLAY1", true);
        var service = new FakeLiteMonitorService(monitor) { FailWrites = true };
        service.SetState(monitor.Id, new MonitorBrightnessContrast(monitor, new VcpValueState(true, 65, 100), new VcpValueState(true, 50, 100), true));

        using var vm = new FlyoutViewModel(service, new InMemorySettingsStore(), TimeSpan.Zero);
        await vm.InitializeAsync();

        vm.Brightness = 20;
        await vm.FlushPendingWritesAsync();

        Assert.Equal((ushort)65, vm.Brightness);
        Assert.True(vm.HasStatusMessage);
        Assert.Contains("Brightness", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PartialDdcSupport_DisablesOnlyUnavailableSlider()
    {
        var monitor = new MonitorInfo("DISPLAY1#0", "Monitor X", "Monitor X", @"\\.\DISPLAY1", true);
        var service = new FakeLiteMonitorService(monitor);
        service.SetState(monitor.Id, new MonitorBrightnessContrast(
            monitor,
            new VcpValueState(true, 75, 100),
            new VcpValueState(false, 0, 100),
            SupportsDdcCi: true));

        using var vm = new FlyoutViewModel(service, new InMemorySettingsStore(), TimeSpan.Zero);
        await vm.InitializeAsync();

        Assert.True(vm.ShowSliders);
        Assert.True(vm.IsBrightnessAvailable);
        Assert.False(vm.IsContrastAvailable);
    }

    [Fact]
    public async Task UnsupportedDdc_ShowsWarningInsteadOfSliders()
    {
        var monitor = new MonitorInfo("DISPLAY1#0", "Built-in Display", "Generic", @"\\.\DISPLAY1", true);
        var service = new FakeLiteMonitorService(monitor);
        service.SetState(monitor.Id, new MonitorBrightnessContrast(
            monitor,
            new VcpValueState(false, 0, 100),
            new VcpValueState(false, 0, 100),
            SupportsDdcCi: false,
            ErrorMessage: "This display did not respond to DDC/CI."));

        using var vm = new FlyoutViewModel(service, new InMemorySettingsStore(), TimeSpan.Zero);
        await vm.InitializeAsync();

        Assert.True(vm.ShowDdcWarning);
        Assert.False(vm.ShowSliders);
        Assert.Contains("DDC/CI", vm.WarningMessage);
    }

    [Fact]
    public async Task RefreshActiveMonitorValuesAsync_UpdatesSlidersWithoutReEnumeratingMonitors()
    {
        var monitor = new MonitorInfo("DISPLAY1#0", "Dell U2723QE", "Dell", @"\\.\DISPLAY1", true);
        var service = new FakeLiteMonitorService(monitor);
        service.SetState(monitor.Id, new MonitorBrightnessContrast(monitor, new VcpValueState(true, 70, 100), new VcpValueState(true, 50, 100), true));

        using var vm = new FlyoutViewModel(service, new InMemorySettingsStore(), TimeSpan.Zero);
        await vm.InitializeAsync();
        Assert.Equal(1, service.EnumerateCallCount);

        service.SetState(monitor.Id, new MonitorBrightnessContrast(monitor, new VcpValueState(true, 45, 100), new VcpValueState(true, 55, 100), true));
        await vm.RefreshActiveMonitorValuesAsync();

        Assert.Equal(1, service.EnumerateCallCount);
        Assert.Equal((ushort)45, vm.Brightness);
        Assert.Equal((ushort)55, vm.Contrast);
        Assert.Empty(service.Writes);
    }

    [Fact]
    public async Task SwitchingMonitor_FlushesPendingWritesForPreviousMonitor()
    {
        var m1 = new MonitorInfo("DISPLAY1#0", "Monitor 1", "M1", @"\\.\DISPLAY1", true);
        var m2 = new MonitorInfo("DISPLAY2#0", "Monitor 2", "M2", @"\\.\DISPLAY2", false);
        var service = new FakeLiteMonitorService(m1, m2);
        service.SetState(m1.Id, new MonitorBrightnessContrast(m1, new VcpValueState(true, 50, 100), new VcpValueState(true, 50, 100), true));
        service.SetState(m2.Id, new MonitorBrightnessContrast(m2, new VcpValueState(true, 80, 100), new VcpValueState(true, 60, 100), true));

        using var vm = new FlyoutViewModel(service, new InMemorySettingsStore(), TimeSpan.FromMilliseconds(500));
        await vm.InitializeAsync();

        vm.Brightness = 33;
        vm.SelectedMonitor = m2;

        await vm.FlushPendingWritesAsync();

        Assert.Contains((m1.Id, (byte)0x10, (ushort)33), service.Writes);
        Assert.DoesNotContain((m2.Id, (byte)0x10, (ushort)33), service.Writes);
    }

    private sealed class FakeLiteMonitorService(params MonitorInfo[] monitors) : ILiteMonitorService
    {
        private readonly Dictionary<string, MonitorBrightnessContrast> _states = new();
        public List<(string MonitorId, byte Code, ushort Value)> Writes { get; } = [];
        public int EnumerateCallCount { get; private set; }
        public bool FailWrites { get; set; }

        public void SetState(string monitorId, MonitorBrightnessContrast state) => _states[monitorId] = state;

        public Task<IReadOnlyList<MonitorInfo>> GetMonitorsAsync(CancellationToken cancellationToken = default)
        {
            EnumerateCallCount++;
            return Task.FromResult<IReadOnlyList<MonitorInfo>>(monitors);
        }

        public Task<MonitorBrightnessContrast> ReadBrightnessContrastAsync(string monitorId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_states[monitorId]);

        public Task<bool> SetBrightnessAsync(string monitorId, ushort value, bool coalesce = true, CancellationToken cancellationToken = default)
        {
            Writes.Add((monitorId, 0x10, value));
            return Task.FromResult(!FailWrites);
        }

        public Task<bool> SetContrastAsync(string monitorId, ushort value, bool coalesce = true, CancellationToken cancellationToken = default)
        {
            Writes.Add((monitorId, 0x12, value));
            return Task.FromResult(!FailWrites);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class InMemorySettingsStore(LiteSettings? initial = null) : ISettingsStore
    {
        public LiteSettings Current { get; private set; } = initial ?? new LiteSettings();
        public LiteSettings Load() => Current;
        public void Save(LiteSettings settings) => Current = settings;
    }
}
