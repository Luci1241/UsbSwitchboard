using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using UsbSwitchboard.App.Services;
using UsbSwitchboard.Core.Models;
using UsbSwitchboard.Core.Services;

namespace UsbSwitchboard.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly DeviceEnumerator _enumerator = new();
    private readonly DeviceControlService _control;
    private readonly ConfigStore _config;
    private List<UsbDeviceInfo> _lastDevices = new();
    private int _refreshVersion;

    public ObservableCollection<ControllerGroupViewModel> ControllerGroups { get; } = new();

    private bool _showStale;
    public bool ShowStale
    {
        get => _showStale;
        set
        {
            if (_showStale == value) return;
            _showStale = value;
            _config.Config.ShowStaleDevices = value;
            _config.Save();
            OnChanged();
            RebuildGroups();
        }
    }

    private bool _showHidden;
    public bool ShowHidden
    {
        get => _showHidden;
        set
        {
            if (_showHidden == value) return;
            _showHidden = value;
            _config.Config.ShowHiddenDevices = value;
            _config.Save();
            OnChanged();
            RebuildGroups();
        }
    }

    private bool _confirmBeforeDisable;
    public bool ConfirmBeforeDisable
    {
        get => _confirmBeforeDisable;
        set
        {
            if (_confirmBeforeDisable == value) return;
            _confirmBeforeDisable = value;
            _config.Config.ConfirmBeforeDisable = value;
            _config.Save();
            OnChanged();
        }
    }

    private string _searchText = "";
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value) return;
            _searchText = value;
            OnChanged();
            RebuildGroups();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private bool _isRefreshing;
    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (_isRefreshing == value) return;
            _isRefreshing = value;
            OnChanged();
            OnChanged(nameof(RefreshButtonText));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string RefreshButtonText => IsRefreshing ? "Refreshing..." : "⟳ Refresh";

    private string _statusMessage = "Loading USB devices...";
    public string StatusMessage
    {
        get => _statusMessage;
        private set { _statusMessage = value; OnChanged(); }
    }

    private bool _hasVisibleDevices;
    public bool HasVisibleDevices
    {
        get => _hasVisibleDevices;
        private set
        {
            if (_hasVisibleDevices == value) return;
            _hasVisibleDevices = value;
            OnChanged();
            OnChanged(nameof(ShowEmptyState));
        }
    }

    public bool ShowEmptyState => !HasVisibleDevices && !IsRefreshing;

    public bool IsElevated { get; }

    public ICommand RefreshCommand { get; }
    public ICommand RenameCommand { get; }
    public ICommand ResetNameCommand { get; }
    public ICommand ToggleDeviceCommand { get; }
    public ICommand HideCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }
    public ICommand ClearSearchCommand { get; }

    public MainViewModel(ConfigStore config)
    {
        _config = config;
        _control = new DeviceControlService(AppLogger.Info);
        _showStale = config.Config.ShowStaleDevices;
        _showHidden = config.Config.ShowHiddenDevices;
        _confirmBeforeDisable = config.Config.ConfirmBeforeDisable;
        IsElevated = new System.Security.Principal.WindowsPrincipal(
            System.Security.Principal.WindowsIdentity.GetCurrent())
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);

        RefreshCommand = new RelayCommand(() => _ = RefreshAsync(), () => !IsRefreshing);
        RenameCommand = new RelayCommand<DeviceViewModel>(Rename);
        ResetNameCommand = new RelayCommand<DeviceViewModel>(ResetName, vm => vm?.HasCustomName == true);
        ToggleDeviceCommand = new RelayCommand<DeviceViewModel>(vm => _ = ToggleAsync(vm), vm => vm?.CanToggle == true);
        HideCommand = new RelayCommand<DeviceViewModel>(ToggleHide);
        MoveUpCommand = new RelayCommand<DeviceViewModel>(vm => Move(vm, -1), vm => CanMove(vm, -1));
        MoveDownCommand = new RelayCommand<DeviceViewModel>(vm => Move(vm, +1), vm => CanMove(vm, +1));
        ClearSearchCommand = new RelayCommand(() => SearchText = "", () => !string.IsNullOrEmpty(SearchText));
    }

    public async Task RefreshAsync()
    {
        int version = Interlocked.Increment(ref _refreshVersion);
        IsRefreshing = true;
        OnChanged(nameof(ShowEmptyState));

        try
        {
            var devices = await Task.Run(() => _enumerator.Enumerate(includePhantom: true));

            // Discard stale result if a newer refresh was triggered while enumerating
            if (version != Volatile.Read(ref _refreshVersion)) return;

            _lastDevices = devices;
            RebuildGroups();
        }
        catch (Exception ex)
        {
            if (version != Volatile.Read(ref _refreshVersion)) return;
            AppLogger.Error("Enumeration failed.", ex);
            StatusMessage = "Enumeration failed";
            MessageBox.Show($"Device enumeration failed:\n{ex.Message}", "USB Switchboard",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (version == Volatile.Read(ref _refreshVersion))
            {
                IsRefreshing = false;
                OnChanged(nameof(ShowEmptyState));
            }
        }
    }

    private void RebuildGroups()
    {
        string query = _searchText.Trim();
        int totalVisible = 0;
        int disabledCount = 0;
        int hiddenCount = 0;

        ControllerGroups.Clear();
        foreach (var g in _enumerator.BuildTopology(_lastDevices))
        {
            var cg = new ControllerGroupViewModel { Name = g.ControllerName };
            foreach (var d in g.Devices.Where(d => d.Safety != DeviceSafety.Critical))
            {
                bool hidden = _config.IsHidden(d.Identity.Key);
                if (hidden) hiddenCount++;

                if (d.Presence == DevicePresence.NotPresent && !ShowStale) continue;
                if (hidden && !ShowHidden) continue;

                var vm = new DeviceViewModel(d, _config.GetCustomName(d.Identity.Key), hidden);
                if (!MatchesSearch(vm, g.ControllerName, query)) continue;

                cg.Devices.Add(vm);
                totalVisible++;
                if (d.Presence == DevicePresence.Present && d.EnabledState == DeviceEnabledState.Disabled)
                    disabledCount++;
            }

            if (cg.Devices.Count > 0)
            {
                ApplySavedOrder(cg);
                ControllerGroups.Add(cg);
            }
        }

        HasVisibleDevices = totalVisible > 0;
        UpdateSummaryStatus(totalVisible, disabledCount, hiddenCount);
        CommandManager.InvalidateRequerySuggested();
    }

    private static bool MatchesSearch(DeviceViewModel vm, string controllerName, string query)
    {
        if (string.IsNullOrEmpty(query)) return true;

        return vm.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || vm.WindowsName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || vm.VidPid.Contains(query, StringComparison.OrdinalIgnoreCase)
            || vm.PortLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
            || controllerName.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateSummaryStatus(int visibleCount, int disabledCount, int hiddenCount)
    {
        var parts = new List<string> { $"{visibleCount} {(visibleCount == 1 ? "device" : "devices")}" };
        if (disabledCount > 0) parts.Add($"{disabledCount} disabled");
        if (hiddenCount > 0 && !ShowHidden) parts.Add($"{hiddenCount} hidden");
        StatusMessage = string.Join(" · ", parts);
    }

    /// <summary>
    /// Sorts a group's devices by the saved order. Devices not in the saved list
    /// keep their enumeration order at the end (LINQ OrderBy is stable).
    /// </summary>
    private void ApplySavedOrder(ControllerGroupViewModel group)
    {
        var order = _config.Config.DeviceOrder;
        if (order.Count == 0) return;

        var sorted = group.Devices
            .OrderBy(vm =>
            {
                int idx = order.IndexOf(vm.Device.Identity.Key);
                return idx < 0 ? int.MaxValue : idx;
            })
            .ToList();

        group.Devices.Clear();
        foreach (var vm in sorted) group.Devices.Add(vm);
    }

    private bool CanMove(DeviceViewModel? vm, int delta)
    {
        if (vm is null) return false;
        foreach (var g in ControllerGroups)
        {
            int i = g.Devices.IndexOf(vm);
            if (i < 0) continue;
            int j = i + delta;
            return j >= 0 && j < g.Devices.Count;
        }
        return false;
    }

    private void Move(DeviceViewModel? vm, int delta)
    {
        if (vm is null) return;
        foreach (var g in ControllerGroups)
        {
            int i = g.Devices.IndexOf(vm);
            if (i < 0) continue;
            int j = i + delta;
            if (j < 0 || j >= g.Devices.Count) return;

            var visibleKeys = ControllerGroups
                .SelectMany(grp => grp.Devices.Select(d => d.Device.Identity.Key))
                .ToList();
            string keyA = g.Devices[i].Device.Identity.Key;
            string keyB = g.Devices[j].Device.Identity.Key;

            g.Devices.Move(i, j);
            _config.SwapDeviceOrder(visibleKeys, keyA, keyB);
            CommandManager.InvalidateRequerySuggested();
            return;
        }
    }

    private void ToggleHide(DeviceViewModel? vm)
    {
        if (vm is null) return;
        bool newHidden = !vm.IsHidden;
        _config.SetHidden(vm.Device.Identity.Key, newHidden);
        RebuildGroups();
        StatusMessage = $"{(newHidden ? "Hidden" : "Restored")} {vm.DisplayName}";
    }

    private async Task ToggleAsync(DeviceViewModel? vm)
    {
        if (vm is null || !vm.IsPresent || vm.IsBusy) return;
        bool targetEnable = !vm.IsOn;

        if (!targetEnable)
        {
            if (vm.Device.Safety == DeviceSafety.Critical)
            {
                MessageBox.Show("This device is system-critical (controller, hub, or core input) and cannot be disabled.",
                    "Protected device", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Always warn on Caution (keyboard/mouse) devices even if general confirmation is disabled
            if (ConfirmBeforeDisable || vm.IsCaution)
            {
                var warn = vm.IsCaution
                    ? "\n\n⚠ This is a system input device (keyboard/mouse). Disabling it may make your PC hard to control."
                    : "";
                var r = MessageBox.Show($"Disable \"{vm.DisplayName}\"?{warn}",
                    "Confirm disable", MessageBoxButton.YesNo,
                    vm.IsCaution ? MessageBoxImage.Warning : MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
            }
        }

        vm.IsBusy = true;
        vm.BusyText = targetEnable ? "Enabling..." : "Disabling...";
        StatusMessage = $"{vm.BusyText} {vm.DisplayName}";
        CommandManager.InvalidateRequerySuggested();

        try
        {
            var result = await Task.Run(() => _control.SetEnabled(vm.Device, targetEnable));
            if (!result.Success)
            {
                AppLogger.Error($"SetEnabled({vm.Device.InstanceId}, {targetEnable}) failed: {result.Error}");
                StatusMessage = $"Failed to {(targetEnable ? "enable" : "disable")} {vm.DisplayName}";
                if (result.RequiresElevation)
                {
                    MessageBox.Show("Windows denied the request. Restart USB Switchboard as Administrator.",
                        "Elevation required", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    MessageBox.Show($"Failed to change device state:\n{result.Error}",
                        "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                AppLogger.Info($"{(targetEnable ? "Enabled" : "Disabled")} {vm.Device.InstanceId}" +
                               (result.NeedsRestart ? " (restart required)" : ""));
                vm.Device.EnabledState = targetEnable ? DeviceEnabledState.Enabled : DeviceEnabledState.Disabled;
                if (result.NeedsRestart)
                    vm.Device.PnpStatus |= Core.Native.CfgMgr32.DN_NEED_RESTART;

                vm.RefreshFromModel();
                StatusMessage = result.NeedsRestart
                    ? $"{(targetEnable ? "Enabled" : "Disabled")} {vm.DisplayName} — restart required"
                    : $"{(targetEnable ? "Enabled" : "Disabled")} {vm.DisplayName}";

                if (result.NeedsRestart)
                {
                    MessageBox.Show(
                        $"\"{vm.DisplayName}\" was {(targetEnable ? "enabled" : "disabled")}, but Windows reports a restart is required (another app may still be holding the device open).",
                        "Restart required", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
        }
        finally
        {
            vm.IsBusy = false;
            vm.BusyText = null;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Rename(DeviceViewModel? vm)
    {
        if (vm is null) return;
        var dlg = new Dialogs.RenameDialog(vm.DisplayName) { Owner = Application.Current.MainWindow };
        if (dlg.ShowDialog() == true)
        {
            string name = dlg.DeviceName.Trim();
            string? stored = string.IsNullOrEmpty(name) ? null : name;
            _config.SetCustomName(vm.Device.Identity.Key, stored, vm.Device.Identity, vm.WindowsName);
            vm.CustomName = stored;
            if (!string.IsNullOrWhiteSpace(_searchText))
                RebuildGroups();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void ResetName(DeviceViewModel? vm)
    {
        if (vm is null) return;
        _config.SetCustomName(vm.Device.Identity.Key, null, vm.Device.Identity, null);
        vm.CustomName = null;
        if (!string.IsNullOrWhiteSpace(_searchText))
            RebuildGroups();
        CommandManager.InvalidateRequerySuggested();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? n = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public sealed class ControllerGroupViewModel
{
    public string Name { get; set; } = "";
    public ObservableCollection<DeviceViewModel> Devices { get; } = new();
}

public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => _execute();
}

public sealed class RelayCommand<T> : ICommand
{
    private readonly Action<T?> _execute;
    private readonly Func<T?, bool>? _canExecute;

    public RelayCommand(Action<T?> execute, Func<T?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter is T t ? t : default) ?? true;
    public void Execute(object? parameter) => _execute(parameter is T t ? t : default);
}
