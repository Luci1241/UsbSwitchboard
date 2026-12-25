using System.Windows;
using System.Windows.Interop;
using UsbSwitchboard.App.Services;
using UsbSwitchboard.App.ViewModels;
using UsbSwitchboard.Core.Services;

namespace UsbSwitchboard.App;

public partial class MainWindow : Window
{
    private readonly DeviceChangeMonitor _monitor = new();
    private readonly MainViewModel _vm;
    private HwndSource? _hwndSource;

    public MainWindow()
    {
        InitializeComponent();
        var config = new ConfigStore();
        _vm = new MainViewModel(config);
        DataContext = _vm;

        _monitor.DevicesChanged += (_, _) => Dispatcher.BeginInvoke(() => _ = _vm.RefreshAsync());

        Loaded += (_, _) =>
        {
            var helper = new WindowInteropHelper(this);
            _hwndSource = HwndSource.FromHwnd(helper.Handle);
            _hwndSource?.AddHook(_monitor.WndProc);
            _ = _vm.RefreshAsync();
        };

        Closed += (_, _) =>
        {
            _hwndSource?.RemoveHook(_monitor.WndProc);
            _monitor.Dispose();
        };
    }
}
