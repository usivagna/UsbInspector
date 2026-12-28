using Microsoft.UI.Xaml;

namespace UsbInspector_App.Controls;

/// <summary>Visibility helpers for x:Bind and code-behind.</summary>
public static class Visible
{
    public static Visibility When(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Unless(bool condition) => When(!condition);

    public static Visibility WhenAny(int count) => When(count > 0);

    public static Visibility WhenNone(int count) => When(count == 0);

    public static Visibility WhenSet(object? value) => When(value is not null);
}
