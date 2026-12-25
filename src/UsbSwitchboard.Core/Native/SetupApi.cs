using System.Runtime.InteropServices;

namespace UsbSwitchboard.Core.Native;

public static class SetupApi
{
    [Flags]
    public enum DiGetClassFlags : uint
    {
        DEFAULT = 1,
        PRESENT = 2,
        ALLCLASSES = 4,
        PROFILE = 8,
        DEVICEINTERFACE = 16
    }

    public enum DICS : uint
    {
        ENABLE = 1,
        DISABLE = 2,
        PROPCHANGE = 3,
        START = 4,
        STOP = 5
    }

    public const uint DIF_PROPERTYCHANGE = 0x12;
    public const uint DI_NEEDRESTART = 0x00000080;
    public const uint DI_NEEDREBOOT = 0x00000100;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_INVALID_DATA = 13;
    public const int ERROR_NO_SUCH_DEVINST = 0x20B;

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_CLASSINSTALL_HEADER
    {
        public int cbSize;
        public uint InstallFunction;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_PROPCHANGE_PARAMS
    {
        public SP_CLASSINSTALL_HEADER ClassInstallHeader;
        public uint StateChange;
        public uint Scope;
        public uint HwProfile;
    }

    public const uint DICS_FLAG_GLOBAL = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SP_DEVINSTALL_PARAMS
    {
        public int cbSize;
        public uint Flags;
        public uint FlagsEx;
        public IntPtr hwndParent;
        public IntPtr InstallMsgHandler;
        public IntPtr InstallMsgHandlerContext;
        public IntPtr FileQueue;
        public IntPtr ClassInstallReserved;
        public uint Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DriverPath;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    // DEVPKEY_Device_BusReportedDeviceDesc — the name the device itself reports
    public static readonly DEVPROPKEY DEVPKEY_Device_BusReportedDeviceDesc = new()
    {
        fmtid = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"),
        pid = 4
    };

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr hwndParent);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator,
        IntPtr hwndParent, DiGetClassFlags flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDeviceInstallParams(IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData, ref SP_DEVINSTALL_PARAMS deviceInstallParams);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiOpenDeviceInfo(IntPtr deviceInfoSet, string deviceInstanceId,
        IntPtr hwndParent, uint openFlags, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiSetClassInstallParams(IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData, ref SP_PROPCHANGE_PARAMS classInstallParams, int classInstallParamsSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiCallClassInstaller(uint installFunction,
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiChangeState(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDeviceProperty(
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        ref DEVPROPKEY propertyKey, out uint propertyType,
        IntPtr propertyBuffer, int propertyBufferSize, out int requiredSize, uint flags);

    public static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    /// <summary>
    /// Gets the bus-reported device description (the device's own product string,
    /// e.g. "VKBsim Gunfighter MCG Ultimate"). Returns null if unavailable.
    /// </summary>
    public static string? GetBusReportedName(string instanceId)
    {
        var set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (set == INVALID_HANDLE_VALUE) return null;

        try
        {
            return GetBusReportedName(set, instanceId);
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    /// <summary>
    /// Gets the bus-reported device description using a caller-supplied device info set
    /// (created with <see cref="SetupDiCreateDeviceInfoList"/>) to avoid recreating the set per device.
    /// </summary>
    public static string? GetBusReportedName(IntPtr deviceInfoSet, string instanceId)
    {
        var data = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
        if (!SetupDiOpenDeviceInfo(deviceInfoSet, instanceId, IntPtr.Zero, 0, ref data))
            return null;

        var key = DEVPKEY_Device_BusReportedDeviceDesc;
        SetupDiGetDeviceProperty(deviceInfoSet, ref data, ref key, out _, IntPtr.Zero, 0, out int size, 0);
        if (size <= 0) return null;

        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (!SetupDiGetDeviceProperty(deviceInfoSet, ref data, ref key, out _, buf, size, out _, 0))
                return null;
            int charCount = size / sizeof(char);
            return charCount > 0 ? Marshal.PtrToStringUni(buf, charCount)?.TrimEnd('\0') : null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}