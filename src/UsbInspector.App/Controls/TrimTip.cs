using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace UsbInspector_App.Controls;

/// <summary>Offers a text block's full text as a tooltip, but only while some of it is cut off.</summary>
public static class TrimTip
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(TrimTip), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(TextBlock text) => (bool)text.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(TextBlock text, bool value) => text.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((TextBlock)d).IsTextTrimmedChanged += (text, _) => Update(text);

        // Lists reuse their rows, so one name that is too long can take the place of another.
        d.RegisterPropertyChangedCallback(TextBlock.TextProperty, (text, _) => Update((TextBlock)text));
    }

    private static void Update(TextBlock text) => ToolTipService.SetToolTip(text, text.IsTextTrimmed ? text.Text : null);
}
