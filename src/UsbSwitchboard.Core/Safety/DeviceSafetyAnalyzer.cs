using UsbSwitchboard.Core.Models;

namespace UsbSwitchboard.Core.Safety;

public static class DeviceSafetyAnalyzer
{
    private static readonly HashSet<string> CriticalServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "USBXHCI",
        "USBEHCI",
        "USBOHCI",
        "USBUHCI",
        "USBHUB",
        "USBHUB3",
        "USB4HostRouter",
        "USB4DeviceRouter"
    };

    private static readonly HashSet<string> CautionServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "kbdhid",
        "mouhid"
    };

    public static void Classify(UsbDeviceInfo d)
    {
        // Host controllers (PCI-rooted USB class devices) and root hubs: never allow disabling
        if (d.InstanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)
            || d.HardwareIds.Any(h => h.StartsWith("USB\\ROOT_HUB", StringComparison.OrdinalIgnoreCase))
            || (d.Service != null && CriticalServices.Contains(d.Service))
            || (string.Equals(d.DeviceClass, "USB", StringComparison.OrdinalIgnoreCase)
                && d.HardwareIds.Any(h => h.Contains("PCI\\VEN_", StringComparison.OrdinalIgnoreCase))))
        {
            d.Safety = DeviceSafety.Critical;
            return;
        }

        // Keyboards/mice (including composite USB devices whose children are Keyboard/Mouse)
        if (IsCoreInputSubtree(d, new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
        {
            d.Safety = DeviceSafety.Caution;
            return;
        }

        d.Safety = DeviceSafety.Normal;
    }

    private static bool IsCoreInputSubtree(UsbDeviceInfo d, HashSet<string> visited)
    {
        if (!visited.Add(d.InstanceId)) return false;

        if (string.Equals(d.DeviceClass, "Keyboard", StringComparison.OrdinalIgnoreCase)
            || string.Equals(d.DeviceClass, "Mouse", StringComparison.OrdinalIgnoreCase)
            || (d.Service != null && CautionServices.Contains(d.Service)))
        {
            return true;
        }

        foreach (var child in d.Children)
        {
            if (IsCoreInputSubtree(child, visited))
                return true;
        }

        return false;
    }
}
