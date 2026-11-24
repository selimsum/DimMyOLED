using System.Runtime.InteropServices;

namespace DimMyOLED;

internal sealed class MonitorInfo
{
    public required IntPtr HMonitor { get; init; }
    public required string DeviceName { get; init; }
    public string HardwareId { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public string DevicePath { get; init; } = string.Empty;
    public required NativeMethods.RECT Bounds { get; init; }
    public required NativeMethods.RECT WorkArea { get; init; }
    public required bool IsPrimary { get; init; }

    public string ShortName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(FriendlyName))
            {
                return FriendlyName.Trim();
            }

            string displayLabel = DeviceName;
            const string prefix = @"\\.\DISPLAY";
            if (displayLabel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = displayLabel[prefix.Length..].Trim();
                displayLabel = string.IsNullOrEmpty(suffix) ? "Display" : $"Display {suffix}";
            }

            return !string.IsNullOrWhiteSpace(HardwareId)
                ? $"{displayLabel} ({HardwareId})"
                : displayLabel;
        }
    }

    public string DisplayLabel
    {
        get
        {
            string name = ShortName;
            string hwTag = !string.IsNullOrWhiteSpace(HardwareId) && !name.Contains(HardwareId, StringComparison.OrdinalIgnoreCase)
                ? $" [{HardwareId}]"
                : string.Empty;
            string role = IsPrimary ? "Primary" : "Secondary";
            return $"{name}{hwTag} ({Bounds.Width}x{Bounds.Height}, {role})";
        }
    }
}

internal static unsafe class MonitorDetector
{
    private sealed record DisplayTargetMetadata(string HardwareId, string FriendlyName, string DevicePath);

