using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Tidewrench.Core;

namespace Tidewrench.Ui
{
    /// <summary>Живой график нагрузки процессора и памяти (0–100 %), данные берёт из LiveMonitor.</summary>
    public sealed class LiveChart : FrameworkElement
    {
        const double PadTop = 10, PadBottom = 10, PadRight = 6;
        double[] _cpu = new double[0], _ram = new double[0];
        double? _mouseX;

        /// <summary>Сколько секунд показывать: 60, 300 или 600.</summary>
        public int Seconds { get { return _seconds; } set { _seconds = value; Refresh(); } }
        int _seconds = 600;

        int Points { get { return Math.Max(2, _seconds * 1000 / LiveMonitor.StepMs); } }

        public LiveChart()
        {
            Action redraw = () => InvalidateVisual();
            Loaded += (s, e) => App.ThemeChanged += redraw;        // подписка только пока график на экране — иначе при смене языка копились бы старые
            Unloaded += (s, e) => App.ThemeChanged -= redraw;
            Cursor = Cursors.Cross;
        }

        public void Refresh()
        {
            LiveMonitor.Instance.Snapshot(Points, out _cpu, out _ram);
            InvalidateVisual();
        }

        static Color ColorOf(string key)
        {
            var b = App.Brush(key) as SolidColorBrush;
            return b != null ? b.Color : Colors.Gray;
        }

        double Y(double v, double h) { return PadTop + (h - PadTop - PadBottom) * (1 - v / 100.0); }

        /// <summary>Точки ряда справа налево: самый свежий замер — у правого края.</summary>
        Point[] ToPoints(double[] data, double w, double h)
        {
            int n = Points, L = data.Length;
            var pts = new Point[L];
            double usable = w - PadRight, step = usable / (n - 1);
            for (int i = 0; i < L; i++) pts[i] = new Point(usable - (L - 1 - i) * step, Y(data[i], h));
            return pts;
        }

        static StreamGeometry Line(Point[] p)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(p[0], false, false);
                if (p.Length == 2) c.LineTo(p[1], true, true);
                for (int i = 1; i < p.Length - 1; i++)
                {
                    var mid = new Point((p[i].X + p[i + 1].X) / 2, (p[i].Y + p[i + 1].Y) / 2);
                    c.QuadraticBezierTo(p[i], mid, true, true);
                }
                if (p.Length > 2) c.LineTo(p[p.Length - 1], true, true);
            }
            g.Freeze();
            return g;
        }

        static StreamGeometry Area(Point[] p, double h)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(p[0].X, h), true, true);
                c.LineTo(p[0], false, false);
                for (int i = 1; i < p.Length - 1; i++)
                {
                    var mid = new Point((p[i].X + p[i + 1].X) / 2, (p[i].Y + p[i + 1].Y) / 2);
                    c.QuadraticBezierTo(p[i], mid, false, false);
                }
                if (p.Length > 1) c.LineTo(p[p.Length - 1], false, false);
                c.LineTo(new Point(p[p.Length - 1].X, h), false, false);
            }
            g.Freeze();
            return g;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 20 || h < 40) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // чтобы ловить мышь
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var face = new Typeface("Segoe UI");
            var gridPen = new Pen(App.Brush("GridBrush"), 1); gridPen.Freeze();
            var muted = App.Brush("MutedBrush");
            for (int g = 0; g <= 4; g++)
            {
                double y = Math.Round(PadTop + (h - PadTop - PadBottom) * g / 4.0) + 0.5;
                dc.DrawLine(gridPen, new Point(0, y), new Point(w, y));
                var ft = new FormattedText((100 - g * 25) + "%", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 11.5, muted, dpi);
                dc.DrawText(ft, new Point(4, y - 16));
            }

            Color cpuC = ColorOf("CpuBrush"), ramC = ColorOf("RamBrush");
            Series(dc, _ram, ramC, 0.22, w, h);
            Series(dc, _cpu, cpuC, 0.35, w, h);

            if (_mouseX.HasValue) DrawHover(dc, _mouseX.Value, w, h, face, dpi, cpuC, ramC);
        }

        void Series(DrawingContext dc, double[] data, Color c, double topAlpha, double w, double h)
        {
            if (data.Length == 0) return;
            var pts = ToPoints(data, w, h);
            var br = new SolidColorBrush(c); br.Freeze();
            if (pts.Length >= 2)
            {
                var fill = new LinearGradientBrush(Color.FromArgb((byte)(topAlpha * 255), c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
                fill.Freeze();
                dc.DrawGeometry(fill, null, Area(pts, h));
                var pen = new Pen(br, 2.2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                pen.Freeze();
                dc.DrawGeometry(null, pen, Line(pts));
            }
            dc.DrawEllipse(br, null, pts[pts.Length - 1], 4.5, 4.5);
        }

        void DrawHover(DrawingContext dc, double x, double w, double h, Typeface face, double dpi, Color cpuC, Color ramC)
        {
            int n = Points, L = _cpu.Length;
            if (L == 0) return;
            double usable = w - PadRight, step = usable / (n - 1);
            int fromRight = (int)Math.Round((usable - Math.Min(x, usable)) / step);   // 0 = самый свежий
            int idx = L - 1 - fromRight;
            if (idx < 0) return;
            double px = usable - fromRight * step;
            var linePen = new Pen(App.Brush("MutedBrush"), 1); linePen.Freeze();
            dc.DrawLine(linePen, new Point(Math.Round(px) + 0.5, 0), new Point(Math.Round(px) + 0.5, h));

            var fg = App.Brush("BgBrush");
            string a = Loc.L("ov.cpu") + " " + Math.Round(_cpu[idx]) + "%", b = Loc.L("ov.mem") + " " + Math.Round(_ram[idx]) + "%";
            var fa = new FormattedText(a, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 12, fg, dpi);
            var fb = new FormattedText(b, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 12, fg, dpi);
            double tw = 10 + 12 + fa.Width + 16 + 12 + fb.Width + 10, th = Math.Max(fa.Height, fb.Height) + 12;
            double left = Math.Max(4, Math.Min(px + 12, w - tw - 4));
            dc.DrawRoundedRectangle(App.Brush("TextBrush"), null, new Rect(left, 6, tw, th), 6, 6);
            double cx = left + 10, cy = 6 + th / 2;
            dc.DrawEllipse(new SolidColorBrush(cpuC), null, new Point(cx + 3.5, cy), 3.5, 3.5);
            dc.DrawText(fa, new Point(cx + 12, cy - fa.Height / 2));
            cx += 12 + fa.Width + 16;
            dc.DrawEllipse(new SolidColorBrush(ramC), null, new Point(cx + 3.5, cy), 3.5, 3.5);
            dc.DrawText(fb, new Point(cx + 12, cy - fb.Height / 2));
        }

        protected override void OnMouseMove(MouseEventArgs e) { _mouseX = e.GetPosition(this).X; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { _mouseX = null; InvalidateVisual(); }
        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo) { base.OnRenderSizeChanged(sizeInfo); InvalidateVisual(); }
    }
}
