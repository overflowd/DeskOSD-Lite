using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using DeskOSD.Lite.Core.Models;

namespace DeskOSD.Lite.Core.Services;

public sealed class GitHubUpdateService : IUpdateService, IDisposable
{
    public const string DefaultRepositoryOwner = "overflowd";
    public const string DefaultRepositoryName = "DeskOSD-Lite";
    private const int MaxRedirects = 5;
    private static readonly TimeSpan MetadataCheckTimeout = TimeSpan.FromSeconds(25);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _owner;
    private readonly string _repo;
    private readonly string _downloadDirectory;
    private bool _disposed;

    public GitHubUpdateService()
        : this(CreateDefaultHttpClient(), ownsHttpClient: true)
    {
    }

    public GitHubUpdateService(
        HttpClient httpClient,
        bool ownsHttpClient = false,
        string owner = DefaultRepositoryOwner,
        string repo = DefaultRepositoryName,
        string? downloadDirectory = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _ownsHttpClient = ownsHttpClient;
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repo);
        _owner = owner;
        _repo = repo;
        _downloadDirectory = string.IsNullOrWhiteSpace(downloadDirectory)
            ? Path.Combine(Path.GetTempPath(), "DeskOSD-Lite-Update")
            : downloadDirectory;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalizedCurrent = AppVersionHelper.Normalize(currentVersion);
        var endpoint = $"https://api.github.com/repos/{_owner}/{_repo}/releases/latest";

        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.TryAddWithoutValidation("User-Agent", $"DeskOSD-Lite/{AppVersionHelper.FormatDisplay(normalizedCurrent)}");
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");

