using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace UsbInspector_App.Controls;

/// <summary>
/// Makes a horizontal ScrollViewer's content fill the width it has, and scroll only below a minimum.
/// Without this, content inside it is measured with unlimited width and never shortens its text.
/// </summary>
public static class ScrollFit
{
    public static readonly DependencyProperty MinContentWidthProperty = DependencyProperty.RegisterAttached(
        "MinContentWidth", typeof(double), typeof(ScrollFit), new PropertyMetadata(0.0, OnChanged));

    public static double GetMinContentWidth(ScrollViewer viewer) => (double)viewer.GetValue(MinContentWidthProperty);

    public static void SetMinContentWidth(ScrollViewer viewer, double value) => viewer.SetValue(MinContentWidthProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var viewer = (ScrollViewer)d;
        viewer.SizeChanged -= OnSizeChanged;
        viewer.SizeChanged += OnSizeChanged;
        Fit(viewer);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Fit((ScrollViewer)sender);

    private static void Fit(ScrollViewer viewer)
    {
        if (viewer.Content is FrameworkElement content && viewer.ActualWidth > 0)
        {
            content.Width = Math.Max(GetMinContentWidth(viewer), viewer.ActualWidth);
        }
    }
}
