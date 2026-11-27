using System.Globalization;
using System.Text;

namespace DimMyOLED;

internal enum OledDetectionConfidence
{
    None,
    Low,
    Medium,
    High
}

internal enum TargetSelectionKind
{
    ManualMatch,
    ManualDisconnected,
    AutoDetected,
    AutoFallback,
    NoMonitors
}

internal sealed record TargetResolutionResult(
    MonitorInfo? Monitor,
    TargetSelectionKind SelectionKind,
    OledDetectionConfidence Confidence,
    string Reason,
    bool IsAmbiguous = false);

internal sealed class MonitorInfo
{
    public required IntPtr HMonitor { get; init; }
    public required string DeviceName { get; init; }
    public string HardwareId { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public string DevicePath { get; init; } = string.Empty;
    public string EdidPanelText { get; init; } = string.Empty;
    public string EdidSerial { get; init; } = string.Empty;
    public uint OutputTechnology { get; init; }
    public bool IsInternalPanel => MonitorDetector.IsInternalOutputTechnology(OutputTechnology);
    public bool SupportsHdr10Pq { get; init; }
    public double? HdrMaxLuminanceNits { get; init; }
    public double? HdrMinLuminanceNits { get; init; }
    public OledDetectionConfidence OledConfidence { get; init; } = OledDetectionConfidence.None;
    public string OledMatchReason { get; init; } = string.Empty;
    public required NativeMethods.RECT Bounds { get; init; }
    public required NativeMethods.RECT WorkArea { get; init; }
    public required bool IsPrimary { get; init; }

    public string SelectionId => !string.IsNullOrWhiteSpace(DevicePath)
        ? DevicePath
        : (!string.IsNullOrWhiteSpace(HardwareId) ? HardwareId : DeviceName);

    public string ShortDeviceLabel
    {
        get
        {
            string displayLabel = DeviceName;
            const string prefix = @"\\.\DISPLAY";
            if (displayLabel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = displayLabel[prefix.Length..].Trim();
                return string.IsNullOrEmpty(suffix) ? "Display" : $"Display {suffix}";
            }

            return displayLabel;
        }
    }

    public string ShortName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(FriendlyName))
            {
                return FriendlyName.Trim();
            }

