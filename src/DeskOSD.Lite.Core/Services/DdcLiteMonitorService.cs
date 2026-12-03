using DeskOSD.Lite.Core.Models;
using DeskOSD.Lite.Core.Native;

namespace DeskOSD.Lite.Core.Services;

public sealed class DdcLiteMonitorService : ILiteMonitorService
{
    public const byte BrightnessVcpCode = 0x10;
    public const byte ContrastVcpCode = 0x12;

    private const string UnsupportedDdcMessage =
        "This display did not respond to DDC/CI. Ensure DDC/CI is enabled in your monitor's OSD menu (built-in laptop panels do not support DDC/CI).";

    private readonly IDdcBackend _backend;
    private readonly TimeSpan _commandPacing;
    private readonly SemaphoreSlim _stateLock = new(1, 1);
    private Dictionary<string, ManagedMonitor> _monitors = new(StringComparer.Ordinal);
    private bool _disposed;

    public DdcLiteMonitorService(IDdcBackend backend, TimeSpan? commandPacing = null)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _commandPacing = commandPacing ?? TimeSpan.FromMilliseconds(40);
    }

    public async Task<IReadOnlyList<MonitorInfo>> GetMonitorsAsync(CancellationToken cancellationToken = default)
    {
        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            var oldMonitors = _monitors.Values.ToList();
            _monitors = new Dictionary<string, ManagedMonitor>(StringComparer.Ordinal);

            await DisposeManagedMonitorsAsync(oldMonitors).ConfigureAwait(false);

            var rawList = await Task.Run(_backend.EnumerateMonitors, cancellationToken).ConfigureAwait(false);
            var nameCounts = rawList
                .GroupBy(m => m.FriendlyName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var nameCounters = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var idCounters = new Dictionary<string, int>(StringComparer.Ordinal);
            var infos = new List<MonitorInfo>(rawList.Count);

            foreach (var raw in rawList)
            {
                var displayName = raw.FriendlyName;
                if (nameCounts.TryGetValue(raw.FriendlyName, out var total) && total > 1)
                {
                    var idx = nameCounters.TryGetValue(raw.FriendlyName, out var prev) ? prev + 1 : 1;
                    nameCounters[raw.FriendlyName] = idx;
                    displayName = $"{raw.FriendlyName} #{idx}";
                }

                var uniqueId = raw.Id;
                if (idCounters.TryGetValue(uniqueId, out var idCount))
                {
                    idCount++;
                    idCounters[uniqueId] = idCount;
                    uniqueId = $"{uniqueId}_{idCount}";
                }
                else
                {
                    idCounters[uniqueId] = 1;
                }

                var info = new MonitorInfo(
                    Id: uniqueId,
                    FriendlyName: displayName,
                    RawDescription: raw.RawDescription,
                    DeviceName: raw.DeviceName,
                    IsPrimary: raw.IsPrimary);

                var managed = new ManagedMonitor(
                    info,
                    new PhysicalMonitorHandle(raw.Handle, _backend),
                    new MonitorCommandQueue(_commandPacing, maxRetries: 2, retryDelay: _commandPacing));

                _monitors[uniqueId] = managed;
                infos.Add(info);
            }

            return infos;
        }
        finally
        {
            _stateLock.Release();
        }
    }

    public async Task<MonitorBrightnessContrast> ReadBrightnessContrastAsync(
        string monitorId,
        CancellationToken cancellationToken = default)
    {
        var managed = await GetManagedMonitorAsync(monitorId, cancellationToken).ConfigureAwait(false);

        var brightnessRead = await managed.Queue.EnqueueAsync(
            _ => _backend.GetVcpFeature(managed.Handle.Handle, BrightnessVcpCode),
            isTransientFailure: r => !r.Success,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var contrastRead = await managed.Queue.EnqueueAsync(
            _ => _backend.GetVcpFeature(managed.Handle.Handle, ContrastVcpCode),
            isTransientFailure: r => !r.Success,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var brightness = ToValueState(brightnessRead);
        var contrast = ToValueState(contrastRead);
        var supportsDdcCi = brightness.IsSupported || contrast.IsSupported;

        return new MonitorBrightnessContrast(
            Monitor: managed.Info,
            Brightness: brightness,
            Contrast: contrast,
            SupportsDdcCi: supportsDdcCi,
            ErrorMessage: supportsDdcCi ? null : UnsupportedDdcMessage);
    }

    public Task<bool> SetBrightnessAsync(
        string monitorId,
        ushort value,
        bool coalesce = true,
        CancellationToken cancellationToken = default) =>
        SetVcpAsync(monitorId, BrightnessVcpCode, value, coalesce, cancellationToken);

    public Task<bool> SetContrastAsync(
        string monitorId,
        ushort value,
        bool coalesce = true,
        CancellationToken cancellationToken = default) =>
        SetVcpAsync(monitorId, ContrastVcpCode, value, coalesce, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        List<ManagedMonitor> toDispose;
        await _stateLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            toDispose = _monitors.Values.ToList();
            _monitors.Clear();
        }
        finally
        {
            _stateLock.Release();
        }

        await DisposeManagedMonitorsAsync(toDispose).ConfigureAwait(false);
        _stateLock.Dispose();
    }

    private async Task<bool> SetVcpAsync(
        string monitorId,
        byte vcpCode,
        ushort value,
        bool coalesce,
        CancellationToken cancellationToken)
    {
        var managed = await GetManagedMonitorAsync(monitorId, cancellationToken).ConfigureAwait(false);

        if (coalesce)
        {
            return await managed.Queue.EnqueueCoalescedWriteAsync(
                vcpCode,
                value,
                v => _backend.SetVcpFeature(managed.Handle.Handle, vcpCode, v),
                cancellationToken).ConfigureAwait(false);
        }

        return await managed.Queue.EnqueueAsync(
            _ => _backend.SetVcpFeature(managed.Handle.Handle, vcpCode, value),
            isTransientFailure: ok => !ok,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static VcpValueState ToValueState(VcpReadResult read)
    {
        if (!read.Success)
        {
            return new VcpValueState(IsSupported: false, CurrentValue: 0, MaxValue: 100);
        }

        var max = read.MaxValue == 0 ? (ushort)100 : read.MaxValue;
        var current = Math.Min(read.CurrentValue, max);
        return new VcpValueState(IsSupported: true, CurrentValue: current, MaxValue: max);
    }

    private async Task<ManagedMonitor> GetManagedMonitorAsync(string monitorId, CancellationToken cancellationToken)
    {
        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (!_monitors.TryGetValue(monitorId, out var managed))
            {
                throw new KeyNotFoundException($"Monitor '{monitorId}' was not found. Refresh the monitor list.");
            }

            return managed;
        }
        finally
        {
            _stateLock.Release();
        }
    }

    private static async Task DisposeManagedMonitorsAsync(List<ManagedMonitor> monitors)
    {
        foreach (var monitor in monitors)
        {
            await monitor.Queue.DisposeAsync().ConfigureAwait(false);
            monitor.Handle.Dispose();
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class ManagedMonitor(MonitorInfo info, PhysicalMonitorHandle handle, MonitorCommandQueue queue)
    {
        public MonitorInfo Info { get; } = info;
        public PhysicalMonitorHandle Handle { get; } = handle;
        public MonitorCommandQueue Queue { get; } = queue;
    }
}
