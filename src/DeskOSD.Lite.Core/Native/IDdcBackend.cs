using DeskOSD.Lite.Core.Models;

namespace DeskOSD.Lite.Core.Native;

public sealed record EnumeratedPhysicalMonitor(
    string Id,
    string FriendlyName,
    string RawDescription,
    string DeviceName,
    bool IsPrimary,
    IntPtr Handle);

public interface IDdcBackend
{
    IReadOnlyList<EnumeratedPhysicalMonitor> EnumerateMonitors();
    void DestroyMonitorHandle(IntPtr handle);
    VcpReadResult GetVcpFeature(IntPtr handle, byte vcpCode);
    bool SetVcpFeature(IntPtr handle, byte vcpCode, ushort newValue);
}
