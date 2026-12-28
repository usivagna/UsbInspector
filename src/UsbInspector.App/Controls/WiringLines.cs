using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using UsbInspector.Core.Models;
using UsbInspector_App.ViewModels;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace UsbInspector_App.Controls;

/// <summary>
/// Draws one row's wiring: the controller rails passing through, a tap from a rail to each port label, the
/// wires that merge into the socket, and the link from the socket to whatever is plugged in.
/// </summary>
public sealed partial class WiringLines : Canvas
{
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(SocketRow), typeof(WiringLines),
        new PropertyMetadata(null, (d, e) => ((WiringLines)d).OnRowChanged(e.OldValue as SocketRow, e.NewValue as SocketRow)));

    public WiringLines()
    {
        IsHitTestVisible = false;
        SizeChanged += (_, _) => Draw();
    }

    public SocketRow? Row
    {
        get => (SocketRow?)GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    private void OnRowChanged(SocketRow? oldRow, SocketRow? newRow)
    {
        if (oldRow is not null)
        {
            oldRow.PropertyChanged -= OnRowPropertyChanged;
        }

        if (newRow is not null)
        {
            newRow.PropertyChanged += OnRowPropertyChanged;
        }

        Draw();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SocketRow.IsEmphasized))
        {
            Draw();
        }
    }

    private void Draw()
    {
        Children.Clear();
        if (Row is not { } row || ActualHeight <= 0)
        {
            return;
        }

        int pins = row.Pins.Count;
        double top = (row.HasHeader ? MapMetrics.HeaderHeight : 0) + MapMetrics.RowPadding;
        double thickness = row.IsEmphasized ? 3.5 : 2;

        for (int rail = 0; rail < row.RailStartsAbove.Length; rail++)
        {
            if (row.RailStartsAbove[rail])
            {
                double x = MapMetrics.RailX(rail);
                double end = row.RailContinuesBelow[rail]
                    ? ActualHeight
                    : top + Enumerable.Range(0, pins).Where(i => row.Pins[i].Rail == rail).Max(i => MapMetrics.PinCenter(i, pins));
                Add("WireRail", Line(x, 0, x, end));
            }
        }

        double labelsLeft = MapMetrics.RailsWidth(row.RailStartsAbove.Length);
        double labelsRight = labelsLeft + MapMetrics.PinWidth;
        double socketLeft = labelsRight + MapMetrics.MergeWidth;
        double socketRight = socketLeft + MapMetrics.SocketWidth;
        double middle = top + (MapMetrics.BlockHeight(pins) / 2);

        for (int i = 0; i < pins; i++)
        {
            PinItem pin = row.Pins[i];
            double railX = MapMetrics.RailX(pin.Rail);
            double y = top + MapMetrics.PinCenter(i, pins);
            for (int other = pin.Rail + 1; other < row.RailStartsAbove.Length; other++)
            {
                double x = MapMetrics.RailX(other);
                Add("WireCrossing", Line(x - 4, y, x + 4, y));
            }

            string suffix = Suffix(pin.Protocol);
            Add($"Wire{suffix}", Line(railX, y, labelsLeft, y), thickness);
            Add($"Joint{suffix}", new EllipseGeometry { Center = new Point(railX, y), RadiusX = 5, RadiusY = 5 });

            // Wires enter the socket side by side, so it stays visible that several of them share it.
            double entry = middle + ((i - ((pins - 1) / 2.0)) * 10);
            Add($"Wire{suffix}", Curve(labelsRight, y, socketLeft, entry), thickness);
        }

        if (row.IsEmpty)
        {
            // A dash pattern can belong to only one shape, so unlike the rest of the look it can't live in the style.
            Add("WireEmpty", Line(socketRight + 6, middle, socketRight + MapMetrics.LinkWidth - 6, middle)).StrokeDashArray = [1, 4];
            return;
        }

        IReadOnlyList<UsbProtocol> links = row.LinkProtocols.Count > 0 ? row.LinkProtocols : [UsbProtocol.Unknown];
        for (int i = 0; i < links.Count; i++)
        {
            double y = middle + ((i - ((links.Count - 1) / 2.0)) * 6);
            Add($"Wire{Suffix(links[i])}", Line(socketRight, y, socketRight + MapMetrics.LinkWidth - 4, y), thickness);
        }
    }

    private Path Add(string style, Geometry data, double? thickness = null)
    {
        var path = new Path { Data = data, Style = (Style)Application.Current.Resources[style] };
        if (thickness is double value)
        {
            path.StrokeThickness = value;
        }

        Children.Add(path);
        return path;
    }

    private static string Suffix(UsbProtocol protocol) => protocol switch
    {
        UsbProtocol.Usb3 => "Usb3",
        UsbProtocol.Usb4 => "Usb4",
        _ => "Usb2",
    };

    private static LineGeometry Line(double x1, double y1, double x2, double y2)
        => new() { StartPoint = new Point(x1, y1), EndPoint = new Point(x2, y2) };

    private static PathGeometry Curve(double x1, double y1, double x2, double y2)
    {
        double bend = (x2 - x1) * 0.55;
        var figure = new PathFigure { StartPoint = new Point(x1, y1) };
        figure.Segments.Add(new BezierSegment
        {
            Point1 = new Point(x1 + bend, y1),
            Point2 = new Point(x2 - bend, y2),
            Point3 = new Point(x2, y2),
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }
}

/// <summary>Draws the branch lines to the left of a device that is plugged into a hub.</summary>
public sealed partial class TreeGuides : Canvas
{
    public static readonly DependencyProperty GuidesProperty = DependencyProperty.Register(
        nameof(Guides), typeof(object), typeof(TreeGuides), new PropertyMetadata(null, (d, _) => ((TreeGuides)d).Draw()));

    public TreeGuides()
    {
        IsHitTestVisible = false;
        SizeChanged += (_, _) => Draw();
    }

    /// <summary>One entry per level; see <see cref="DeviceRow.Guides"/>. Typed as object because XAML can't name generic lists.</summary>
    public object? Guides
    {
        get => GetValue(GuidesProperty);
        set => SetValue(GuidesProperty, value);
    }

    private void Draw()
    {
        Children.Clear();
        var guides = Guides as IReadOnlyList<bool> ?? [];
        Width = guides.Count * MapMetrics.GuideWidth;
        double middle = MapMetrics.DeviceHeight / 2;
        for (int level = 0; level < guides.Count; level++)
        {
            double x = (level * MapMetrics.GuideWidth) + 18;
            bool isOwnBranch = level == guides.Count - 1;
            if (isOwnBranch || guides[level])
            {
                Add(x, 0, x, guides[level] ? MapMetrics.DeviceHeight : middle);
            }

            if (isOwnBranch)
            {
                Add(x, middle, x + MapMetrics.GuideWidth - 18, middle);
            }
        }
    }

    private void Add(double x1, double y1, double x2, double y2) => Children.Add(new Path
    {
        Data = new LineGeometry { StartPoint = new Point(x1, y1), EndPoint = new Point(x2, y2) },
        Style = (Style)Application.Current.Resources["WireTree"],
    });
}
