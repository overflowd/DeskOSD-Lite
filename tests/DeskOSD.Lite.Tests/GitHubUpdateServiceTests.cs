using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using DeskOSD.Lite.Core.Models;
using DeskOSD.Lite.Core.Services;

namespace DeskOSD.Lite.Tests;

public sealed class GitHubUpdateServiceTests : IDisposable
{
    private readonly string _tempDir;

    public GitHubUpdateServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"DeskOSD-Lite-UpdateTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup failure in tests
        }
    }

    [Fact]
    public void AppVersionHelper_NormalizesThreeAndFourPartVersionsAndStripsMetadata()
    {
        var fromTag = AppVersionHelper.ParseVersion("v1.0.0");
        var fourPart = AppVersionHelper.ParseVersion("1.0.0.0");
        var withMeta = AppVersionHelper.ParseVersion("1.0.0+c5b9820abcdef");
        var withPre = AppVersionHelper.ParseVersion("V1.0.0-beta.1");

        Assert.Equal(fourPart, fromTag);
        Assert.Equal(fourPart, withMeta);
        Assert.Equal(fourPart, withPre);
        Assert.Equal("1.2.0", AppVersionHelper.FormatDisplay(new Version(1, 2, 0, 0)));
        Assert.Equal("1.2.3.4", AppVersionHelper.FormatDisplay(new Version(1, 2, 3, 4)));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ReturnsUpdateAvailable_WhenLatestTagIsNewer()
    {
        const string json = """
        {
          "tag_name": "v1.1.0",
          "html_url": "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
          "body": "- Added Check for Updates",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "checksums.txt",
              "browser_download_url": "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/checksums.txt",
              "size": 128
            },
            {
              "name": "DeskOSD-Lite-1.1.0-Setup.exe",
              "browser_download_url": "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
              "size": 43482252,
              "digest": "sha256:878971607f073a222abf30219b99a465cb037d7f9c0f347080b5d2fe3335f19f"
            }
          ]
        }
        """;

        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        using var service = new GitHubUpdateService(http, ownsHttpClient: false, downloadDirectory: _tempDir);

        var result = await service.CheckForUpdatesAsync(new Version(1, 0, 0));

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(new Version(1, 0, 0, 0), result.CurrentVersion);
        Assert.Equal(new Version(1, 1, 0, 0), result.LatestVersion);
        Assert.Equal("v1.1.0", result.TagName);
        Assert.Equal("- Added Check for Updates", result.ReleaseNotes);
        Assert.NotNull(result.InstallerAsset);
        Assert.Equal("DeskOSD-Lite-1.1.0-Setup.exe", result.InstallerAsset!.Name);
        Assert.Equal("878971607f073a222abf30219b99a465cb037d7f9c0f347080b5d2fe3335f19f", result.InstallerAsset.ExpectedSha256);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ReturnsUpToDate_WhenVersionsMatch()
    {
        const string json = """
        {
          "tag_name": "v1.0.0",
          "html_url": "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.0.0",
          "body": "",
          "assets": []
        }
        """;

        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        using var service = new GitHubUpdateService(http, ownsHttpClient: false, downloadDirectory: _tempDir);

        var result = await service.CheckForUpdatesAsync(new Version(1, 0, 0, 0));

        Assert.False(result.IsUpdateAvailable);
        Assert.Equal(new Version(1, 0, 0, 0), result.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_HandlesMissingSetupAsset()
    {
        const string json = """
        {
          "tag_name": "v1.1.0",
          "html_url": "https://github.com/overflowd/DeskOSD-Lite/releases/tag/v1.1.0",
          "body": "Release without installer yet",
          "assets": [
            {
              "name": "notes.txt",
              "browser_download_url": "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/notes.txt",
              "size": 10
            }
          ]
        }
        """;

        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        using var service = new GitHubUpdateService(http, ownsHttpClient: false, downloadDirectory: _tempDir);

        var result = await service.CheckForUpdatesAsync(new Version(1, 0, 0));

        Assert.True(result.IsUpdateAvailable);
        Assert.Null(result.InstallerAsset);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "rate limit")]
    [InlineData(HttpStatusCode.TooManyRequests, "rate limit")]
    [InlineData(HttpStatusCode.NotFound, "No published releases")]
    public async Task CheckForUpdatesAsync_ThrowsFriendlyError_OnRateLimitAndNotFound(
        HttpStatusCode statusCode,
        string expectedSnippet)
    {
        using var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(statusCode);
            if (statusCode == HttpStatusCode.Forbidden)
            {
                response.Headers.Add("X-RateLimit-Remaining", "0");
            }

            return response;
        });
        using var http = new HttpClient(handler);
        using var service = new GitHubUpdateService(http, ownsHttpClient: false, downloadDirectory: _tempDir);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CheckForUpdatesAsync(new Version(1, 0, 0)));

        Assert.Contains(expectedSnippet, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadInstallerAsync_DownloadsVerifiesSha256AndReportsProgress()
    {
        var payload = new byte[128 * 1024];
        Random.Shared.NextBytes(payload);
        var expectedHash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });
        using var http = new HttpClient(handler);
        using var service = new GitHubUpdateService(http, ownsHttpClient: false, downloadDirectory: _tempDir);

        var progressValues = new List<double>();
        var progress = new SynchronousProgress<double>(v => progressValues.Add(v));
        var asset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            payload.Length,
            expectedHash);

        var path = await service.DownloadInstallerAsync(asset, progress);

        Assert.True(File.Exists(path));
        Assert.Equal(Path.Combine(_tempDir, "DeskOSD-Lite-1.1.0-Setup.exe"), path);
        Assert.Equal(payload, await File.ReadAllBytesAsync(path));
        Assert.NotEmpty(progressValues);
        Assert.Equal(1.0, progressValues[^1]);
    }

    [Fact]
    public async Task DownloadInstallerAsync_DeletesPartialFile_WhenSha256Mismatches()
    {
        var payload = Encoding.UTF8.GetBytes("corrupted installer payload");

        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });
        using var http = new HttpClient(handler);
        using var service = new GitHubUpdateService(http, ownsHttpClient: false, downloadDirectory: _tempDir);

        var asset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            payload.Length,
            new string('0', 64));

        await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadInstallerAsync(asset));

        Assert.Empty(Directory.GetFiles(_tempDir));
    }

    [Theory]
    [InlineData("http://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe")]
    [InlineData("https://evil.example.com/DeskOSD-Lite-1.1.0-Setup.exe")]
    public async Task DownloadInstallerAsync_RejectsNonHttpsOrNonGitHubUrl(string badUrl)
    {
        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new HttpClient(handler);
        using var service = new GitHubUpdateService(http, ownsHttpClient: false, downloadDirectory: _tempDir);

        var asset = new ReleaseAssetInfo("DeskOSD-Lite-1.1.0-Setup.exe", badUrl, 100, null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DownloadInstallerAsync(asset));
    }

    [Fact]
    public async Task DownloadInstallerAsync_SanitizesTraversalFileName()
    {
        var payload = Encoding.UTF8.GetBytes("installer bytes");

        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });
        using var http = new HttpClient(handler);
        using var service = new GitHubUpdateService(http, ownsHttpClient: false, downloadDirectory: _tempDir);

        var asset = new ReleaseAssetInfo(
            "../../DeskOSD-Lite-1.1.0-Setup.exe",
            "https://objects.githubusercontent.com/some-release/DeskOSD-Lite-1.1.0-Setup.exe",
            payload.Length,
            null);

        var path = await service.DownloadInstallerAsync(asset);

        Assert.Equal(_tempDir, Path.GetDirectoryName(path));
        Assert.Equal("DeskOSD-Lite-1.1.0-Setup.exe", Path.GetFileName(path));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task DownloadInstallerAsync_FollowsTrustedGitHubRedirect_AndRejectsUntrustedRedirectBeforeRequesting()
    {
        var payload = Encoding.UTF8.GetBytes("redirected installer");
        var requestedUrls = new List<string>();

        using var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            requestedUrls.Add(url);

            if (url == "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://objects.githubusercontent.com/assets/DeskOSD-Lite-1.1.0-Setup.exe");
                return redirect;
            }

            if (url == "https://objects.githubusercontent.com/assets/DeskOSD-Lite-1.1.0-Setup.exe")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload)
                };
            }

            if (url == "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/evil-redirect-Setup.exe")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://evil.example.com/DeskOSD-Lite-1.1.0-Setup.exe");
                return redirect;
            }

            throw new InvalidOperationException($"Unexpected request to {url}");
        });

        using var http = new HttpClient(handler);
        using var service = new GitHubUpdateService(http, ownsHttpClient: false, downloadDirectory: _tempDir);

        var trustedAsset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/DeskOSD-Lite-1.1.0-Setup.exe",
            payload.Length,
            null);

        var downloadedPath = await service.DownloadInstallerAsync(trustedAsset);
        Assert.Equal(payload, await File.ReadAllBytesAsync(downloadedPath));

        var untrustedRedirectAsset = new ReleaseAssetInfo(
            "DeskOSD-Lite-1.1.0-Setup.exe",
            "https://github.com/overflowd/DeskOSD-Lite/releases/download/v1.1.0/evil-redirect-Setup.exe",
            payload.Length,
            null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DownloadInstallerAsync(untrustedRedirectAsset));
        Assert.DoesNotContain(requestedUrls, u => u.Contains("evil.example.com", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
