using System.Text;
using Microsoft.Win32;

namespace DimMyOLED;

internal sealed record EdidInfo(
    string MonitorName,
    string PanelText,
    string SerialNumber,
    bool SupportsHdr10Pq,
    double? MaxLuminanceNits,
    double? MaxFrameAverageLuminanceNits,
    double? MinLuminanceNits);

internal static class EdidParser
{
    private static readonly byte[] EdidHeader = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];

    public static EdidInfo? ReadFromRegistry(string devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return null;
        }

        string[] parts = devicePath.Split('#', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 ||
            !parts[0].EndsWith("DISPLAY", StringComparison.OrdinalIgnoreCase) ||
            parts[1].Contains('\\') || parts[1].Contains('/') ||
            parts[2].Contains('\\') || parts[2].Contains('/'))
        {
            return null;
        }

        try
        {
            string subKeyPath = $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters";
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(subKeyPath, writable: false);
            if (key?.GetValue("EDID") is byte[] edidBytes)
            {
                return Parse(edidBytes);
            }
        }
        catch
        {
            // Ignore registry access failures; DisplayConfig metadata remains available.
        }

        return null;
    }

    public static EdidInfo? Parse(ReadOnlySpan<byte> edid)
    {
        if (edid.Length < 128 || !edid[..8].SequenceEqual(EdidHeader))
        {
            return null;
        }

        string monitorName = string.Empty;
        string serialString = string.Empty;
        List<string>? panelTexts = null;

        ReadOnlySpan<int> descriptorOffsets = [54, 72, 90, 108];
        foreach (int off in descriptorOffsets)
        {
            if (edid[off] == 0x00 && edid[off + 1] == 0x00 && edid[off + 2] == 0x00)
            {
                byte tag = edid[off + 3];
                switch (tag)
                {
                    case 0xFC:
                    {
                        string text = ReadDescriptorAscii(edid.Slice(off + 5, 13));
                        if (!string.IsNullOrEmpty(text))
                        {
                            monitorName = text;
                        }
                        break;
                    }
                    case 0xFE:
                    {
                        string text = ReadDescriptorAscii(edid.Slice(off + 5, 13));
                        if (!string.IsNullOrEmpty(text))
                        {
                            panelTexts ??= [];
                            panelTexts.Add(text);
                        }
                        break;
                    }
                    case 0xFF:
                    {
                        string text = ReadDescriptorAscii(edid.Slice(off + 5, 13));
                        if (!string.IsNullOrEmpty(text))
                        {
                            serialString = text;
                        }
                        break;
                    }
                }
            }
        }

        if (string.IsNullOrEmpty(serialString))
        {
            uint numericSerial = (uint)(edid[12] | (edid[13] << 8) | (edid[14] << 16) | (edid[15] << 24));
            if (numericSerial != 0 && numericSerial != 0x01010101)
            {
                serialString = numericSerial.ToString("X8");
            }
        }

        string panelText = panelTexts is not null ? string.Join(" ", panelTexts) : string.Empty;

        bool supportsHdr10Pq = false;
        double? maxLum = null;
        double? maxFall = null;
        double? minLum = null;

        int extCount = edid[126];
        for (int b = 1; b <= extCount && (b + 1) * 128 <= edid.Length; b++)
        {
            ReadOnlySpan<byte> ext = edid.Slice(b * 128, 128);
            if (ext[0] != 0x02)
            {
                continue;
            }

            int dtdStart = ext[2];
            if (dtdStart < 4 || dtdStart > 127)
            {
                continue;
            }

            int pos = 4;
            while (pos < dtdStart)
            {
                int tag = (ext[pos] >> 5) & 0x07;
                int len = ext[pos] & 0x1F;
                if (pos + 1 + len > dtdStart)
                {
                    break;
                }

                // Tag 7 = Extended Tag; Extended Tag 0x06 = HDR Static Metadata Data Block
                if (tag == 7 && len >= 3 && ext[pos + 1] == 0x06)
                {
                    byte eotf = ext[pos + 2];
                    supportsHdr10Pq = (eotf & 0x04) != 0;

                    byte cvMax = len >= 4 ? ext[pos + 4] : (byte)0;
                    byte cvMaxFall = len >= 5 ? ext[pos + 5] : (byte)0;
                    byte cvMin = len >= 6 ? ext[pos + 6] : (byte)0;

                    maxLum = cvMax > 0 ? 50.0 * Math.Pow(2.0, cvMax / 32.0) : null;
                    maxFall = cvMaxFall > 0 ? 50.0 * Math.Pow(2.0, cvMaxFall / 32.0) : null;
                    minLum = (cvMin > 0 && maxLum.HasValue)
                        ? maxLum.Value * Math.Pow(cvMin / 255.0, 2.0) / 100.0
                        : null;
                }

                pos += 1 + len;
            }
        }

        return new EdidInfo(
            MonitorName: monitorName,
            PanelText: panelText,
            SerialNumber: serialString,
            SupportsHdr10Pq: supportsHdr10Pq,
            MaxLuminanceNits: maxLum,
            MaxFrameAverageLuminanceNits: maxFall,
            MinLuminanceNits: minLum);
    }

    private static string ReadDescriptorAscii(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length);
        foreach (byte b in bytes)
        {
            if (b == 0x00 || b == 0x0A)
            {
                break;
            }

            if (b >= 0x20 && b <= 0x7E)
            {
                sb.Append((char)b);
            }
        }

        return sb.ToString().Trim();
    }
}
