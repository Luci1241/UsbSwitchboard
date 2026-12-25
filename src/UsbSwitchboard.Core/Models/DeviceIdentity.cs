using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace UsbSwitchboard.Core.Models;

/// <summary>
/// Stable identity for a physical USB device, used to persist custom names.
/// Priority: VID+PID+Serial > VID+PID+InstancePath-hash > full InstanceId.
/// </summary>
public sealed class DeviceIdentity
{
    public string Key { get; }
    public string? Vid { get; }
    public string? Pid { get; }
    public string? Serial { get; }
    public string InstanceId { get; }

    private static readonly Regex VidPidRegex = new(
        @"VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})", RegexOptions.Compiled);

    private DeviceIdentity(string key, string? vid, string? pid, string? serial, string instanceId)
    {
        Key = key; Vid = vid; Pid = pid; Serial = serial; InstanceId = instanceId;
    }

    public static DeviceIdentity FromInstanceId(string instanceId)
    {
        var parts = instanceId.Split('\\');
        string? vid = null, pid = null, serial = null;

        var m = VidPidRegex.Match(instanceId);
        if (m.Success) { vid = m.Groups[1].Value.ToUpperInvariant(); pid = m.Groups[2].Value.ToUpperInvariant(); }

        // Instance ID format: USB\VID_xxxx&PID_xxxx\<serial-or-generated-id>
        // Windows-generated IDs (no real serial) often contain '&' or are pure port indices.
        if (parts.Length >= 3)
        {
            string candidate = parts[^1];
            // Heuristic: real serials are alnum and not pure port-location patterns like "5&1234567&0&3"
            if (!candidate.Contains('&') && candidate.Length >= 4)
                serial = candidate;
        }

        string key;
        if (vid != null && pid != null && serial != null)
            key = $"USB\\VID_{vid}&PID_{pid}\\{serial}";                        // most stable: survives port moves
        else if (vid != null && pid != null)
        {
            // No reliable serial -> hash the full instance id (stable until port change)
            key = "USB\\VID_" + vid + "&PID_" + pid + "\\NOHASH\\" + ShortHash(instanceId);
        }
        else
            key = "INST\\" + ShortHash(instanceId);

        return new DeviceIdentity(key, vid, pid, serial, instanceId);
    }

    private static string ShortHash(string input)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..16];
}