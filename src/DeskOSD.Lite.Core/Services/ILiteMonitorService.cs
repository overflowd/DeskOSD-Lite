using DeskOSD.Lite.Core.Models;

namespace DeskOSD.Lite.Core.Services;

public interface ILiteMonitorService : IAsyncDisposable
{
    Task<IReadOnlyList<MonitorInfo>> GetMonitorsAsync(CancellationToken cancellationToken = default);
    Task<MonitorBrightnessContrast> ReadBrightnessContrastAsync(string monitorId, CancellationToken cancellationToken = default);
    Task<bool> SetBrightnessAsync(string monitorId, ushort value, bool coalesce = true, CancellationToken cancellationToken = default);
    Task<bool> SetContrastAsync(string monitorId, ushort value, bool coalesce = true, CancellationToken cancellationToken = default);
}
