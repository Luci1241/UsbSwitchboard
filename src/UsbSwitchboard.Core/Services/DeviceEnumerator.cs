using System.Text.RegularExpressions;
using UsbSwitchboard.Core.Models;
using UsbSwitchboard.Core.Native;
using UsbSwitchboard.Core.Safety;

namespace UsbSwitchboard.Core.Services;

public sealed class DeviceEnumerator
{
    public const string DisconnectedGroupName = "Disconnected Devices";
    public const string OtherControllersGroupName = "Other USB Controllers";

    private static readonly Regex PortRegex = new(
        @"Port_#(\d+)\.Hub_#(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex VidPidRegex = new(
        @"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] GenericNamePatterns =
    [
        "HID-compliant",
        "USB Input Device",
        "USB Composite Device",
        "USB Device",
        "Generic USB Hub",
        "USB Root Hub",
        "USB Human Interface Device",
        "HID Keyboard Device",
        "HID-compliant mouse",
        "HID-compliant game controller",
        "HID-compliant vendor-defined device",
        "USB Audio Device",
        "USB Mass Storage Device",
        "USB Storage Device",
        "USB Video Device",
        "Unknown",
        "USB Hub"
    ];

    private static readonly HashSet<string> HostControllerServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "USBXHCI",
        "USBEHCI",
        "USBOHCI",
        "USBUHCI",
        "USB4HostRouter"
    };

    public List<UsbDeviceInfo> Enumerate(bool includePhantom)
    {
        var flags = includePhantom
            ? CfgMgr32.CM_LOCATE.DEVNODE_PHANTOM
            : CfgMgr32.CM_LOCATE.DEVNODE_NORMAL;

        var devices = new Dictionary<string, UsbDeviceInfo>(StringComparer.OrdinalIgnoreCase);

        WalkTree(0, flags, devices, parentUsb: null, currentController: null);

        // First pass: single-pass HID product descriptor lookup
        var hidNames = HidApi.GetAllHidProductNames();
        EnrichFromHidDescriptors(devices.Values, hidNames);

        // Second pass: bus-reported description using a single SetupAPI device info set
        var infoSet = SetupApi.SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (infoSet != SetupApi.INVALID_HANDLE_VALUE)
        {
            try
            {
                foreach (var device in devices.Values.Where(d => d.Presence == DevicePresence.Present))
                {
                    if (IsGenericName(device.FriendlyName))
                    {
                        var busName = SetupApi.GetBusReportedName(infoSet, device.InstanceId);
                        if (!string.IsNullOrEmpty(busName) && !IsGenericName(busName))
                            device.FriendlyName = busName;
                    }
                }
            }
            finally
            {
                SetupApi.SetupDiDestroyDeviceInfoList(infoSet);
            }
        }

        // Third pass: for any device missing a controller name (e.g. phantom nodes), probe ancestors
        foreach (var device in devices.Values.Where(d => string.IsNullOrEmpty(d.ControllerName)))
        {
            device.ControllerName = FindControllerViaParentWalk(device.DevInst);
        }

        // Fourth pass: spread good names across nodes with the same VID:PID if still generic
        EnrichFromVidPidSiblings(devices.Values);

        // Fifth pass: apply fallback label only after native HID/bus-reported/sibling enrichment
        foreach (var device in devices.Values)
        {
            if (string.IsNullOrWhiteSpace(device.FriendlyName))
                device.FriendlyName = BuildFallbackName(device.InstanceId, device.Manufacturer);
        }

        // Collapse child interface/HID nodes into their physical USB device root without dropping identical VID:PID devices
        var list = DeduplicateDevices(devices.Values.ToList());
        foreach (var d in list) DeviceSafetyAnalyzer.Classify(d);
        return list;
    }

