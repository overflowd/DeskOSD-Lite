namespace DeskOSD.Lite.Core.Models;

public sealed record MonitorInfo(
    string Id,
    string FriendlyName,
    string RawDescription,
    string DeviceName,
    bool IsPrimary);