    public static List<MonitorInfo> GetMonitors()
    {
        var metadataByGdiName = QueryDisplayTargetMetadata();
        var monitors = new List<MonitorInfo>();

        NativeMethods.MonitorEnumProc callback = (IntPtr hMonitor, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var mi = new NativeMethods.MONITORINFOEXW
            {
                cbSize = (uint)sizeof(NativeMethods.MONITORINFOEXW)
            };

            if (!NativeMethods.GetMonitorInfoW(hMonitor, ref mi))
            {
                return true;
            }

            string deviceName = ReadFixedString(mi.szDevice, NativeMethods.CCHDEVICENAME);
            metadataByGdiName.TryGetValue(deviceName, out DisplayTargetMetadata? meta);

            monitors.Add(new MonitorInfo
            {
                HMonitor = hMonitor,
                DeviceName = deviceName,
                HardwareId = meta?.HardwareId ?? string.Empty,
                FriendlyName = meta?.FriendlyName ?? string.Empty,
                DevicePath = meta?.DevicePath ?? string.Empty,
                Bounds = mi.rcMonitor,
                WorkArea = mi.rcWork,
                IsPrimary = (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0
            });

            return true;
        };

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        return monitors;
    }

    public static MonitorInfo? ResolveTargetMonitor(AppSettings settings, IReadOnlyList<MonitorInfo>? monitors = null)
    {
        monitors ??= GetMonitors();
        if (monitors.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(settings.PreferredMonitorId) &&
            !string.Equals(settings.PreferredMonitorId, "AUTO", StringComparison.OrdinalIgnoreCase))
        {
            var preferred = monitors.FirstOrDefault(m =>
                string.Equals(m.HardwareId, settings.PreferredMonitorId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.DeviceName, settings.PreferredMonitorId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.DevicePath, settings.PreferredMonitorId, StringComparison.OrdinalIgnoreCase));
            if (preferred is not null)
            {
                return preferred;
            }
        }

        var namedOled = monitors.FirstOrDefault(m =>
            m.FriendlyName.Contains("OLED", StringComparison.OrdinalIgnoreCase));
        if (namedOled is not null)
        {
            return namedOled;
        }

        var exactSdc = monitors.FirstOrDefault(m =>
            m.HardwareId.Contains("SDC41A0", StringComparison.OrdinalIgnoreCase) ||
            m.DevicePath.Contains("SDC41A0", StringComparison.OrdinalIgnoreCase));
        if (exactSdc is not null)
        {
            return exactSdc;
        }

        var anySdc = monitors.FirstOrDefault(m =>
            m.HardwareId.Contains("SDC", StringComparison.OrdinalIgnoreCase) ||
            m.DevicePath.Contains("SDC", StringComparison.OrdinalIgnoreCase));
        if (anySdc is not null)
        {
            return anySdc;
        }

        var firstSecondary = monitors.FirstOrDefault(m => !m.IsPrimary);
        return firstSecondary ?? monitors[0];
    }

    private static Dictionary<string, DisplayTargetMetadata> QueryDisplayTargetMetadata()
    {
        var result = new Dictionary<string, DisplayTargetMetadata>(StringComparer.OrdinalIgnoreCase);

        if (NativeMethods.GetDisplayConfigBufferSizes(
                NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                out uint pathCount,
                out uint modeCount) != 0 || pathCount == 0)
        {
            return result;
        }

        var paths = new NativeMethods.DISPLAYCONFIG_PATH_INFO[pathCount];
        var modes = new NativeMethods.DISPLAYCONFIG_MODE_INFO[modeCount];

        if (NativeMethods.QueryDisplayConfig(
                NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                ref pathCount,
                paths,
                ref modeCount,
                modes,
                IntPtr.Zero) != 0)
        {
            return result;
        }

        for (int i = 0; i < pathCount; i++)
        {
            var path = paths[i];

            var sourceName = new NativeMethods.DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            sourceName.header.type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            sourceName.header.size = (uint)sizeof(NativeMethods.DISPLAYCONFIG_SOURCE_DEVICE_NAME);
            sourceName.header.adapterId = path.sourceInfo.adapterId;
            sourceName.header.id = path.sourceInfo.id;

            if (NativeMethods.DisplayConfigGetDeviceInfo(ref sourceName) != 0)
            {
                continue;
            }

            string gdiName = ReadFixedString(sourceName.viewGdiDeviceName, NativeMethods.CCHDEVICENAME);
            if (string.IsNullOrWhiteSpace(gdiName) || result.ContainsKey(gdiName))
            {
                continue;
            }

            var targetName = new NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME();
            targetName.header.type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            targetName.header.size = (uint)sizeof(NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME);
            targetName.header.adapterId = path.targetInfo.adapterId;
            targetName.header.id = path.targetInfo.id;

            if (NativeMethods.DisplayConfigGetDeviceInfo(ref targetName) != 0)
            {
                continue;
            }

            string friendly = ReadFixedString(targetName.monitorFriendlyDeviceName, 64);
            string devicePath = ReadFixedString(targetName.monitorDevicePath, 128);
            string hardwareId = ExtractHardwareId(devicePath, targetName.edidManufactureId, targetName.edidProductCodeId);

            result[gdiName] = new DisplayTargetMetadata(hardwareId, friendly, devicePath);
        }

        return result;
    }

    private static string ExtractHardwareId(string devicePath, ushort edidManufactureId, ushort edidProductCodeId)
    {
        // Typical monitorDevicePath: \\?\DISPLAY#SDC41A0#4&2ac30c55&0&UID8388688#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}
        if (!string.IsNullOrWhiteSpace(devicePath))
        {
            string[] parts = devicePath.Split('#', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[1].Length >= 4)
            {
                return parts[1].ToUpperInvariant();
            }
        }

        if (edidManufactureId != 0 || edidProductCodeId != 0)
        {
            // EDID manufacturer ID is packed big-endian 3x 5-bit letters inside the 16-bit field.
            ushort mfg = (ushort)((edidManufactureId >> 8) | (edidManufactureId << 8));
            char c1 = (char)(((mfg >> 10) & 0x1F) + 'A' - 1);
            char c2 = (char)(((mfg >> 5) & 0x1F) + 'A' - 1);
            char c3 = (char)((mfg & 0x1F) + 'A' - 1);
            ushort prod = (ushort)((edidProductCodeId >> 8) | (edidProductCodeId << 8));
            if (char.IsAsciiLetterUpper(c1) && char.IsAsciiLetterUpper(c2) && char.IsAsciiLetterUpper(c3))
            {
                return $"{c1}{c2}{c3}{prod:X4}";
            }
        }

        return string.Empty;
    }

    private static string ReadFixedString(char* buffer, int maxLength)
    {
        int len = 0;
        while (len < maxLength && buffer[len] != '\0')
        {
            len++;
        }
        return len > 0 ? new string(buffer, 0, len).Trim() : string.Empty;
    }
}