            string displayLabel = ShortDeviceLabel;
            return !string.IsNullOrWhiteSpace(HardwareId)
                ? $"{displayLabel} ({HardwareId})"
                : displayLabel;
        }
    }

    public string BrandName => MonitorDetector.GetBrandName(HardwareId);

    public string DisplayLabel
    {
        get
        {
            string name = ShortName;
            string brand = BrandName;
            if (!string.IsNullOrEmpty(brand) &&
                !name.Contains(brand, StringComparison.OrdinalIgnoreCase))
            {
                name = $"{brand} {name}";
            }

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
    private static readonly string[] ExplicitOledKeywords =
    [
        "QD-OLED",
        "QDOLED",
        "AMOLED",
        "WOLED",
        "POLED",
        "OLED"
    ];

    private static readonly string[] KnownOledModelSignatures =
    [
        // LG OLED TVs used as monitors
        "LG TV SSCR", "OLED42", "OLED48", "OLED55", "OLED65", "OLED77", "OLED83",
        // LG UltraGear OLED
        "27GR95QE", "27GS95QE", "27GX790A", "32GS95UE", "32GS95UV", "34GS95QE", "39GS95QE", "45GR95QE", "45GS95QE", "45GX950A", "48GQ900",
        // Alienware / Dell QD-OLED
        "AW3423DW", "AW3423DWF", "AW2725DF", "AW2725Q", "AW3225QF", "AW3425DW",
        // ASUS ROG / ProArt OLED
        "PG27AQDM", "PG27AQDP", "PG27UCDM", "PG32UCDM", "PG32UCDP", "PG34WCDM", "PG39WCDM", "PG42UQ", "PG48UQ", "PG49WCD", "XG27AQDMG", "XG27ACDNG", "XG27AQDPG", "PQ22UC",
        // Samsung Odyssey OLED
        "S34BG85", "S49CG95", "S49CG93", "S27DG60", "S32DG80", "S27FG81", "S32FG81", "G85SB", "G95SC", "G93SC", "G60SD", "G80SD",
        // MSI QD-OLED
        "271QRX", "321URX", "322URX", "341CQP", "491CQP", "271QPX", "321UPX", "MAG 321UP", "MEG 342C",
        // Gigabyte AORUS OLED
        "FO27Q2", "FO27Q3", "FO32U2", "FO48U", "MO27Q2", "MO34WQC", "CO49DQ",
        // Corsair / Philips / Acer / Sony / HP / AOC / ViewSonic
        "XENEON 27QHD240", "XENEON FLEX", "34M2C8600", "42M2N8900", "49M2C8900", "27M2N8500", "32M2N8900", "INZONE M10S", "X27U", "X32 X3", "X34 V", "AG276QZD", "AG326UD", "AG456UCZD", "OMEN TRANSCEND 32", "XG272-2K"
    ];

    private sealed record DisplayTargetMetadata(
        string HardwareId,
        string FriendlyName,
        string DevicePath,
        string EdidPanelText,
        string EdidSerial,
        uint OutputTechnology,
        bool SupportsHdr10Pq,
        double? HdrMaxLuminanceNits,
        double? HdrMinLuminanceNits,
        OledDetectionConfidence OledConfidence,
        int OledScore,
        string OledMatchReason);

    public static bool IsInternalOutputTechnology(uint tech) =>
        tech == NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL ||
        tech == NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED ||
        tech == NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS ||
        tech == NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED;

    public static string ExtractDisplayIdTag(string? monitorId)
    {
        if (string.IsNullOrWhiteSpace(monitorId))
        {
            return string.Empty;
        }

        string trimmed = monitorId.Trim();
        if (trimmed.Contains('#'))
        {
            string[] parts = trimmed.Split('#', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[1].Length >= 4)
            {
                return parts[1].ToUpperInvariant();
            }
        }

        return trimmed;
    }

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

            var monitor = new MonitorInfo
            {
                HMonitor = hMonitor,
                DeviceName = deviceName,
                HardwareId = meta?.HardwareId ?? string.Empty,
                FriendlyName = meta?.FriendlyName ?? string.Empty,
                DevicePath = meta?.DevicePath ?? string.Empty,
                EdidPanelText = meta?.EdidPanelText ?? string.Empty,
                EdidSerial = meta?.EdidSerial ?? string.Empty,
                OutputTechnology = meta?.OutputTechnology ?? 0,
                SupportsHdr10Pq = meta?.SupportsHdr10Pq ?? false,
                HdrMaxLuminanceNits = meta?.HdrMaxLuminanceNits,
                HdrMinLuminanceNits = meta?.HdrMinLuminanceNits,
                Bounds = mi.rcMonitor,
                WorkArea = mi.rcWork,
                IsPrimary = (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0
            };

            (OledDetectionConfidence confidence, _, string reason) = EvaluateOledCandidate(monitor);
            monitors.Add(new MonitorInfo
            {
                HMonitor = monitor.HMonitor,
                DeviceName = monitor.DeviceName,
                HardwareId = monitor.HardwareId,
                FriendlyName = monitor.FriendlyName,
                DevicePath = monitor.DevicePath,
                EdidPanelText = monitor.EdidPanelText,
                EdidSerial = monitor.EdidSerial,
                OutputTechnology = monitor.OutputTechnology,
                SupportsHdr10Pq = monitor.SupportsHdr10Pq,
                HdrMaxLuminanceNits = monitor.HdrMaxLuminanceNits,
                HdrMinLuminanceNits = monitor.HdrMinLuminanceNits,
                OledConfidence = confidence,
                OledMatchReason = reason,
                Bounds = monitor.Bounds,
                WorkArea = monitor.WorkArea,
                IsPrimary = monitor.IsPrimary
            });

            return true;
        };

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        return monitors;
    }

    internal static (OledDetectionConfidence Confidence, int Score, string Reason) EvaluateOledCandidate(MonitorInfo monitor)
    {
        foreach (string keyword in ExplicitOledKeywords)
        {
            if (monitor.FriendlyName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                monitor.EdidPanelText.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return (OledDetectionConfidence.High, 100, "OLED in display name");
            }
        }

        if (!string.IsNullOrWhiteSpace(monitor.EdidPanelText))
        {
            string[] tokens = monitor.EdidPanelText.Split([' ', '-', '_', '/'], StringSplitOptions.RemoveEmptyEntries);
            foreach (string token in tokens)
            {
                if (token.StartsWith("ATNA", StringComparison.OrdinalIgnoreCase) ||
                    token.StartsWith("AMB", StringComparison.OrdinalIgnoreCase) ||
                    token.StartsWith("AMS", StringComparison.OrdinalIgnoreCase) ||
                    token.StartsWith("AME", StringComparison.OrdinalIgnoreCase))
                {
                    return (OledDetectionConfidence.High, 95, "Samsung AMOLED panel");
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(monitor.FriendlyName))
        {
            foreach (string model in KnownOledModelSignatures)
            {
                if (monitor.FriendlyName.Contains(model, StringComparison.OrdinalIgnoreCase))
                {
                    return (OledDetectionConfidence.High, 95, "Known OLED model");
                }
            }
        }

        bool isInternalSdc = monitor.IsInternalPanel &&
                             monitor.HardwareId.StartsWith("SDC", StringComparison.OrdinalIgnoreCase);
        bool hasHdrTrueBlack = monitor.SupportsHdr10Pq &&
                               monitor.HdrMinLuminanceNits is double minLum &&
                               minLum > 0 &&
                               minLum <= 0.01;

        if (isInternalSdc && hasHdrTrueBlack)
        {
            return (OledDetectionConfidence.High, 92, "Internal Samsung panel with HDR true-black");
        }

        if (hasHdrTrueBlack)
        {
            string minText = monitor.HdrMinLuminanceNits!.Value.ToString("0.000#", CultureInfo.InvariantCulture);
            return (OledDetectionConfidence.Medium, 70, $"HDR true-black panel ({minText} nits)");
        }

        if (isInternalSdc)
        {
            return (OledDetectionConfidence.Medium, 65, "Internal Samsung Display panel");
        }

        if (monitor.HardwareId.StartsWith("SDC", StringComparison.OrdinalIgnoreCase))
        {
            return (OledDetectionConfidence.Low, 40, "Samsung Display hardware ID");
        }

        return (OledDetectionConfidence.None, 0, string.Empty);
    }

    public static int FindMatchingMonitorIndex(
        string? preferredMonitorId,
        string? preferredMonitorSerial,
        IReadOnlyList<MonitorInfo> monitors)
    {
        if (string.IsNullOrWhiteSpace(preferredMonitorId) ||
            string.Equals(preferredMonitorId, "AUTO", StringComparison.OrdinalIgnoreCase) ||
            monitors.Count == 0)
        {
            return -1;
        }

        string id = preferredMonitorId.Trim();
        string serial = preferredMonitorSerial?.Trim() ?? string.Empty;

        // Tier 1: Exact DevicePath match
        for (int i = 0; i < monitors.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(monitors[i].DevicePath) &&
                string.Equals(monitors[i].DevicePath, id, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        // Tier 2: HardwareId + EdidSerial match (survives port/dock changes)
        string savedHwId = ExtractDisplayIdTag(id);
        if (!string.IsNullOrWhiteSpace(serial) && !string.IsNullOrWhiteSpace(savedHwId))
        {
            for (int i = 0; i < monitors.Count; i++)
            {
                if (string.Equals(monitors[i].HardwareId, savedHwId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(monitors[i].EdidSerial, serial, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        // Tier 3: HardwareId match (if serial was saved, avoid cross-matching a monitor with a different non-empty serial)
        if (!string.IsNullOrWhiteSpace(savedHwId))
        {
            for (int i = 0; i < monitors.Count; i++)
            {
                if (!string.Equals(monitors[i].HardwareId, savedHwId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(serial) &&
                    !string.IsNullOrWhiteSpace(monitors[i].EdidSerial) &&
                    !string.Equals(monitors[i].EdidSerial, serial, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return i;
            }
        }

        // Tier 4: Exact DeviceName match
        for (int i = 0; i < monitors.Count; i++)
        {
            if (string.Equals(monitors[i].DeviceName, id, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    public static TargetResolutionResult ResolveTarget(AppSettings settings, IReadOnlyList<MonitorInfo>? monitors = null)
    {
        monitors ??= GetMonitors();
        if (monitors.Count == 0)
        {
            return new TargetResolutionResult(
                null,
                TargetSelectionKind.NoMonitors,
                OledDetectionConfidence.None,
                "No active displays detected");
        }

        if (!string.IsNullOrWhiteSpace(settings.PreferredMonitorId) &&
            !string.Equals(settings.PreferredMonitorId, "AUTO", StringComparison.OrdinalIgnoreCase))
        {
            int idx = FindMatchingMonitorIndex(settings.PreferredMonitorId, settings.PreferredMonitorSerial, monitors);
            if (idx >= 0)
            {
                MonitorInfo matched = monitors[idx];
                (OledDetectionConfidence conf, _, string evalReason) = EvaluateOledCandidate(matched);
                string reason = string.IsNullOrEmpty(evalReason) ? "Manually selected" : $"Pinned · {evalReason}";
                return new TargetResolutionResult(matched, TargetSelectionKind.ManualMatch, conf, reason);
            }

            return new TargetResolutionResult(
                null,
                TargetSelectionKind.ManualDisconnected,
                OledDetectionConfidence.None,
                "Selected display is disconnected");
        }

        var scored = monitors
            .Select((m, index) =>
            {
                (OledDetectionConfidence confidence, int score, string reason) = EvaluateOledCandidate(m);
                return (Monitor: m, Index: index, Confidence: confidence, Score: score, Reason: reason);
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => !x.Monitor.IsPrimary)
            .ThenBy(x => x.Index)
            .ToList();

        if (scored.Count > 0)
        {
            var best = scored[0];
            bool isAmbiguous = scored.Count(c => c.Confidence == OledDetectionConfidence.High) > 1 ||
                               scored.Count(c => c.Confidence >= OledDetectionConfidence.Medium && c.Score == best.Score) > 1;
            return new TargetResolutionResult(
                best.Monitor,
                TargetSelectionKind.AutoDetected,
                best.Confidence,
                best.Reason,
                isAmbiguous);
        }

        MonitorInfo fallback = monitors.FirstOrDefault(m => !m.IsPrimary) ?? monitors[0];
        return new TargetResolutionResult(
            fallback,
            TargetSelectionKind.AutoFallback,
            OledDetectionConfidence.None,
            "No OLED signature detected — using fallback display");
    }

    public static MonitorInfo? ResolveTargetMonitor(AppSettings settings, IReadOnlyList<MonitorInfo>? monitors = null) =>
        ResolveTarget(settings, monitors).Monitor;

    public static string FormatDiagnosticsReport(IReadOnlyList<MonitorInfo> monitors, TargetResolutionResult resolution)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"DimMyOLED {Program.AppVersion} Display Diagnostics");
        sb.AppendLine($"MonitorCount: {monitors.Count}");
        string targetDesc = resolution.Monitor is null
            ? "None"
            : $"{resolution.Monitor.ShortName} ({resolution.Monitor.DeviceName}, HwId={resolution.Monitor.HardwareId})";
        sb.AppendLine($"ResolvedTarget: {targetDesc}");
        sb.AppendLine($"Selection: {resolution.SelectionKind} | Confidence: {resolution.Confidence} | Ambiguous: {resolution.IsAmbiguous}");
        sb.AppendLine($"Reason: {resolution.Reason}");
        sb.AppendLine();

        for (int i = 0; i < monitors.Count; i++)
        {
            MonitorInfo m = monitors[i];
            (OledDetectionConfidence conf, int score, string reason) = EvaluateOledCandidate(m);
            string techName = FormatOutputTechnology(m.OutputTechnology);
            string maxNits = m.HdrMaxLuminanceNits.HasValue
                ? m.HdrMaxLuminanceNits.Value.ToString("0.#", CultureInfo.InvariantCulture)
                : "n/a";
            string minNits = m.HdrMinLuminanceNits.HasValue
                ? m.HdrMinLuminanceNits.Value.ToString("0.000#", CultureInfo.InvariantCulture)
                : "n/a";

            sb.AppendLine($"[{i + 1}] Device={m.DeviceName} | Primary={m.IsPrimary} | Bounds={m.Bounds.Width}x{m.Bounds.Height}");
            sb.AppendLine($"    HwId={(string.IsNullOrEmpty(m.HardwareId) ? "(none)" : m.HardwareId)} | Friendly={(string.IsNullOrEmpty(m.FriendlyName) ? "(none)" : m.FriendlyName)}");
            sb.AppendLine($"    EdidPanel={(string.IsNullOrEmpty(m.EdidPanelText) ? "(none)" : m.EdidPanelText)} | Output={techName} (Internal={m.IsInternalPanel})");
            sb.AppendLine($"    HDR10_PQ={m.SupportsHdr10Pq} | MaxNits={maxNits} | MinNits={minNits} | SerialPresent={!string.IsNullOrWhiteSpace(m.EdidSerial)}");
            sb.AppendLine($"    Detection: Confidence={conf} (Score={score}) | Reason={(string.IsNullOrEmpty(reason) ? "(none)" : reason)}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string FormatOutputTechnology(uint tech) => tech switch
    {
        0 => "Other",
        NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_HDMI => "HDMI",
        NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS => "LVDS",
        NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EXTERNAL => "DisplayPort",
        NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED => "eDP",
        NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED => "UDI_Embedded",
        NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL => "Internal",
        _ => $"0x{tech:X}"
    };

    private static Dictionary<string, DisplayTargetMetadata> QueryDisplayTargetMetadata()
    {
        var result = new Dictionary<string, DisplayTargetMetadata>(StringComparer.OrdinalIgnoreCase);

        uint pathCount = 0;
        uint modeCount = 0;
        NativeMethods.DISPLAYCONFIG_PATH_INFO[] paths = [];
        NativeMethods.DISPLAYCONFIG_MODE_INFO[] modes = [];

        bool queried = false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (NativeMethods.GetDisplayConfigBufferSizes(
                    NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                    out pathCount,
                    out modeCount) != 0 || pathCount == 0)
            {
                return result;
            }

            paths = new NativeMethods.DISPLAYCONFIG_PATH_INFO[pathCount];
            modes = new NativeMethods.DISPLAYCONFIG_MODE_INFO[modeCount];

            int status = NativeMethods.QueryDisplayConfig(
                NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                ref pathCount,
                paths,
                ref modeCount,
                modes,
                IntPtr.Zero);

            if (status == 0)
            {
                queried = true;
                break;
            }

            if (status != NativeMethods.ERROR_INSUFFICIENT_BUFFER)
            {
                return result;
            }
        }

        if (!queried)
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
            if (string.IsNullOrWhiteSpace(gdiName))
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
            EdidInfo? edid = EdidParser.ReadFromRegistry(devicePath);

            if (string.IsNullOrWhiteSpace(friendly) && edid is not null && !string.IsNullOrWhiteSpace(edid.MonitorName))
            {
                friendly = edid.MonitorName;
            }

            uint outputTech = targetName.outputTechnology != 0
                ? targetName.outputTechnology
                : path.targetInfo.outputTechnology;

            var candidate = new MonitorInfo
            {
                HMonitor = IntPtr.Zero,
                DeviceName = gdiName,
                HardwareId = hardwareId,
                FriendlyName = friendly,
                DevicePath = devicePath,
                EdidPanelText = edid?.PanelText ?? string.Empty,
                EdidSerial = edid?.SerialNumber ?? string.Empty,
                OutputTechnology = outputTech,
                SupportsHdr10Pq = edid?.SupportsHdr10Pq ?? false,
                HdrMaxLuminanceNits = edid?.MaxLuminanceNits,
                HdrMinLuminanceNits = edid?.MinLuminanceNits,
                Bounds = default,
                WorkArea = default,
                IsPrimary = false
            };

            (OledDetectionConfidence conf, int score, string reason) = EvaluateOledCandidate(candidate);
            var metadata = new DisplayTargetMetadata(
                HardwareId: hardwareId,
                FriendlyName: friendly,
                DevicePath: devicePath,
                EdidPanelText: candidate.EdidPanelText,
                EdidSerial: candidate.EdidSerial,
                OutputTechnology: outputTech,
                SupportsHdr10Pq: candidate.SupportsHdr10Pq,
                HdrMaxLuminanceNits: candidate.HdrMaxLuminanceNits,
                HdrMinLuminanceNits: candidate.HdrMinLuminanceNits,
                OledConfidence: conf,
                OledScore: score,
                OledMatchReason: reason);

            if (result.TryGetValue(gdiName, out DisplayTargetMetadata? existing))
            {
                if (ShouldReplaceClonedMetadata(existing, metadata))
                {
                    result[gdiName] = metadata;
                }
            }
            else
            {
                result[gdiName] = metadata;
            }
        }

        return result;
    }

    private static bool ShouldReplaceClonedMetadata(DisplayTargetMetadata existing, DisplayTargetMetadata incoming)
    {
        if (incoming.OledScore != existing.OledScore)
        {
            return incoming.OledScore > existing.OledScore;
        }

        int existingRichness = MetadataRichness(existing);
        int incomingRichness = MetadataRichness(incoming);
        return incomingRichness > existingRichness;
    }

    private static int MetadataRichness(DisplayTargetMetadata m) =>
        (!string.IsNullOrWhiteSpace(m.HardwareId) ? 1 : 0) +
        (!string.IsNullOrWhiteSpace(m.FriendlyName) ? 1 : 0) +
        (!string.IsNullOrWhiteSpace(m.EdidPanelText) ? 1 : 0) +
        (!string.IsNullOrWhiteSpace(m.EdidSerial) ? 1 : 0);

    internal static string GetBrandName(string? hardwareId)
    {
        if (string.IsNullOrWhiteSpace(hardwareId) || hardwareId.Length < 3)
        {
            return string.Empty;
        }

        return hardwareId[..3].ToUpperInvariant() switch
        {
            "ACR" => "Acer",
            "AOC" => "AOC",
            "APP" => "Apple",
            "ASR" => "ASRock",
            "ASU" or "AUS" => "ASUS",
            "AUO" => "AUO",
            "BNQ" => "BenQ",
            "BOE" => "BOE",
            "CMN" or "CMO" => "Innolux",
            "COR" => "Corsair",
            "DEL" => "Dell",
            "EIZ" or "ENC" => "EIZO",
            "FUS" => "Fujitsu",
            "GBT" => "Gigabyte",
            "GSM" or "LGD" => "LG",
            "HPN" or "HWP" => "HP",
            "HSD" => "HannStar",
            "IVM" => "iiyama",
            "KTC" => "KTC",
            "LEN" => "Lenovo",
            "MEI" or "PAN" => "Panasonic",
            "MSI" => "MSI",
            "NEC" => "NEC",
            "PHL" => "Philips",
            "RAZ" => "Razer",
            "SAM" or "SDC" or "SEC" => "Samsung",
            "SHP" => "Sharp",
            "SNY" => "Sony",
            "SPT" => "Sceptre",
            "TOS" => "Toshiba",
            "VSC" => "ViewSonic",
            _ => string.Empty
        };
    }

    internal static string ExtractHardwareId(string devicePath, ushort edidManufactureId, ushort edidProductCodeId)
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
            // EDID manufacturer ID is packed big-endian 3x 5-bit letters; product code is already little-endian in DISPLAYCONFIG.
            ushort mfg = (ushort)((edidManufactureId >> 8) | (edidManufactureId << 8));
            char c1 = (char)(((mfg >> 10) & 0x1F) + 'A' - 1);
            char c2 = (char)(((mfg >> 5) & 0x1F) + 'A' - 1);
            char c3 = (char)((mfg & 0x1F) + 'A' - 1);
            ushort prod = edidProductCodeId;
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
