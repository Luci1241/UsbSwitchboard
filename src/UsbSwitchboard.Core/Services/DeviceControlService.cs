using System.ComponentModel;
using System.Runtime.InteropServices;
using UsbSwitchboard.Core.Models;
using UsbSwitchboard.Core.Native;

namespace UsbSwitchboard.Core.Services;

public sealed class DeviceControlService
{
    public sealed record ControlResult(
        bool Success,
        string? Error,
        bool RequiresElevation = false,
        bool NeedsRestart = false);

    private readonly Action<string>? _log;

    public DeviceControlService(Action<string>? log = null)
    {
        _log = log;
    }

    public ControlResult SetEnabled(UsbDeviceInfo device, bool enable)
    {
        if (device.Presence != DevicePresence.Present)
            return new(false, "Device is not currently connected.");

        if (device.Safety == DeviceSafety.Critical)
            return new(false, "This device is protected and cannot be disabled from USB Switchboard.");

        var set = SetupApi.SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (set == SetupApi.INVALID_HANDLE_VALUE)
            return new(false, $"SetupDiCreateDeviceInfoList failed: {LastError()}");

        try
        {
            var data = new SetupApi.SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SetupApi.SP_DEVINFO_DATA>() };
            if (!SetupApi.SetupDiOpenDeviceInfo(set, device.InstanceId, IntPtr.Zero, 0, ref data))
            {
                int openErr = Marshal.GetLastWin32Error();
                return new(false, $"Could not open device: {new Win32Exception(openErr).Message}",
                    RequiresElevation: openErr == SetupApi.ERROR_ACCESS_DENIED);
            }

            var pcp = new SetupApi.SP_PROPCHANGE_PARAMS
            {
                ClassInstallHeader = new SetupApi.SP_CLASSINSTALL_HEADER
                {
                    cbSize = Marshal.SizeOf<SetupApi.SP_CLASSINSTALL_HEADER>(),
                    InstallFunction = SetupApi.DIF_PROPERTYCHANGE
                },
                StateChange = (uint)(enable ? SetupApi.DICS.ENABLE : SetupApi.DICS.DISABLE),
                Scope = SetupApi.DICS_FLAG_GLOBAL,
                HwProfile = 0
            };

            if (!SetupApi.SetupDiSetClassInstallParams(set, ref data, ref pcp, Marshal.SizeOf(pcp)))
            {
                int paramErr = Marshal.GetLastWin32Error();
                return new(false, $"SetClassInstallParams failed: {new Win32Exception(paramErr).Message}",
                    RequiresElevation: paramErr == SetupApi.ERROR_ACCESS_DENIED);
            }

            if (!SetupApi.SetupDiCallClassInstaller(SetupApi.DIF_PROPERTYCHANGE, set, ref data))
            {
                int err = Marshal.GetLastWin32Error();
                _log?.Invoke($"DIF_PROPERTYCHANGE({device.InstanceId}, enable={enable}) failed with error {err}");
                return new(false, $"Class installer failed: {new Win32Exception(err).Message}",
                    RequiresElevation: err == SetupApi.ERROR_ACCESS_DENIED);
            }

            bool needsRestart = false;
            var installParams = new SetupApi.SP_DEVINSTALL_PARAMS
            {
                cbSize = Marshal.SizeOf<SetupApi.SP_DEVINSTALL_PARAMS>(),
                DriverPath = string.Empty
            };
            if (SetupApi.SetupDiGetDeviceInstallParams(set, ref data, ref installParams))
            {
                needsRestart = (installParams.Flags & (SetupApi.DI_NEEDREBOOT | SetupApi.DI_NEEDRESTART)) != 0;
            }
            else
            {
                int ipErr = Marshal.GetLastWin32Error();
                _log?.Invoke($"SetupDiGetDeviceInstallParams failed (error {ipErr}, cbSize={installParams.cbSize})");
            }

            return new(true, null, NeedsRestart: needsRestart);
        }
        finally
        {
            SetupApi.SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static string LastError() => new Win32Exception(Marshal.GetLastWin32Error()).Message;
}
