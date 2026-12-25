namespace UsbSwitchboard.Core.Services;

/// <summary>
/// Listens for WM_DEVICECHANGE (DBT_DEVNODES_CHANGED / arrival / removal).
/// Debounces with a single timer so we re-enumerate at most once per burst.
/// </summary>
public sealed class DeviceChangeMonitor : IDisposable
{
    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVNODES_CHANGED = 0x0007;
    private const int DBT_DEVICEARRIVAL = 0x8000;
    private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;

    private readonly TimeSpan _debounce = TimeSpan.FromMilliseconds(750);
    private readonly object _gate = new();
    private System.Threading.Timer? _debounceTimer;
    private bool _disposed;

    public event EventHandler? DevicesChanged;

    public IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DEVICECHANGE)
        {
            int type = unchecked((int)wParam.ToInt64());
            if (type is DBT_DEVNODES_CHANGED or DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE)
                ScheduleRefresh();
        }
        return IntPtr.Zero;
    }

    private void ScheduleRefresh()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_debounceTimer is null)
            {
                _debounceTimer = new System.Threading.Timer(_ =>
                {
                    lock (_gate)
                    {
                        if (_disposed) return;
                    }
                    DevicesChanged?.Invoke(this, EventArgs.Empty);
                }, null, _debounce, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _debounceTimer.Change(_debounce, Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
    }
}
