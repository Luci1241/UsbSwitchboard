namespace UsbSwitchboard.Core.Models;

public enum DevicePresence
{
    Present,
    NotPresent,
    Unknown
}

public enum DeviceEnabledState
{
    Enabled,
    Disabled,
    Unknown
}

public enum DeviceSafety
{
    Normal,    // safe to disable (game controllers, headsets, etc.)
    Caution,   // disabling may make the PC hard to control (keyboard, mouse)
    Critical   // never disable (host controllers, root hubs)
}