using System.Reflection;

namespace DeskOSD.Lite.Core.Models;

public sealed record ReleaseAssetInfo(
    string Name,
    string DownloadUrl,
    long SizeBytes,
    string? ExpectedSha256);

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    Version CurrentVersion,
    Version LatestVersion,
    string TagName,
    string ReleaseNotes,
    string ReleaseUrl,
    ReleaseAssetInfo? InstallerAsset);

public static class AppVersionHelper
{
    public static Version Normalize(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return new Version(
            Math.Max(0, version.Major),
            Math.Max(0, version.Minor),
            Math.Max(0, version.Build),
            Math.Max(0, version.Revision));
    }

    public static bool TryParseVersion(string? rawVersion, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return false;
        }

        var trimmed = rawVersion.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        var separatorIndex = trimmed.IndexOfAny(['-', '+']);
        if (separatorIndex >= 0)
        {
            trimmed = trimmed[..separatorIndex];
        }

        if (!Version.TryParse(trimmed, out var parsed) || parsed is null)
        {
            return false;
        }

        version = Normalize(parsed);
        return true;
    }

    public static Version ParseVersion(string? rawVersion)
    {
        if (!TryParseVersion(rawVersion, out var parsed))
        {
            throw new FormatException($"Could not parse version string '{rawVersion}'.");
        }

        return parsed;
    }

    public static string FormatDisplay(Version version)
    {
        var normalized = Normalize(version);
        return normalized.Revision > 0
            ? $"{normalized.Major}.{normalized.Minor}.{normalized.Build}.{normalized.Revision}"
            : $"{normalized.Major}.{normalized.Minor}.{normalized.Build}";
    }

    public static Version GetAssemblyVersion(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (TryParseVersion(informational, out var parsedInformational))
        {
            return parsedInformational;
        }

        var assemblyVersion = assembly.GetName().Version;
        return assemblyVersion is not null
            ? Normalize(assemblyVersion)
            : new Version(1, 0, 0, 0);
    }
}
