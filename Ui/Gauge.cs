using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Tidewrench.Core;

namespace Tidewrench.Ui
{
    /// <summary>
    /// Круглый прибор со стрелкой: дуга 240°, цветные зоны «норма / тепло / опасно», деления, плавная стрелка.
    /// Цвета берутся из темы через DynamicResource (см. GaugeCard).
    /// </summary>
    public sealed class Gauge : FrameworkElement
    {
        const double StartDeg = 150, SweepDeg = 240;

        static FrameworkPropertyMetadata R(object def) { return new FrameworkPropertyMetadata(def, FrameworkPropertyMetadataOptions.AffectsRender); }

        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(Gauge), new FrameworkPropertyMetadata(0.0, OnValue));
        public static readonly DependencyProperty HasValueProperty = DependencyProperty.Register("HasValue", typeof(bool), typeof(Gauge), new FrameworkPropertyMetadata(false, OnValue));
        public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register("Minimum", typeof(double), typeof(Gauge), R(0.0));
        public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register("Maximum", typeof(double), typeof(Gauge), R(100.0));
        public static readonly DependencyProperty WarnAtProperty = DependencyProperty.Register("WarnAt", typeof(double), typeof(Gauge), R(double.NaN));
        public static readonly DependencyProperty BadAtProperty = DependencyProperty.Register("BadAt", typeof(double), typeof(Gauge), R(double.NaN));
        public static readonly DependencyProperty FormatProperty = DependencyProperty.Register("Format", typeof(string), typeof(Gauge), R("0"));
        public static readonly DependencyProperty UnitProperty = DependencyProperty.Register("Unit", typeof(string), typeof(Gauge), R(""));
        public static readonly DependencyProperty NoDataTextProperty = DependencyProperty.Register("NoDataText", typeof(string), typeof(Gauge), R(""));
        public static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(Gauge), R(0.0));
        public static readonly DependencyProperty TrackProperty = DependencyProperty.Register("Track", typeof(Brush), typeof(Gauge), R(Brushes.LightGray));
        public static readonly DependencyProperty OkBrushProperty = DependencyProperty.Register("OkBrush", typeof(Brush), typeof(Gauge), R(Brushes.Green));
        public static readonly DependencyProperty WarnBrushProperty = DependencyProperty.Register("WarnBrush", typeof(Brush), typeof(Gauge), R(Brushes.Orange));
        public static readonly DependencyProperty BadBrushProperty = DependencyProperty.Register("BadBrush", typeof(Brush), typeof(Gauge), R(Brushes.Red));
        public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register("AccentBrush", typeof(Brush), typeof(Gauge), R(Brushes.DodgerBlue));
        public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register("TextBrush", typeof(Brush), typeof(Gauge), R(Brushes.Black));
        public static readonly DependencyProperty MutedBrushProperty = DependencyProperty.Register("MutedBrush", typeof(Brush), typeof(Gauge), R(Brushes.Gray));

        public double Value { get { return (double)GetValue(ValueProperty); } set { SetValue(ValueProperty, value); } }
        public bool HasValue { get { return (bool)GetValue(HasValueProperty); } set { SetValue(HasValueProperty, value); } }
        public double Minimum { get { return (double)GetValue(MinimumProperty); } set { SetValue(MinimumProperty, value); } }
        public double Maximum { get { return (double)GetValue(MaximumProperty); } set { SetValue(MaximumProperty, value); } }
        public double WarnAt { get { return (double)GetValue(WarnAtProperty); } set { SetValue(WarnAtProperty, value); } }
        public double BadAt { get { return (double)GetValue(BadAtProperty); } set { SetValue(BadAtProperty, value); } }
        public string Format { get { return (string)GetValue(FormatProperty); } set { SetValue(FormatProperty, value); } }
        public string Unit { get { return (string)GetValue(UnitProperty); } set { SetValue(UnitProperty, value); } }
        public string NoDataText { get { return (string)GetValue(NoDataTextProperty); } set { SetValue(NoDataTextProperty, value); } }
        double Shown { get { return (double)GetValue(ShownProperty); } }
        public Brush Track { get { return (Brush)GetValue(TrackProperty); } set { SetValue(TrackProperty, value); } }
        public Brush OkBrush { get { return (Brush)GetValue(OkBrushProperty); } set { SetValue(OkBrushProperty, value); } }
        public Brush WarnBrush { get { return (Brush)GetValue(WarnBrushProperty); } set { SetValue(WarnBrushProperty, value); } }
        public Brush BadBrush { get { return (Brush)GetValue(BadBrushProperty); } set { SetValue(BadBrushProperty, value); } }
        public Brush AccentBrush { get { return (Brush)GetValue(AccentBrushProperty); } set { SetValue(AccentBrushProperty, value); } }
        public Brush TextBrush { get { return (Brush)GetValue(TextBrushProperty); } set { SetValue(TextBrushProperty, value); } }
        public Brush MutedBrush { get { return (Brush)GetValue(MutedBrushProperty); } set { SetValue(MutedBrushProperty, value); } }

        static void OnValue(DependencyObject d, DependencyPropertyChangedEventArgs e) { ((Gauge)d).Animate(); }

        void Animate()
        {
            double target = HasValue ? Value : Minimum;
            var a = new DoubleAnimation(target, TimeSpan.FromMilliseconds(650)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            BeginAnimation(ShownProperty, a);
        }

        /// <summary>Цвет по текущему значению: норма / тепло / опасно (без порогов — акцентный).</summary>
        Brush LevelBrush(double v)
        {
            if (!double.IsNaN(BadAt) && v >= BadAt) return BadBrush;
            if (!double.IsNaN(WarnAt) && v >= WarnAt) return WarnBrush;
            return double.IsNaN(WarnAt) && double.IsNaN(BadAt) ? AccentBrush : OkBrush;
        }

        double Frac(double v) { double span = Maximum - Minimum; return span <= 0 ? 0 : Math.Max(0, Math.Min(1, (v - Minimum) / span)); }
        static Point Pt(Point c, double r, double deg) { double a = deg * Math.PI / 180; return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)); }

        static Geometry Arc(Point c, double r, double d0, double d1)
        {
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(Pt(c, r, d0), false, false);
                x.ArcTo(Pt(c, r, d1), new Size(r, r), 0, Math.Abs(d1 - d0) > 180, SweepDirection.Clockwise, true, false);
            }
            g.Freeze(); return g;
        }

        FormattedText Txt(string s, double size, Brush b, bool bold, bool mono)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(mono ? new FontFamily("Cascadia Mono, Consolas") : new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
                size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 40 || h < 40) return;
            double r = Math.Min(w / 2 - 6, (h - 22) / 1.68);
            if (r < 20) return;
            var c = new Point(w / 2, 5 + r);
            double shown = Shown;

            // зоны (тонкая внешняя полоса)
            double warn = double.IsNaN(WarnAt) ? Maximum : WarnAt, bad = double.IsNaN(BadAt) ? Maximum : BadAt;
            if (!double.IsNaN(WarnAt) || !double.IsNaN(BadAt))
            {
                double aw = StartDeg + SweepDeg * Frac(warn), ab = StartDeg + SweepDeg * Frac(bad), ae = StartDeg + SweepDeg;
                dc.PushOpacity(HasValue ? 0.75 : 0.3);
                if (aw > StartDeg) dc.DrawGeometry(null, new Pen(OkBrush, 3), Arc(c, r, StartDeg, aw));
                if (ab > aw) dc.DrawGeometry(null, new Pen(WarnBrush, 3), Arc(c, r, aw, ab));
                if (ae > ab) dc.DrawGeometry(null, new Pen(BadBrush, 3), Arc(c, r, ab, ae));
                dc.Pop();
            }

            // дорожка и заполнение
            double tr = r - 10;
            dc.DrawGeometry(null, new Pen(Track, 9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, tr, StartDeg, StartDeg + SweepDeg));
            if (HasValue)
            {
                double f = Frac(shown);
                if (f > 0.004)
                    dc.DrawGeometry(null, new Pen(LevelBrush(shown), 9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, tr, StartDeg, StartDeg + SweepDeg * f));
            }

            // деления
            var tickPen = new Pen(MutedBrush, 1.2);
            dc.PushOpacity(0.55);
            for (int i = 0; i <= 20; i++)
            {
                double deg = StartDeg + SweepDeg * i / 20.0;
                bool major = i % 5 == 0;
                dc.DrawLine(major ? new Pen(MutedBrush, 1.8) : tickPen, Pt(c, tr - 9, deg), Pt(c, tr - (major ? 17 : 13), deg));
            }
            dc.Pop();

            // стрелка
            double needleDeg = StartDeg + SweepDeg * Frac(HasValue ? shown : Minimum);
            double len = tr - 12;
            Brush nb = HasValue ? TextBrush : MutedBrush;
            dc.PushOpacity(HasValue ? 1 : 0.35);
            dc.DrawLine(new Pen(nb, 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Triangle }, Pt(c, -6, needleDeg), Pt(c, len, needleDeg));
            dc.DrawEllipse(nb, null, c, 5.5, 5.5);
            dc.DrawEllipse(Track, null, c, 2, 2);
            dc.Pop();

            // крайние подписи (минимум и максимум шкалы)
            var fmtEnd = Format == "0.0" || Format == "0.#" ? "0" : "0";
            var tmin = Txt(Minimum.ToString(fmtEnd, CultureInfo.InvariantCulture), 10, MutedBrush, false, false);
            var tmax = Txt(Maximum.ToString(fmtEnd, CultureInfo.InvariantCulture), 10, MutedBrush, false, false);
            var e0 = Pt(c, tr, StartDeg); var e1 = Pt(c, tr, StartDeg + SweepDeg);
            dc.DrawText(tmin, new Point(e0.X - tmin.Width / 2, e0.Y + 7));
            dc.DrawText(tmax, new Point(e1.X - tmax.Width / 2, e1.Y + 7));

            // значение под осью
            string vs = HasValue ? Value.ToString(Format, Loc.Culture) : "—";
            double fs = Math.Max(15, r * 0.34);
            var tv = Txt(vs, fs, HasValue ? TextBrush : MutedBrush, true, true);
            double ty = c.Y + r * 0.24;
            dc.DrawText(tv, new Point(c.X - tv.Width / 2, ty));
            string unit = HasValue ? Unit : NoDataText;
            if (!string.IsNullOrEmpty(unit))
            {
                var tu = Txt(unit, HasValue ? 11.5 : 11, MutedBrush, false, false);
                tu.MaxTextWidth = Math.Max(10, w - 16); tu.TextAlignment = TextAlignment.Center; tu.MaxLineCount = 1; tu.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(tu, new Point(c.X - tu.MaxTextWidth / 2, ty + tv.Height - 1));
            }
        }
    }

    /// <summary>Карточка с прибором: заголовок, шкала со стрелкой, подпись. Всё строится в коде, цвета — из темы.</summary>
    public sealed class GaugeCard : Border
    {
        public Gauge G { get; private set; }
        readonly TextBlock _sub;
        readonly Border _dot;

        public GaugeCard(string titleKey, double min, double max, double warn, double bad, string format, string unit)
        {
            SetResourceReference(StyleProperty, "FlatCard");
            Padding = new Thickness(14, 12, 14, 10);
            Margin = new Thickness(0, 0, 10, 10);
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new Grid();
            var title = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            title.SetResourceReference(TextBlock.TextProperty, titleKey);
            title.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            _dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden };
            head.Children.Add(title); head.Children.Add(_dot);
            grid.Children.Add(head);

            G = new Gauge { Height = 138, Minimum = min, Maximum = max, WarnAt = warn, BadAt = bad, Format = format, Unit = unit, Margin = new Thickness(0, 4, 0, 0) };
            G.SetResourceReference(Gauge.TrackProperty, "TrackBrush");
            G.SetResourceReference(Gauge.OkBrushProperty, "OkBrush");
            G.SetResourceReference(Gauge.WarnBrushProperty, "WarnBrush");
            G.SetResourceReference(Gauge.BadBrushProperty, "BadBrush");
            G.SetResourceReference(Gauge.AccentBrushProperty, "CpuBrush");
            G.SetResourceReference(Gauge.TextBrushProperty, "TextBrush");
            G.SetResourceReference(Gauge.MutedBrushProperty, "MutedBrush");
            G.SetResourceReference(Gauge.NoDataTextProperty, "hw.nodata");
            Grid.SetRow(G, 1); grid.Children.Add(G);

            _sub = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), MaxWidth = 220 };
            _sub.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
            Grid.SetRow(_sub, 2); grid.Children.Add(_sub);
            Child = grid;
        }

        /// <summary>Показать значение (null — датчика нет) и подпись под прибором.</summary>
        public void Set(double? v, string sub)
        {
            if (v.HasValue) { G.Value = v.Value; G.HasValue = true; } else G.HasValue = false;
            _sub.Text = sub ?? "";
            ToolTip = string.IsNullOrEmpty(sub) ? null : sub;
            // точка-индикатор в углу: цвет по зоне
            if (v.HasValue && (!double.IsNaN(G.WarnAt) || !double.IsNaN(G.BadAt)))
            {
                string k = !double.IsNaN(G.BadAt) && v.Value >= G.BadAt ? "BadBrush" : !double.IsNaN(G.WarnAt) && v.Value >= G.WarnAt ? "WarnBrush" : "OkBrush";
                _dot.SetResourceReference(BackgroundProperty, k); _dot.Visibility = Visibility.Visible;
            }
            else _dot.Visibility = Visibility.Hidden;
        }
    }

    /// <summary>Столбики загрузки по потокам процессора — как ползунки микшера.</summary>
    public sealed class ThreadBars : FrameworkElement
    {
        double[] _v = new double[0];
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(ThreadBars), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty TrackProperty = DependencyProperty.Register("Track", typeof(Brush), typeof(ThreadBars), new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Fill { get { return (Brush)GetValue(FillProperty); } set { SetValue(FillProperty, value); } }
        public Brush Track { get { return (Brush)GetValue(TrackProperty); } set { SetValue(TrackProperty, value); } }

        public void Set(double[] v) { _v = v ?? new double[0]; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            int n = _v.Length; double w = ActualWidth, h = ActualHeight;
            if (n == 0 || w < 20 || h < 10) return;
            double gap = 5, bw = Math.Max(4, Math.Min(40, (w - gap * (n - 1)) / n));
            double total = bw * n + gap * (n - 1), x0 = 0;
            for (int i = 0; i < n; i++)
            {
                double x = x0 + i * (bw + gap);
                dc.DrawRoundedRectangle(Track, null, new Rect(x, 0, bw, h), 3, 3);
                double fh = Math.Max(3, h * Math.Max(0, Math.Min(100, _v[i])) / 100.0);
                dc.DrawRoundedRectangle(Fill, null, new Rect(x, h - fh, bw, fh), 3, 3);
            }
        }
    }
}
