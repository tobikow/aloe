using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AirPlayServer;

// The EQ curve with a draggable point per band, in the spirit of FL Studio's
// Parametric EQ 2: drag a point to move its frequency and gain, use the mouse
// wheel over it to change its width (Q), double-click to reset its gain.
public sealed class EqGraph : FrameworkElement
{
    public const double MinDb = -18;
    public const double MaxDb = 18;
    private const double PointRadius = 9;
    private const double LeftPad = 34;
    private const double BottomPad = 18;

    public static readonly Color[] BandColors =
    [
        Color.FromRgb(0xFF, 0x5A, 0x5A),
        Color.FromRgb(0xFF, 0xA3, 0x4D),
        Color.FromRgb(0xF2, 0xD7, 0x3C),
        Color.FromRgb(0x6F, 0xE3, 0x6F),
        Color.FromRgb(0x4D, 0xD6, 0xFF),
        Color.FromRgb(0x7A, 0x8C, 0xFF),
        Color.FromRgb(0xD4, 0x6F, 0xFF),
    ];

    private static readonly Brush BackgroundBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x17, 0x2C, 0x22)));
    private static readonly Pen GridPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x27, 0x42, 0x35)), 1));
    private static readonly Pen ZeroPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x43, 0x66, 0x55)), 1));
    private static readonly Pen CurvePen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xF1, 0xF7, 0xE6)), 2));
    private static readonly Brush LabelBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x8A, 0xA2, 0x91)));
    private static readonly Typeface LabelFace = new("Segoe UI");

    private IReadOnlyList<EqBand> bands = Array.Empty<EqBand>();
    private int selected = -1;
    private int dragging = -1;
    private bool enabled = true;

    // Raised while a point is dragged or its Q changes, with the band's index.
    internal event Action<int>? BandChanged;
    internal event Action<int>? SelectionChanged;

    public EqGraph()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = Cursors.Arrow;
    }

    public int Selected
    {
        get => selected;
        set
        {
            if (selected != value)
            {
                selected = value;
                InvalidateVisual();
            }
        }
    }

    public bool EqEnabled
    {
        get => enabled;
        set
        {
            enabled = value;
            InvalidateVisual();
        }
    }

    internal void SetBands(IReadOnlyList<EqBand> value)
    {
        bands = value;
        InvalidateVisual();
    }

    public void Refresh() => InvalidateVisual();

    private Rect Plot => new(LeftPad, 6, Math.Max(1, ActualWidth - LeftPad - 8), Math.Max(1, ActualHeight - BottomPad - 12));

    private double XFromFreq(double freq)
    {
        Rect p = Plot;
        double t = Math.Log(freq / EqBand.MinFreq) / Math.Log(EqBand.MaxFreq / EqBand.MinFreq);
        return p.Left + t * p.Width;
    }

    private double FreqFromX(double x)
    {
        Rect p = Plot;
        double t = Math.Clamp((x - p.Left) / p.Width, 0, 1);
        return EqBand.MinFreq * Math.Pow(EqBand.MaxFreq / EqBand.MinFreq, t);
    }

    private double YFromDb(double db)
    {
        Rect p = Plot;
        double t = (MaxDb - Math.Clamp(db, MinDb - 6, MaxDb + 6)) / (MaxDb - MinDb);
        return p.Top + t * p.Height;
    }

    private double DbFromY(double y)
    {
        Rect p = Plot;
        double t = Math.Clamp((y - p.Top) / p.Height, 0, 1);
        return MaxDb - t * (MaxDb - MinDb);
    }

    private Point PointFor(EqBand band) =>
        new(XFromFreq(band.Freq), YFromDb(band.HasGain ? band.GainDb : 0));

    protected override void OnRender(DrawingContext dc)
    {
        Rect bounds = new(0, 0, ActualWidth, ActualHeight);
        dc.DrawRoundedRectangle(BackgroundBrush, null, bounds, 6, 6);
        Rect p = Plot;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach (double f in new double[] { 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000 })
        {
            double x = XFromFreq(f);
            dc.DrawLine(GridPen, new Point(x, p.Top), new Point(x, p.Bottom));
            string label = f >= 1000 ? $"{f / 1000:0}k" : $"{f:0}";
            FormattedText text = Label(label, dpi);
            dc.DrawText(text, new Point(Math.Min(x - text.Width / 2, p.Right - text.Width), p.Bottom + 3));
        }
        for (int db = -18; db <= 18; db += 6)
        {
            double y = YFromDb(db);
            dc.DrawLine(db == 0 ? ZeroPen : GridPen, new Point(p.Left, y), new Point(p.Right, y));
            FormattedText text = Label(db > 0 ? $"+{db}" : $"{db}", dpi);
            dc.DrawText(text, new Point(LeftPad - text.Width - 6, y - text.Height / 2));
        }

        int steps = Math.Max(64, (int)p.Width);
        double zeroY = YFromDb(0);

        // Each band's own shape, faintly, like the coloured fills in Parametric EQ 2.
        for (int i = 0; i < bands.Count; i++)
        {
            EqBand band = bands[i];
            if (band.Type == EqBandType.Off || !enabled)
            {
                continue;
            }
            StreamGeometry fill = new();
            using (StreamGeometryContext g = fill.Open())
            {
                g.BeginFigure(new Point(p.Left, zeroY), true, true);
                for (int s = 0; s <= steps; s++)
                {
                    double x = p.Left + p.Width * s / steps;
                    double db = AudioEffects.BandResponseDb(band, FreqFromX(x));
                    g.LineTo(new Point(x, YFromDb(db)), false, false);
                }
                g.LineTo(new Point(p.Right, zeroY), false, false);
            }
            fill.Freeze();
            Color c = BandColors[i % BandColors.Length];
            byte alpha = (byte)(i == selected ? 70 : 34);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), null, fill);
        }

        StreamGeometry curve = new();
        using (StreamGeometryContext g = curve.Open())
        {
            for (int s = 0; s <= steps; s++)
            {
                double x = p.Left + p.Width * s / steps;
                double db = enabled ? AudioEffects.ResponseDb(bands, FreqFromX(x)) : 0;
                Point point = new(x, YFromDb(db));
                if (s == 0)
                {
                    g.BeginFigure(point, false, false);
                }
                else
                {
                    g.LineTo(point, true, true);
                }
            }
        }
        curve.Freeze();
        dc.PushOpacity(enabled ? 1 : 0.35);
        dc.DrawGeometry(null, CurvePen, curve);

        for (int i = 0; i < bands.Count; i++)
        {
            EqBand band = bands[i];
            Color c = BandColors[i % BandColors.Length];
            Point center = PointFor(band);
            bool off = band.Type == EqBandType.Off;
            Brush fill = new SolidColorBrush(off ? Color.FromArgb(90, c.R, c.G, c.B) : c);
            Pen ring = new(i == selected ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x10, 0x20, 0x1A)),
                i == selected ? 2 : 1.5);
            dc.DrawEllipse(fill, ring, center, PointRadius, PointRadius);
            FormattedText number = Label($"{i + 1}", dpi, Brushes.Black, 11, FontWeights.Bold);
            dc.DrawText(number, new Point(center.X - number.Width / 2, center.Y - number.Height / 2));
        }
        dc.Pop();
    }

    private static FormattedText Label(string text, double dpi, Brush? brush = null, double size = 10,
        FontWeight? weight = null)
    {
        Typeface face = weight is FontWeight w ? new Typeface(LabelFace.FontFamily, FontStyles.Normal, w, FontStretches.Normal)
            : LabelFace;
        return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size,
            brush ?? LabelBrush, dpi);
    }

    private int HitTest(Point position)
    {
        int found = -1;
        double best = PointRadius + 4;
        for (int i = 0; i < bands.Count; i++)
        {
            double distance = (PointFor(bands[i]) - position).Length;
            if (distance <= best)
            {
                best = distance;
                found = i;
            }
        }
        return found;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        int hit = HitTest(e.GetPosition(this));
        if (hit < 0)
        {
            return;
        }
        Selected = hit;
        SelectionChanged?.Invoke(hit);
        if (e.ClickCount == 2)
        {
            bands[hit].GainDb = 0;
            BandChanged?.Invoke(hit);
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        dragging = hit;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point position = e.GetPosition(this);
        if (dragging < 0)
        {
            Cursor = HitTest(position) >= 0 ? Cursors.Hand : Cursors.Arrow;
            return;
        }
        EqBand band = bands[dragging];
        band.Freq = (float)Math.Round(FreqFromX(position.X), band.Freq < 100 ? 1 : 0);
        if (band.HasGain)
        {
            band.GainDb = (float)Math.Round(DbFromY(position.Y) * 10) / 10;
        }
        band.Clamp();
        BandChanged?.Invoke(dragging);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (dragging >= 0)
        {
            dragging = -1;
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        dragging = -1;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        int hit = HitTest(e.GetPosition(this));
        int index = hit >= 0 ? hit : selected;
        if (index < 0 || index >= bands.Count)
        {
            return;
        }
        EqBand band = bands[index];
        double factor = e.Delta > 0 ? 1.12 : 1 / 1.12;
        band.Q = (float)Math.Round(band.Q * factor, 2);
        band.Clamp();
        Selected = index;
        SelectionChanged?.Invoke(index);
        BandChanged?.Invoke(index);
        InvalidateVisual();
        e.Handled = true;
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
