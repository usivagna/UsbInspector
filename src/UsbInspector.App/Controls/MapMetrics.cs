using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace UsbInspector_App.Controls;

/// <summary>
/// Sizes shared by the map's XAML and the code that draws its wires, so lines meet the things they
/// connect. Everything holding text grows with the user's text size setting.
/// </summary>
public static class MapMetrics
{
    private static readonly double TextScale = new UISettings().TextScaleFactor;

    public const double RailLeft = 32;
    public const double RailSpacing = 32;
    public const double RowPadding = 9;
    public const double MergeWidth = 46;
    public const double LinkWidth = 40;
    public const double PinGap = 4;
    public const double GuideWidth = 26;
    private const double DevicesMinWidth = 280;
    private const double RightPadding = 16;

    public static double ControllerSize => 26 * TextScale;
    public static double PinWidth => 88 * TextScale;
    public static double PinHeight => 26 * TextScale;
    public static double SocketWidth => 224 * TextScale;
    public static double SocketHeight => 58 * TextScale;
    public static double DeviceHeight => 48 * TextScale;
    public static double HeaderHeight => 44 * TextScale;
    public static double PinsColumnWidth => PinWidth + MergeWidth;
    public static double SocketColumnWidth => SocketWidth + LinkWidth;
    public static Thickness SocketMargin => new(MergeWidth, 0, LinkWidth, 0);

    /// <summary>Space for the rails, up to where the port labels start.</summary>
    public static double RailsWidth(int rails) => RailLeft + (Math.Max(rails, 1) * RailSpacing);

    public static double RailX(int rail) => RailLeft + (rail * RailSpacing);

    public static double MapMinWidth(int rails)
        => RailsWidth(rails) + PinsColumnWidth + SocketColumnWidth + DevicesMinWidth + RightPadding;

    public static Thickness AfterRails(int rails) => new(RailsWidth(rails), 0, 0, 0);

    /// <summary>Height of the part of a row that the port labels and socket are centred in.</summary>
    public static double BlockHeight(int pins) => Math.Max(SocketHeight, (pins * PinHeight) + ((pins - 1) * PinGap));

    /// <summary>Lines the first device up with the middle of its socket.</summary>
    public static Thickness DevicesMargin(int pins) => new(0, (BlockHeight(pins) - DeviceHeight) / 2, 0, 0);

    /// <summary>Centre of a port label, measured from the top of the block.</summary>
    public static double PinCenter(int index, int pins)
    {
        double stack = (pins * PinHeight) + ((pins - 1) * PinGap);
        return ((BlockHeight(pins) - stack) / 2) + (index * (PinHeight + PinGap)) + (PinHeight / 2);
    }
}

/// <summary>Places each controller's letter directly above its rail.</summary>
public sealed partial class RailPanel : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0;
        foreach (UIElement child in Children)
        {
            child.Measure(availableSize);
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(MapMetrics.RailsWidth(Children.Count), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (int i = 0; i < Children.Count; i++)
        {
            Size size = Children[i].DesiredSize;
            Children[i].Arrange(new Rect(MapMetrics.RailX(i) - (size.Width / 2), finalSize.Height - size.Height, size.Width, size.Height));
        }

        return finalSize;
    }
}
