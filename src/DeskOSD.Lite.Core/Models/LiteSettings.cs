namespace DeskOSD.Lite.Core.Models;

public sealed record LiteSettings(
    string? SelectedMonitorId = null,
    double ManualOffset = 0);
