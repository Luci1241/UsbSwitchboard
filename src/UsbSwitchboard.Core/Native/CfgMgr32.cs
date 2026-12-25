using System.Runtime.InteropServices;
using System.Text;

namespace UsbSwitchboard.Core.Native;

public static class CfgMgr32
{
    public const int CR_SUCCESS = 0;
    public const int CR_NO_SUCH_DEVNODE = 13;
    public const int CR_BUFFER_SMALL = 0x0000001A; // 26

    public const uint CM_PROB_NEED_RESTART = 14;
    public const uint CM_PROB_DISABLED = 22;
    public const uint CM_PROB_HARDWARE_DISABLED = 29;

    [Flags]
    public enum CM_LOCATE : uint
    {
        DEVNODE_NORMAL = 0,
        DEVNODE_PHANTOM = 1,   // include non-present devices
        DEVNODE_CANCELREMOVE = 2,
        DEVNODE_NOVALIDATION = 4
    }

    public const int DN_DISABLEABLE = 0x00002000;
    public const int DN_REMOVABLE = 0x00004000;
    public const int DN_PRIVATE_PROBLEM = 0x00008000;
    public const int DN_STARTED = 0x00000008;
    public const int DN_HAS_PROBLEM = 0x00000400;
    public const int DN_ROOT_ENUMERATED = 0x00000001;
    public const int DN_NEED_RESTART = 0x00000100;
    public const int DN_DRIVER_BLOCKED = 0x00000040;
    public const int DN_HARDWARE_DISABLED = 0x00000080;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Locate_DevNode(out int devInst, string? deviceID, CM_LOCATE flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Parent(out int parentDevInst, int devInst, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Child(out int childDevInst, int devInst, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Sibling(out int siblingDevInst, int devInst, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Device_ID(int devInst, StringBuilder buffer, int bufferLen, int flags);

    [DllImport("cfgmgr32.dll")]
    public static extern int CM_Get_DevNode_Status(out uint status, out uint problemCode, int devInst, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_DevNode_Registry_Property(int devInst, DevNodeProperty property,
        out uint regDataType, IntPtr buffer, ref uint bufferLen, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Request_Device_Eject(int devInst, IntPtr vetoType, IntPtr vetoName, int nameLen, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Query_And_Remove_SubTree(int devInst, IntPtr vetoType, IntPtr vetoName, int nameLen, int flags);

    public enum DevNodeProperty : uint
    {
        DEVICEDESC = 1,            // SPDRP_DEVICEDESC
        HARDWAREID = 2,            // SPDRP_HARDWAREID
        COMPATIBLEIDS = 3,
        SERVICE = 5,
        CLASS = 8,
        CLASSGUID = 9,
        DRIVER = 10,
        CONFIGFLAGS = 11,
        MFG = 12,                  // SPDRP_MFG
        FRIENDLYNAME = 13,
        LOCATION_INFO = 14,        // SPDRP_LOCATION_INFORMATION
        LOCATION_PATHS = 36,       // SPDRP_LOCATION_PATHS
        BUSNUMBER = 22,
        ADDRESS = 29,
        UINUMBER = 31,
        UINUMBER_DESC_FORMAT = 30,
        CHILDUIID = 46
    }

    public static string? GetStringProperty(int devInst, DevNodeProperty prop)
    {
        uint len = 0;
        int cr = CM_Get_DevNode_Registry_Property(devInst, prop, out _, IntPtr.Zero, ref len, 0);
        if ((cr != CR_SUCCESS && cr != CR_BUFFER_SMALL) || len == 0) return null;
        var buf = Marshal.AllocHGlobal((int)len);
        try
        {
            cr = CM_Get_DevNode_Registry_Property(devInst, prop, out _, buf, ref len, 0);
            if (cr != CR_SUCCESS || len == 0) return null;
            int charCount = (int)(len / sizeof(char));
            return charCount > 0 ? Marshal.PtrToStringUni(buf, charCount)?.TrimEnd('\0') : null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static string[]? GetMultiStringProperty(int devInst, DevNodeProperty prop)
    {
        uint len = 0;
        int cr = CM_Get_DevNode_Registry_Property(devInst, prop, out _, IntPtr.Zero, ref len, 0);
        if ((cr != CR_SUCCESS && cr != CR_BUFFER_SMALL) || len == 0) return null;
        var buf = Marshal.AllocHGlobal((int)len);
        try
        {
            cr = CM_Get_DevNode_Registry_Property(devInst, prop, out _, buf, ref len, 0);
            if (cr != CR_SUCCESS || len == 0) return null;
            int charCount = (int)(len / sizeof(char));
            if (charCount == 0) return null;
            string raw = Marshal.PtrToStringUni(buf, charCount) ?? "";
            return raw.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static string GetDeviceId(int devInst)
    {
        var sb = new StringBuilder(1024);
        return CM_Get_Device_ID(devInst, sb, sb.Capacity, 0) == CR_SUCCESS ? sb.ToString() : "";
    }
}