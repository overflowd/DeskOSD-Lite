namespace DeskOSD.Lite.Core.Models;

public readonly record struct VcpValueState(
    bool IsSupported,
    ushort CurrentValue,
    ushort MaxValue);

public sealed record MonitorBrightnessContrast(
    MonitorInfo Monitor,
    VcpValueState Brightness,
    VcpValueState Contrast,
    bool SupportsDdcCi,
    string? ErrorMessage = null);
