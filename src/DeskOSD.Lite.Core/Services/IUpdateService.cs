using DeskOSD.Lite.Core.Models;

namespace DeskOSD.Lite.Core.Services;

public interface IUpdateService
{
    Task<UpdateCheckResult> CheckForUpdatesAsync(Version currentVersion, CancellationToken cancellationToken = default);

    Task<string> DownloadInstallerAsync(
        ReleaseAssetInfo asset,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
