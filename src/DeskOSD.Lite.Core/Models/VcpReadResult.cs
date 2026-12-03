namespace DeskOSD.Lite.Core.Models;

public readonly record struct VcpReadResult(
    bool Success,
    ushort CurrentValue,
    ushort MaxValue,
    string? ErrorMessage = null);
