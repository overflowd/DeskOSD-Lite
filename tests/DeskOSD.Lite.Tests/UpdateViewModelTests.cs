using System.IO;
using System.Windows;
using System.Windows.Controls;
using DeskOSD.Lite.App.ViewModels;
using DeskOSD.Lite.App.Views;
using DeskOSD.Lite.Core.Models;
using DeskOSD.Lite.Core.Services;

namespace DeskOSD.Lite.Tests;

public sealed class UpdateViewModelTests
{
    [Fact]
    public async Task CheckForUpdatesAsync_TransitionsToUpToDate_WhenNoUpdateAvailable()
    {
        var service = new FakeUpdateService
        {
            CheckResult = new UpdateCheckResult(
                IsUpdateAvailable: false,
                CurrentVersion: new Version(1, 0, 0, 0),
                LatestVersion: new Version(1, 0, 0, 0),
                TagName: "v1.0.0",
                ReleaseNotes: string.Empty,
                ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.0.0",
                InstallerAsset: null)
        };

        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), _ => { });

        await vm.CheckForUpdatesAsync();

        Assert.Equal(UpdateState.UpToDate, vm.State);
        Assert.True(vm.ShowCloseButton);
        Assert.False(vm.ShowUpdateButton);
        Assert.False(vm.ShowRetryButton);
        Assert.Contains("1.0.0", vm.Message);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_TransitionsToUpdateAvailable_WhenNewerReleaseHasAsset()
    {
        var asset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            1024,
            null);
        var service = new FakeUpdateService
        {
            CheckResult = new UpdateCheckResult(
                IsUpdateAvailable: true,
                CurrentVersion: new Version(1, 0, 0, 0),
                LatestVersion: new Version(1, 1, 0, 0),
                TagName: "v1.1.0",
                ReleaseNotes: "- Faster updates",
                ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
                InstallerAsset: asset)
        };

        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), _ => { });

        await vm.CheckForUpdatesAsync();

        Assert.Equal(UpdateState.UpdateAvailable, vm.State);
        Assert.True(vm.ShowUpdateButton);
        Assert.True(vm.ShowCloseButton);
        Assert.True(vm.HasReleaseNotes);
        Assert.Contains("1.0.0", vm.Message);
        Assert.Contains("1.1.0", vm.Message);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_TransitionsToError_WhenNewerReleaseHasNoInstallerAsset()
    {
        var service = new FakeUpdateService
        {
            CheckResult = new UpdateCheckResult(
                IsUpdateAvailable: true,
                CurrentVersion: new Version(1, 0, 0, 0),
                LatestVersion: new Version(1, 1, 0, 0),
                TagName: "v1.1.0",
                ReleaseNotes: string.Empty,
                ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
                InstallerAsset: null)
        };

        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), _ => { });

        await vm.CheckForUpdatesAsync();

        Assert.Equal(UpdateState.Error, vm.State);
        Assert.True(vm.ShowRetryButton);
        Assert.False(vm.ShowUpdateButton);
        Assert.Contains("installer", vm.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_TransitionsToError_WhenServiceThrows()
    {
        var service = new FakeUpdateService
        {
            CheckException = new InvalidOperationException("GitHub API rate limit exceeded.")
        };

        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), _ => { });

        await vm.CheckForUpdatesAsync();

        Assert.Equal(UpdateState.Error, vm.State);
        Assert.True(vm.ShowRetryButton);
        Assert.Contains("rate limit", vm.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StartDownloadAndInstallAsync_ReportsProgressAndInvokesLaunchCallback()
    {
        var asset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            1024,
            null);
        var service = new FakeUpdateService
        {
            CheckResult = new UpdateCheckResult(
                IsUpdateAvailable: true,
                CurrentVersion: new Version(1, 0, 0, 0),
                LatestVersion: new Version(1, 1, 0, 0),
                TagName: "v1.1.0",
                ReleaseNotes: string.Empty,
                ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
                InstallerAsset: asset),
            DownloadHandler = (_, progress, _) =>
            {
                progress?.Report(0.5);
                progress?.Report(1.0);
                return Task.FromResult(@"C:\temp\DeskOSD-Lite-1.1.0-Setup.exe");
            }
        };

        string? launchedPath = null;
        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), path => launchedPath = path);
        await vm.CheckForUpdatesAsync();

        await vm.StartDownloadAndInstallAsync();

        Assert.Equal(UpdateState.Installing, vm.State);
        Assert.Equal(100, vm.DownloadProgress);
        Assert.Equal(@"C:\temp\DeskOSD-Lite-1.1.0-Setup.exe", launchedPath);
    }

    [Fact]
    public async Task StartDownloadAndInstallAsync_TransitionsToError_WhenDownloadFails()
    {
        var asset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            1024,
            null);
        var service = new FakeUpdateService
        {
            CheckResult = new UpdateCheckResult(
                IsUpdateAvailable: true,
                CurrentVersion: new Version(1, 0, 0, 0),
                LatestVersion: new Version(1, 1, 0, 0),
                TagName: "v1.1.0",
                ReleaseNotes: string.Empty,
                ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
                InstallerAsset: asset),
            DownloadHandler = (_, _, _) => throw new InvalidDataException("SHA-256 mismatch")
        };

        string? launchedPath = null;
        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), path => launchedPath = path);
        await vm.CheckForUpdatesAsync();

        await vm.StartDownloadAndInstallAsync();

        Assert.Equal(UpdateState.Error, vm.State);
        Assert.Null(launchedPath);
        Assert.True(vm.ShowRetryButton);
        Assert.Contains("SHA-256", vm.Message);
    }

    [Fact]
    public async Task CancelActiveOperation_CancelsDownloadAndReturnsToUpdateAvailable()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            1024,
            null);
        var service = new FakeUpdateService
        {
            CheckResult = new UpdateCheckResult(
                IsUpdateAvailable: true,
                CurrentVersion: new Version(1, 0, 0, 0),
                LatestVersion: new Version(1, 1, 0, 0),
                TagName: "v1.1.0",
                ReleaseNotes: string.Empty,
                ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
                InstallerAsset: asset),
            DownloadHandler = async (_, _, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return "never";
            }
        };

        string? launchedPath = null;
        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), path => launchedPath = path);
        await vm.CheckForUpdatesAsync();

        var downloadTask = vm.StartDownloadAndInstallAsync();
        await started.Task;
        vm.CancelActiveOperation();
        await downloadTask;

        Assert.Equal(UpdateState.UpdateAvailable, vm.State);
        Assert.Null(launchedPath);
    }

    [Fact]
    public async Task StartDownloadAndInstallAsync_StaleProgressCallbackDoesNotOverwriteErrorMessage()
    {
        IProgress<double>? capturedProgress = null;
        var asset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            1024,
            null);
        var service = new FakeUpdateService
        {
            CheckResult = new UpdateCheckResult(
                IsUpdateAvailable: true,
                CurrentVersion: new Version(1, 0, 0, 0),
                LatestVersion: new Version(1, 1, 0, 0),
                TagName: "v1.1.0",
                ReleaseNotes: string.Empty,
                ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
                InstallerAsset: asset),
            DownloadHandler = (_, progress, _) =>
            {
                capturedProgress = progress;
                throw new InvalidDataException("SHA-256 mismatch");
            }
        };

        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), _ => { });
        await vm.CheckForUpdatesAsync();
        await vm.StartDownloadAndInstallAsync();

        // Simulate a stale progress callback arriving on the UI thread after transition to Error
        Assert.NotNull(capturedProgress);
        capturedProgress!.Report(0.42);

        Assert.Equal(UpdateState.Error, vm.State);
        Assert.Contains("SHA-256 mismatch", vm.Message);
        Assert.DoesNotContain("42%", vm.Message);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_TransitionsToError_WhenRequestTimesOut()
    {
        var service = new FakeUpdateService
        {
            CheckException = new TaskCanceledException("The request timed out.")
        };

        var closeRequested = false;
        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), _ => { });
        vm.RequestClose += (_, _) => closeRequested = true;

        await vm.CheckForUpdatesAsync();

        Assert.Equal(UpdateState.Error, vm.State);
        Assert.True(vm.ShowRetryButton);
        Assert.False(closeRequested);
    }

    [Fact]
    public async Task StartDownloadAndInstallAsync_TransitionsToError_WhenDownloadTimesOut()
    {
        var asset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            1024,
            null);
        var service = new FakeUpdateService
        {
            CheckResult = new UpdateCheckResult(
                IsUpdateAvailable: true,
                CurrentVersion: new Version(1, 0, 0, 0),
                LatestVersion: new Version(1, 1, 0, 0),
                TagName: "v1.1.0",
                ReleaseNotes: string.Empty,
                ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
                InstallerAsset: asset),
            DownloadHandler = (_, _, _) => throw new TaskCanceledException("Download timed out.")
        };

        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), _ => { });
        await vm.CheckForUpdatesAsync();

        await vm.StartDownloadAndInstallAsync();

        Assert.Equal(UpdateState.Error, vm.State);
        Assert.True(vm.ShowRetryButton);
    }

    [Fact]
    public async Task CancelActiveOperation_RecoversWhenUnderlyingTaskCompletesNormallyAfterCancel()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            1024,
            null);
        var service = new FakeUpdateService
        {
            CheckResult = new UpdateCheckResult(
                IsUpdateAvailable: true,
                CurrentVersion: new Version(1, 0, 0, 0),
                LatestVersion: new Version(1, 1, 0, 0),
                TagName: "v1.1.0",
                ReleaseNotes: string.Empty,
                ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
                InstallerAsset: asset),
            DownloadHandler = async (_, _, _) =>
            {
                started.TrySetResult();
                await release.Task;
                return @"C:\temp\DeskOSD-Lite-1.1.0-Setup.exe";
            }
        };

        string? launchedPath = null;
        using var vm = new UpdateViewModel(service, new Version(1, 0, 0), path => launchedPath = path);
        await vm.CheckForUpdatesAsync();

        var downloadTask = vm.StartDownloadAndInstallAsync();
        await started.Task;
        vm.CancelActiveOperation();
        release.TrySetResult();
        await downloadTask;

        Assert.Equal(UpdateState.UpdateAvailable, vm.State);
        Assert.Null(launchedPath);
    }

    [Fact]
    public void UpdateWindow_CanInitializeAndActivateAllBindings_WithoutThrowing()
    {
        Exception? threadException = null;
        var thread = new Thread(() =>
        {
            try
            {
                var service = new FakeUpdateService
                {
                    CheckResult = new UpdateCheckResult(
                        IsUpdateAvailable: false,
                        CurrentVersion: new Version(1, 1, 0, 0),
                        LatestVersion: new Version(1, 1, 0, 0),
                        TagName: "v1.1.0",
                        ReleaseNotes: string.Empty,
                        ReleaseUrl: "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
                        InstallerAsset: null)
                };

                var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                if (!app.Resources.Contains("BoolToVisibility"))
                {
                    app.Resources["BoolToVisibility"] = new BooleanToVisibilityConverter();
                }

                using var vm = new UpdateViewModel(service, new Version(1, 1, 0), _ => { });
                var window = new UpdateWindow(vm);
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -10000;
                window.Top = -10000;
                window.ShowInTaskbar = false;

                window.Show();
                window.UpdateLayout();
                window.Close();
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadException);
    }

    private sealed class FakeUpdateService : IUpdateService
    {
        public UpdateCheckResult? CheckResult { get; set; }
        public Exception? CheckException { get; set; }
        public Func<ReleaseAssetInfo, IProgress<double>?, CancellationToken, Task<string>>? DownloadHandler { get; set; }

        public Task<UpdateCheckResult> CheckForUpdatesAsync(Version currentVersion, CancellationToken cancellationToken = default)
        {
            if (CheckException is not null)
            {
                throw CheckException;
            }

            return Task.FromResult(CheckResult!);
        }

        public Task<string> DownloadInstallerAsync(
            ReleaseAssetInfo asset,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (DownloadHandler is not null)
            {
                return DownloadHandler(asset, progress, cancellationToken);
            }

            return Task.FromResult(string.Empty);
        }
    }
}
