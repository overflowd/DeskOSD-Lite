using System.ComponentModel;
using System.Runtime.InteropServices;
using DeskOSD.Lite.Core.Models;

namespace DeskOSD.Lite.Core.Native;

public sealed class Win32DdcBackend : IDdcBackend
{
    public IReadOnlyList<EnumeratedPhysicalMonitor> EnumerateMonitors()
    {
        var friendlyNamesByDevice = QueryFriendlyMonitorNames();
        var results = new List<EnumeratedPhysicalMonitor>();
        var ordinal = 0;

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr hMonitor, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
            {
                var info = new NativeMethods.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
                };

                var deviceName = string.Empty;
                var isPrimary = false;
                if (NativeMethods.GetMonitorInfo(hMonitor, ref info))
                {
                    deviceName = info.szDevice ?? string.Empty;
                    isPrimary = (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;
                }

                if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out var count) || count == 0)
                {
                    return true;
                }

                var physicalMonitors = new NativeMethods.PHYSICAL_MONITOR[count];
                if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, physicalMonitors))
                {
                    return true;
                }

                for (var i = 0; i < count; i++)
                {
                    ordinal++;
                    var rawDesc = physicalMonitors[i].szPhysicalMonitorDescription?.Trim() ?? string.Empty;
                    var friendly = ResolveFriendlyName(deviceName, rawDesc, friendlyNamesByDevice, ordinal);
                    var id = $"{deviceName}#{i}";

                    results.Add(new EnumeratedPhysicalMonitor(
                        Id: id,
                        FriendlyName: friendly,
                        RawDescription: string.IsNullOrWhiteSpace(rawDesc) ? friendly : rawDesc,
                        DeviceName: deviceName,
                        IsPrimary: isPrimary,
                        Handle: physicalMonitors[i].hPhysicalMonitor));
                }

                return true;
            },
            IntPtr.Zero);

        return results;
    }

    public void DestroyMonitorHandle(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            NativeMethods.DestroyPhysicalMonitor(handle);
        }
    }

    public VcpReadResult GetVcpFeature(IntPtr handle, byte vcpCode)
    {
        if (handle == IntPtr.Zero)
        {
            return new VcpReadResult(false, 0, 0, "Invalid monitor handle.");
        }

        if (!NativeMethods.GetVCPFeatureAndVCPFeatureReply(
                handle,
                vcpCode,
                out _,
                out var currentValue,
                out var maxValue))
        {
            var err = Marshal.GetLastWin32Error();
            var message = err != 0 ? new Win32Exception(err).Message : "DDC/CI read failed.";
            return new VcpReadResult(false, 0, 0, message);
        }

        var current = (ushort)(currentValue & 0xFFFF);
        var max = (ushort)(maxValue & 0xFFFF);
        return new VcpReadResult(true, current, max);
    }

    public bool SetVcpFeature(IntPtr handle, byte vcpCode, ushort newValue)
    {
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        return NativeMethods.SetVCPFeature(handle, vcpCode, newValue);
    }

    private static string ResolveFriendlyName(
        string deviceName,
        string rawDescription,
        Dictionary<string, string> friendlyByDevice,
        int ordinal)
    {
        if (!string.IsNullOrWhiteSpace(deviceName)
            && friendlyByDevice.TryGetValue(deviceName, out var friendly)
            && !string.IsNullOrWhiteSpace(friendly))
        {
            return friendly;
        }

        if (!string.IsNullOrWhiteSpace(rawDescription)
            && !rawDescription.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase))
        {
            return rawDescription;
        }

        return $"Display {ordinal}";
    }

    private static Dictionary<string, string> QueryFriendlyMonitorNames()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (NativeMethods.GetDisplayConfigBufferSizes(
                NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                out var pathCount,
                out var modeCount) != NativeMethods.ERROR_SUCCESS || pathCount == 0)
        {
            return map;
        }

        var paths = new NativeMethods.DISPLAYCONFIG_PATH_INFO[pathCount];
        var modes = new NativeMethods.DISPLAYCONFIG_MODE_INFO[modeCount];

        if (NativeMethods.QueryDisplayConfig(
                NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                ref pathCount,
                paths,
                ref modeCount,
                modes,
                IntPtr.Zero) != NativeMethods.ERROR_SUCCESS)
        {
            return map;
        }

        for (var i = 0; i < pathCount; i++)
        {
            var sourceName = new NativeMethods.DISPLAYCONFIG_SOURCE_DEVICE_NAME
            {
                header = new NativeMethods.DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                    size = (uint)Marshal.SizeOf<NativeMethods.DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                    adapterId = paths[i].sourceInfo.adapterId,
                    id = paths[i].sourceInfo.id
                }
            };

            if (NativeMethods.DisplayConfigGetDeviceInfo(ref sourceName) != NativeMethods.ERROR_SUCCESS)
            {
                continue;
            }

            var targetName = new NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                header = new NativeMethods.DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                    size = (uint)Marshal.SizeOf<NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                    adapterId = paths[i].targetInfo.adapterId,
                    id = paths[i].targetInfo.id
                }
            };

            if (NativeMethods.DisplayConfigGetDeviceInfo(ref targetName) != NativeMethods.ERROR_SUCCESS)
            {
                continue;
            }

            var gdiName = sourceName.viewGdiDeviceName?.Trim();
            var friendly = targetName.monitorFriendlyDeviceName?.Trim();
            if (!string.IsNullOrWhiteSpace(gdiName) && !string.IsNullOrWhiteSpace(friendly))
            {
                map[gdiName] = friendly;
            }
        }

        return map;
    }
}
