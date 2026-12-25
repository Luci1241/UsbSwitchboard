using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace UsbSwitchboard.Core.Native;

public static class HidApi
{
    [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject,
        [Out] char[] buffer, int bufferLength);

    [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool HidD_GetManufacturerString(SafeFileHandle hidDeviceObject,
        [Out] char[] buffer, int bufferLength);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator,
        IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet,
        IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFile(string fileName,
        uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    public const uint DIGCF_PRESENT = 0x00000002;
    public const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    public const uint FILE_SHARE_READ = 0x00000001;
    public const uint FILE_SHARE_WRITE = 0x00000002;
    public const uint OPEN_EXISTING = 3;

    public static readonly Guid GUID_DEVINTERFACE_HID = new("4d1e55b2-f16f-11cf-88cb-001111000030");

    private static readonly Regex VidPidPathRegex = new(
        @"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Enumerates all present HID device interfaces once and returns a map of
    /// "VID:PID" (uppercase) to the device's USB/HID product string.
    /// </summary>
    public static Dictionary<string, string> GetAllHidProductNames()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        IntPtr deviceInfoSet = IntPtr.Zero;

        try
        {
            var guid = GUID_DEVINTERFACE_HID;
            deviceInfoSet = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero,
                DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);

            if (deviceInfoSet == IntPtr.Zero || deviceInfoSet == SetupApi.INVALID_HANDLE_VALUE)
                return names;

            var interfaceData = new SP_DEVICE_INTERFACE_DATA
            {
                cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
            };

            var buffer = new char[128];

            for (uint i = 0; SetupDiEnumDeviceInterfaces(deviceInfoSet, IntPtr.Zero,
                ref guid, i, ref interfaceData); i++)
            {
                SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData,
                    IntPtr.Zero, 0, out uint requiredSize, IntPtr.Zero);

                if (requiredSize == 0) continue;

                IntPtr detailData = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    // SP_DEVICE_INTERFACE_DETAIL_DATA_W cbSize: 8 bytes on x64, 6 bytes on x86 Unicode
                    Marshal.WriteInt32(detailData, IntPtr.Size == 8 ? 8 : 6);

                    if (!SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData,
                        detailData, requiredSize, out _, IntPtr.Zero))
                        continue;

                    string devicePath = Marshal.PtrToStringUni(detailData + 4) ?? "";
                    var match = VidPidPathRegex.Match(devicePath);
                    if (!match.Success) continue;

                    string key = $"{match.Groups[1].Value.ToUpperInvariant()}:{match.Groups[2].Value.ToUpperInvariant()}";
                    if (names.ContainsKey(key)) continue;

                    // desiredAccess = 0 opens metadata-only so keyboards, mice, and busy HID devices succeed
                    using var handle = CreateFile(devicePath,
                        0,
                        FILE_SHARE_READ | FILE_SHARE_WRITE,
                        IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);

                    if (handle.IsInvalid) continue;

                    Array.Clear(buffer);
                    if (HidD_GetProductString(handle, buffer, buffer.Length * sizeof(char)))
                    {
                        int nul = Array.IndexOf(buffer, '\0');
                        string name = (nul >= 0 ? new string(buffer, 0, nul) : new string(buffer)).Trim();
                        if (!string.IsNullOrEmpty(name))
                            names[key] = name;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailData);
                }
            }
        }
        finally
        {
            if (deviceInfoSet != IntPtr.Zero && deviceInfoSet != SetupApi.INVALID_HANDLE_VALUE)
                SetupApi.SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }

        return names;
    }

    /// <summary>
    /// Get the product name from a HID device by VID/PID.
    /// Returns null if device not found or not accessible.
    /// </summary>
    public static string? GetHidProductName(string vid, string pid)
    {
        var all = GetAllHidProductNames();
        return all.TryGetValue($"{vid.ToUpperInvariant()}:{pid.ToUpperInvariant()}", out var name)
            ? name
            : null;
    }
}
