using UsbSwitchboard.Core.Native;

namespace UsbSwitchboard.Core.Models;

public sealed class UsbDeviceInfo
{
    public required string InstanceId { get; init; }
    public required DeviceIdentity Identity { get; init; }
    public required int DevInst { get; init; }

    public string? FriendlyName { get; set; }
    public string? DeviceDesc { get; set; }
    public string? Manufacturer { get; set; }
    public string? DeviceClass { get; set; }
    public string? Service { get; set; }
    public string[] HardwareIds { get; set; } = [];

    public DevicePresence Presence { get; set; }
    public DeviceEnabledState EnabledState { get; set; }
    public uint PnpStatus { get; set; }
    public uint ProblemCode { get; set; }

    public string? ParentInstanceId { get; set; }
    public string? ControllerName { get; set; }
    public List<UsbDeviceInfo> Children { get; } = new();

    public string? LocationInfo { get; set; }         // e.g. "Port_#0003.Hub_#0001"
    public string[] LocationPaths { get; set; } = []; // e.g. PCIROOT(...)#USBROOT(0)#USB(3)
    public int? PortNumber { get; set; }              // parsed only when confidently determinable

    public bool IsCompositeParent { get; set; }
    public DeviceSafety Safety { get; set; } = DeviceSafety.Normal;

    public string WindowsName => FriendlyName ?? DeviceDesc ?? "(unnamed device)";
    public bool IsRemovable => (PnpStatus & CfgMgr32.DN_REMOVABLE) != 0;
    public bool IsDisableable { get; set; }
    public bool NeedsRestart => (PnpStatus & CfgMgr32.DN_NEED_RESTART) != 0
                             || ProblemCode == CfgMgr32.CM_PROB_NEED_RESTART;

    public DeviceEnabledState ComputeEnabledState()
    {
        if (Presence == DevicePresence.NotPresent) return DeviceEnabledState.Unknown;
        if (ProblemCode == CfgMgr32.CM_PROB_DISABLED || ProblemCode == CfgMgr32.CM_PROB_HARDWARE_DISABLED)
            return DeviceEnabledState.Disabled;
        if (ProblemCode != 0) return DeviceEnabledState.Unknown;
        return (PnpStatus & CfgMgr32.DN_STARTED) != 0
            ? DeviceEnabledState.Enabled
            : DeviceEnabledState.Unknown;
    }
}