    private void WalkTree(int devInst, CfgMgr32.CM_LOCATE flags,
        Dictionary<string, UsbDeviceInfo> devices, UsbDeviceInfo? parentUsb, string? currentController)
    {
        int current = devInst;
        if (current == 0)
        {
            int cr = CfgMgr32.CM_Locate_DevNode(out current, null, flags);
            if (cr != CfgMgr32.CR_SUCCESS) return;
        }

        while (current != 0)
        {
            string instanceId = CfgMgr32.GetDeviceId(current);
            UsbDeviceInfo? thisDevice = null;
            string? controllerForChildren = currentController;

            if (IsUsbHostController(current, instanceId, out string? controllerName))
            {
                controllerForChildren = controllerName ?? currentController;
            }
            else if (IsUsbRelated(instanceId))
            {
                thisDevice = BuildDeviceInfo(current, instanceId, currentController);
                devices[instanceId] = thisDevice;
                if (parentUsb != null)
                {
                    thisDevice.ParentInstanceId = parentUsb.InstanceId;
                    parentUsb.Children.Add(thisDevice);
                }
            }

            if (CfgMgr32.CM_Get_Child(out int child, current, 0) == CfgMgr32.CR_SUCCESS)
                WalkTree(child, flags, devices, thisDevice ?? parentUsb, controllerForChildren);

            if (CfgMgr32.CM_Get_Sibling(out int sibling, current, 0) != CfgMgr32.CR_SUCCESS)
                break;
            current = sibling;
        }
    }

    private static bool IsUsbHostController(int devInst, string instanceId, out string? controllerName)
    {
        controllerName = null;
        if (!instanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
            return false;

        string? deviceClass = CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.CLASS);
        string? service = CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.SERVICE);

        bool isUsbController =
            string.Equals(deviceClass, "USB", StringComparison.OrdinalIgnoreCase)
            || (service != null && HostControllerServices.Contains(service));

        if (!isUsbController) return false;

