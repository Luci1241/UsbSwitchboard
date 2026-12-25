using System.ComponentModel;
using System.Runtime.CompilerServices;
using UsbSwitchboard.Core.Models;

namespace UsbSwitchboard.App.ViewModels;

public sealed class DeviceViewModel : INotifyPropertyChanged
{
    public UsbDeviceInfo Device { get; }
    private string? _customName;
    private bool _isHidden;
    private bool _isBusy;
    private string? _busyText;

    public DeviceViewModel(UsbDeviceInfo device, string? customName, bool isHidden = false)
    {
        Device = device;
        _customName = string.IsNullOrWhiteSpace(customName) ? null : customName;
        _isHidden = isHidden;
    }

    public string DisplayName => _customName ?? Device.WindowsName;

    public string? CustomName
    {
        get => _customName;
        set
        {
            _customName = string.IsNullOrWhiteSpace(value) ? null : value;
            OnChanged();
            OnChanged(nameof(DisplayName));
            OnChanged(nameof(ShowWindowsName));
            OnChanged(nameof(HasCustomName));
        }
    }

    public bool HasCustomName => !string.IsNullOrWhiteSpace(_customName);
    public string WindowsName => Device.WindowsName;
    public bool ShowWindowsName => _customName != null && _customName != Device.WindowsName;

    public bool IsHidden
    {
        get => _isHidden;
        set
        {
            _isHidden = value;
            OnChanged();
            OnChanged(nameof(HideButtonText));
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            _isBusy = value;
            OnChanged();
            OnChanged(nameof(CanToggle));
            OnChanged(nameof(ToggleButtonText));
            OnChanged(nameof(ToggleToolTip));
        }
    }

    public string? BusyText
    {
        get => _busyText;
        set
        {
            _busyText = value;
            OnChanged();
            OnChanged(nameof(ToggleButtonText));
        }
    }

    public string HideButtonText => _isHidden ? "Unhide" : "Hide";

    public string VidPid => Device.Identity.Vid is not null
        ? $"VID_{Device.Identity.Vid} PID_{Device.Identity.Pid}" : "";

    public string PortLabel => Device.PortNumber is int p
        ? $"Port {p}"
        : "Port info unavailable";

    public string StatusText
    {
        get
        {
            if (Device.Presence == DevicePresence.NotPresent) return "Disconnected";
            if (Device.NeedsRestart) return "Restart Required";
            return Device.EnabledState switch
            {
                DeviceEnabledState.Enabled => "Enabled",
                DeviceEnabledState.Disabled => "Disabled",
                _ => "Error / Unknown"
            };
        }
    }

    public bool IsPresent => Device.Presence == DevicePresence.Present;
    public bool IsOn => Device.EnabledState == DeviceEnabledState.Enabled;
    public bool HasChildren => Device.Children.Count > 0;
    public bool IsComposite => Device.IsCompositeParent;
    public bool IsCaution => Device.Safety == DeviceSafety.Caution;
    public bool IsDisableable => Device.IsDisableable;
    public bool NeedsRestart => Device.NeedsRestart;
    public DeviceSafety Safety => Device.Safety;

    // Allow re-enabling even if Windows reports DN_DISABLEABLE=0 while disabled
    public bool CanToggle => IsPresent && !IsBusy && (!IsOn || IsDisableable);

    public string ToggleButtonText => IsBusy
        ? (_busyText ?? "Working...")
        : !IsPresent
            ? "OFFLINE"
            : IsOn
                ? "ON"
                : "OFF";

    public string ToggleToolTip
    {
        get
        {
            if (IsBusy) return _busyText ?? "Changing device state...";
            if (!IsPresent) return "Device is not currently connected";
            if (IsOn && !IsDisableable) return "Windows does not allow disabling this device";
            return IsOn ? "Click to disable this device" : "Click to enable this device";
        }
    }

    public void RefreshFromModel()
    {
        OnChanged(nameof(StatusText));
        OnChanged(nameof(IsOn));
        OnChanged(nameof(IsPresent));
        OnChanged(nameof(IsDisableable));
        OnChanged(nameof(NeedsRestart));
        OnChanged(nameof(CanToggle));
        OnChanged(nameof(ToggleButtonText));
        OnChanged(nameof(ToggleToolTip));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? n = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
