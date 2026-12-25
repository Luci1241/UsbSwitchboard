using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace UsbSwitchboard.App;

public partial class App : Application { }

public sealed class PrivilegesTextConverter : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c)
        => v is true
            ? "Administrator · Full control"
            : "Standard user · Run as Administrator to toggle devices";
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

public sealed class EmptyStringToVisibilityConverter : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c)
        => string.IsNullOrEmpty(v as string) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}