        controllerName = CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.FRIENDLYNAME)
                      ?? CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.DEVICEDESC);
        return true;
    }

    private static string? FindControllerViaParentWalk(int devInst)
    {
        if (devInst == 0) return null;
        int current = devInst;
        for (int depth = 0; depth < 16; depth++)
        {
            if (CfgMgr32.CM_Get_Parent(out int parent, current, 0) != CfgMgr32.CR_SUCCESS || parent == 0)
                break;
            string parentId = CfgMgr32.GetDeviceId(parent);
            if (IsUsbHostController(parent, parentId, out string? controllerName))
                return controllerName;
            current = parent;
        }
        return null;
    }

    private static bool IsUsbRelated(string instanceId)
        => instanceId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase)
        || instanceId.StartsWith("HID\\VID_", StringComparison.OrdinalIgnoreCase)
        || instanceId.StartsWith("USBPRINT\\", StringComparison.OrdinalIgnoreCase)
        || instanceId.StartsWith("USBSTOR\\", StringComparison.OrdinalIgnoreCase);

    private static UsbDeviceInfo BuildDeviceInfo(int devInst, string instanceId, string? controllerName)
    {
        int cr = CfgMgr32.CM_Get_DevNode_Status(out uint status, out uint problem, devInst, 0);
        bool present = cr == CfgMgr32.CR_SUCCESS;

        string? friendlyName = CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.FRIENDLYNAME);
        string? deviceDesc = CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.DEVICEDESC);
        string? mfg = CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.MFG);
        string? deviceClass = CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.CLASS);
        string? locationInfo = CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.LOCATION_INFO);

        string? initialName = GetInitialProductName(friendlyName, deviceDesc);

        var info = new UsbDeviceInfo
        {
            InstanceId = instanceId,
            Identity = DeviceIdentity.FromInstanceId(instanceId),
            DevInst = devInst,
            FriendlyName = initialName,
            DeviceDesc = deviceDesc,
            Manufacturer = mfg,
            DeviceClass = deviceClass,
            Service = CfgMgr32.GetStringProperty(devInst, CfgMgr32.DevNodeProperty.SERVICE),
            HardwareIds = CfgMgr32.GetMultiStringProperty(devInst, CfgMgr32.DevNodeProperty.HARDWAREID) ?? [],
            LocationInfo = locationInfo,
            LocationPaths = CfgMgr32.GetMultiStringProperty(devInst, CfgMgr32.DevNodeProperty.LOCATION_PATHS) ?? [],
            PortNumber = ParsePortNumber(locationInfo),
            PnpStatus = status,
            ProblemCode = problem,
            Presence = present ? DevicePresence.Present : DevicePresence.NotPresent,
            IsDisableable = (status & CfgMgr32.DN_DISABLEABLE) != 0,
            ControllerName = controllerName
        };

        info.EnabledState = info.ComputeEnabledState();
        info.IsCompositeParent = info.HardwareIds.Any(h =>
            h.Equals("USB\\COMPOSITE", StringComparison.OrdinalIgnoreCase));

        return info;
    }

    private static string? GetInitialProductName(string? friendlyName, string? deviceDesc)
    {
        if (!string.IsNullOrEmpty(friendlyName) && !IsGenericName(friendlyName))
            return friendlyName;

        if (!string.IsNullOrEmpty(deviceDesc) && !IsGenericName(deviceDesc))
            return deviceDesc;

        return null;
    }

    private static string BuildFallbackName(string instanceId, string? mfg)
    {
        var vidPid = ParseVidPid(instanceId);
        if (!string.IsNullOrEmpty(mfg) && vidPid != null)
            return $"{mfg} {vidPid}";

        if (vidPid != null)
            return $"USB Device {vidPid}";

        return "Unknown Device";
    }

    internal static bool IsGenericName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;

        foreach (var pattern in GenericNamePatterns)
        {
            if (name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    internal static int? ParsePortNumber(string? locationInfo)
    {
        if (string.IsNullOrEmpty(locationInfo)) return null;
        var m = PortRegex.Match(locationInfo);
        return m.Success && int.TryParse(m.Groups[1].Value, out int p) ? p : null;
    }

    private static void EnrichFromHidDescriptors(
        IEnumerable<UsbDeviceInfo> devices, Dictionary<string, string> hidNames)
    {
        if (hidNames.Count == 0) return;

        foreach (var device in devices)
        {
            if (!IsGenericName(device.FriendlyName)) continue;

            var vidPid = ParseVidPid(device.InstanceId);
            if (vidPid == null) continue;

            if (hidNames.TryGetValue(vidPid, out var realName) && !IsGenericName(realName))
                device.FriendlyName = realName;
        }
    }

    private static void EnrichFromVidPidSiblings(IEnumerable<UsbDeviceInfo> devices)
    {
        var byVidPid = new Dictionary<string, List<UsbDeviceInfo>>(StringComparer.OrdinalIgnoreCase);

        foreach (var device in devices)
        {
            var vidPid = ParseVidPid(device.InstanceId);
            if (vidPid == null) continue;

            if (!byVidPid.TryGetValue(vidPid, out var list))
                byVidPid[vidPid] = list = new List<UsbDeviceInfo>();
            list.Add(device);
        }

        foreach (var group in byVidPid.Values)
        {
            var bestName = group
                .Select(d => d.FriendlyName)
                .Where(n => !string.IsNullOrEmpty(n) && !IsGenericName(n))
                .OrderByDescending(n => n!.Length)
                .FirstOrDefault();

            if (bestName == null) continue;

            foreach (var device in group)
            {
                if (IsGenericName(device.FriendlyName))
                    device.FriendlyName = bestName;
            }
        }
    }

    private static string? ParseVidPid(string instanceId)
    {
        var m = VidPidRegex.Match(instanceId);
        return m.Success ? $"{m.Groups[1].Value.ToUpperInvariant()}:{m.Groups[2].Value.ToUpperInvariant()}" : null;
    }

    /// <summary>
    /// Collapses child PnP records (&amp;MI_xx interface nodes and HID\ nodes) into their
    /// physical USB parent device root using the parent-child hierarchy, while preserving
    /// separate physical devices that share the same VID:PID.
    /// </summary>
    internal static List<UsbDeviceInfo> DeduplicateDevices(List<UsbDeviceInfo> devices)
    {
        var byId = new Dictionary<string, UsbDeviceInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in devices)
            byId[d.InstanceId] = d;

        var groups = new Dictionary<string, List<UsbDeviceInfo>>(StringComparer.OrdinalIgnoreCase);

        foreach (var d in devices)
        {
            string rootKey = FindPhysicalRootInstanceId(d, byId);
            if (!groups.TryGetValue(rootKey, out var list))
                groups[rootKey] = list = new List<UsbDeviceInfo>();
            list.Add(d);
        }

        var result = new List<UsbDeviceInfo>(groups.Count);
        foreach (var (rootKey, list) in groups)
        {
            if (list.Count == 1)
            {
                result.Add(list[0]);
                continue;
            }

            // Prefer the actual root node; fallback to highest present non-interface USB node
            var best = list.FirstOrDefault(d => string.Equals(d.InstanceId, rootKey, StringComparison.OrdinalIgnoreCase))
                    ?? list
                        .OrderByDescending(d => d.Presence == DevicePresence.Present)
                        .ThenBy(d => d.InstanceId.Contains("&MI_", StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(d => d.InstanceId.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase))
                        .First();

            foreach (var d in list)
            {
                if (ReferenceEquals(d, best)) continue;

                // Preserve child references for safety analysis (e.g. Keyboard/Mouse child on composite parent)
                if (!best.Children.Contains(d))
                    best.Children.Add(d);

                foreach (var c in d.Children)
                {
                    if (!ReferenceEquals(c, best) && !best.Children.Contains(c))
                        best.Children.Add(c);
                }

                // Propagate a better non-generic name from collapsed descendants up to the physical root
                if (IsGenericName(best.FriendlyName) && !IsGenericName(d.FriendlyName))
                    best.FriendlyName = d.FriendlyName;

                if (string.IsNullOrEmpty(best.ControllerName) && !string.IsNullOrEmpty(d.ControllerName))
                    best.ControllerName = d.ControllerName;
            }

            result.Add(best);
        }

        return result;
    }

    private static string FindPhysicalRootInstanceId(
        UsbDeviceInfo start, Dictionary<string, UsbDeviceInfo> byId)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        UsbDeviceInfo? candidateRoot = IsPhysicalUsbRoot(start) ? start : null;
        UsbDeviceInfo? current = start;

        while (current != null && visited.Add(current.InstanceId))
        {
            if (IsPhysicalUsbRoot(current))
                candidateRoot = current;

            if (current.ParentInstanceId != null && byId.TryGetValue(current.ParentInstanceId, out var parent))
            {
                // Stop ascending once we reach a hub/controller (no VID_ in parent)
                if (!parent.InstanceId.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase)
                    && !parent.InstanceId.StartsWith("HID\\VID_", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                current = parent;
            }
            else
            {
                break;
            }
        }

        return candidateRoot?.InstanceId ?? start.InstanceId;
    }

    private static bool IsPhysicalUsbRoot(UsbDeviceInfo d)
        => d.InstanceId.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase)
        && !d.InstanceId.Contains("&MI_", StringComparison.OrdinalIgnoreCase);

    public List<TopologyGroup> BuildTopology(List<UsbDeviceInfo> allDevices)
    {
        var groups = new Dictionary<string, TopologyGroup>(StringComparer.OrdinalIgnoreCase);

        foreach (var device in allDevices.Where(IsPhysicalDeviceNode))
        {
            string controller = !string.IsNullOrWhiteSpace(device.ControllerName)
                ? device.ControllerName
                : device.Presence == DevicePresence.NotPresent
                    ? DisconnectedGroupName
                    : OtherControllersGroupName;

            if (!groups.TryGetValue(controller, out var g))
                groups[controller] = g = new TopologyGroup { ControllerName = controller };
            g.Devices.Add(device);
        }

        return groups.Values
            .OrderBy(g => string.Equals(g.ControllerName, DisconnectedGroupName, StringComparison.OrdinalIgnoreCase) ? 2
                        : string.Equals(g.ControllerName, OtherControllersGroupName, StringComparison.OrdinalIgnoreCase) ? 1
                        : 0)
            .ThenBy(g => g.ControllerName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsPhysicalDeviceNode(UsbDeviceInfo d)
        => d.InstanceId.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase)
        || d.InstanceId.StartsWith("HID\\VID_", StringComparison.OrdinalIgnoreCase);
}

public sealed class TopologyGroup
{
    public required string ControllerName { get; init; }
    public List<UsbDeviceInfo> Devices { get; } = new();
}