        using var checkTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        checkTimeoutCts.CancelAfter(MetadataCheckTimeout);

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, checkTimeoutCts.Token)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"Unable to reach GitHub: {ex.Message}", ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("GitHub update check timed out. Please try again.", ex);
        }

        using (response)
        {
            EnsureReleaseResponseSuccess(response);

            await using var stream = await response.Content.ReadAsStreamAsync(checkTimeoutCts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: checkTimeoutCts.Token).ConfigureAwait(false);
            var root = doc.RootElement;

            var tagName = GetOptionalString(root, "tag_name");
            if (!AppVersionHelper.TryParseVersion(tagName, out var latestVersion))
            {
                throw new InvalidOperationException($"Latest GitHub release tag '{tagName}' is not a valid version.");
            }

            var htmlUrl = GetOptionalString(root, "html_url")
                ?? $"https://github.com/{_owner}/{_repo}/releases";
            var releaseNotes = (GetOptionalString(root, "body") ?? string.Empty).Trim();
            var asset = FindInstallerAsset(root);
            var isUpdateAvailable = latestVersion > normalizedCurrent;

            return new UpdateCheckResult(
                IsUpdateAvailable: isUpdateAvailable,
                CurrentVersion: normalizedCurrent,
                LatestVersion: latestVersion,
                TagName: tagName ?? $"v{AppVersionHelper.FormatDisplay(latestVersion)}",
                ReleaseNotes: releaseNotes,
                ReleaseUrl: htmlUrl,
                InstallerAsset: asset);
        }
    }

    public async Task<string> DownloadInstallerAsync(
        ReleaseAssetInfo asset,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(asset);

        ValidateGitHubHttpsUrl(asset.DownloadUrl);

        var safeFileName = SanitizeInstallerFileName(asset.Name);
        Directory.CreateDirectory(_downloadDirectory);

        var finalPath = Path.Combine(_downloadDirectory, safeFileName);
        var partPath = Path.Combine(_downloadDirectory, $"{safeFileName}.{Guid.NewGuid():N}.part");

        try
        {
            using var response = await SendWithValidatedRedirectsAsync(asset.DownloadUrl, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Failed to download installer (HTTP {(int)response.StatusCode} {response.ReasonPhrase}).");
            }

            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri is not null)
            {
                ValidateGitHubHttpsUrl(finalUri.ToString());
            }

            var totalBytes = response.Content.Headers.ContentLength ?? (asset.SizeBytes > 0 ? asset.SizeBytes : -1L);
            await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

            string computedSha256;
            await using (var fileStream = new FileStream(
                partPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    hasher.AppendData(buffer, 0, bytesRead);
                    totalRead += bytesRead;

                    if (totalBytes > 0)
                    {
                        progress?.Report(Math.Clamp((double)totalRead / totalBytes, 0.0, 1.0));
                    }
                }

                await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                computedSha256 = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            }

            if (!string.IsNullOrWhiteSpace(asset.ExpectedSha256)
                && !string.Equals(computedSha256, asset.ExpectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(partPath);
                throw new InvalidDataException("Downloaded installer failed SHA-256 integrity verification.");
            }

            File.Move(partPath, finalPath, overwrite: true);
            CleanupStaleInstallers(finalPath);
            progress?.Report(1.0);
            return finalPath;
        }
        catch
        {
            TryDeleteFile(partPath);
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private async Task<HttpResponseMessage> SendWithValidatedRedirectsAsync(
        string initialUrl,
        CancellationToken cancellationToken)
    {
        var currentUri = new Uri(initialUrl, UriKind.Absolute);

        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            ValidateGitHubHttpsUrl(currentUri.ToString());

            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            request.Headers.TryAddWithoutValidation("User-Agent", "DeskOSD-Lite-Updater");

            var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!IsRedirectStatusCode(response.StatusCode))
            {
                return response;
            }

            var location = response.Headers.Location;
            response.Dispose();

            if (location is null)
            {
                throw new InvalidOperationException("Update server returned a redirect without a Location header.");
            }

            currentUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
        }

        throw new InvalidOperationException("Too many redirects while downloading update installer.");
    }

    private static bool IsRedirectStatusCode(HttpStatusCode statusCode) => statusCode is
        HttpStatusCode.MovedPermanently
        or HttpStatusCode.Found
        or HttpStatusCode.SeeOther
        or HttpStatusCode.TemporaryRedirect
        or HttpStatusCode.PermanentRedirect;

    private static HttpClient CreateDefaultHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
    }

    private static void EnsureReleaseResponseSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new InvalidOperationException("No published releases were found on GitHub.");
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests
            || (response.StatusCode == HttpStatusCode.Forbidden
                && response.Headers.TryGetValues("X-RateLimit-Remaining", out var values)
                && values.Any(v => string.Equals(v, "0", StringComparison.Ordinal))))
        {
            throw new InvalidOperationException("GitHub API rate limit exceeded. Please try again later.");
        }

        throw new InvalidOperationException(
            $"GitHub returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
    }

    private static ReleaseAssetInfo? FindInstallerAsset(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assetsElement) || assetsElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        ReleaseAssetInfo? preferred = null;
        ReleaseAssetInfo? fallback = null;

        foreach (var item in assetsElement.EnumerateArray())
        {
            var name = GetOptionalString(item, "name");
            var url = GetOptionalString(item, "browser_download_url");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            if (!name.EndsWith("Setup.exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var size = item.TryGetProperty("size", out var sizeProp) && sizeProp.TryGetInt64(out var parsedSize)
                ? parsedSize
                : 0L;
            var sha256 = ParseSha256Digest(GetOptionalString(item, "digest"));
            var candidate = new ReleaseAssetInfo(name, url, size, sha256);

            if (name.Contains("DeskOSD-Lite", StringComparison.OrdinalIgnoreCase))
            {
                preferred = candidate;
                break;
            }

            fallback ??= candidate;
        }

        return preferred ?? fallback;
    }

    private static string? ParseSha256Digest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return null;
        }

        const string prefix = "sha256:";
        var trimmed = digest.Trim();
        if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var hex = trimmed[prefix.Length..].Trim();
            return hex.Length == 64 ? hex : null;
        }

        return null;
    }

    private static string? GetOptionalString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static void ValidateGitHubHttpsUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Update download URL must use HTTPS.");
        }

        var host = uri.Host;
        var isTrustedGitHubHost =
            string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);

        if (!isTrustedGitHubHost)
        {
            throw new InvalidOperationException($"Untrusted update download host '{host}'.");
        }
    }

    private static string SanitizeInstallerFileName(string name)
    {
        var fileName = Path.GetFileName(name?.Trim() ?? string.Empty);
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Invalid installer filename '{name}'.");
        }

        return fileName;
    }

    private void CleanupStaleInstallers(string keepPath)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_downloadDirectory, "DeskOSD-Lite-*-Setup.exe"))
            {
                if (!string.Equals(file, keepPath, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(file);
                }
            }
        }
        catch
        {
            // Non-fatal cleanup failure
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore temp file cleanup errors
        }
    }
}
