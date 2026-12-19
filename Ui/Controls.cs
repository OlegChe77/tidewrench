using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Tidewrench.Core;

namespace Tidewrench.Ui
{
    /// <summary>Кольцо-индикатор 0..100.</summary>
    public sealed class Ring : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(Ring),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register("Stroke", typeof(Brush), typeof(Ring),
            new FrameworkPropertyMetadata(Brushes.Green, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty TrackProperty = DependencyProperty.Register("Track", typeof(Brush), typeof(Ring),
            new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register("Thickness", typeof(double), typeof(Ring),
            new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public double Value { get { return (double)GetValue(ValueProperty); } set { SetValue(ValueProperty, value); } }
        public Brush Stroke { get { return (Brush)GetValue(StrokeProperty); } set { SetValue(StrokeProperty, value); } }
        public Brush Track { get { return (Brush)GetValue(TrackProperty); } set { SetValue(TrackProperty, value); } }
        public double Thickness { get { return (double)GetValue(ThicknessProperty); } set { SetValue(ThicknessProperty, value); } }

        protected override void OnRender(DrawingContext dc)
        {
            double size = Math.Min(ActualWidth, ActualHeight);
            if (size <= 0) return;
            double t = Thickness, r = (size - t) / 2;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            var trackPen = new Pen(Track, t);
            dc.DrawEllipse(null, trackPen, c, r, r);
            double v = Math.Max(0, Math.Min(100, Value));
            if (v <= 0) return;
            var pen = new Pen(Stroke, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (v >= 99.95) { dc.DrawEllipse(null, pen, c, r, r); return; }
            double a0 = -Math.PI / 2, a1 = a0 + 2 * Math.PI * v / 100.0;
            var p0 = new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0));
            var p1 = new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1));
            var fig = new PathFigure { StartPoint = p0 };
            fig.Segments.Add(new ArcSegment(p1, new Size(r, r), 0, v > 50, SweepDirection.Clockwise, true));
            var g = new PathGeometry(); g.Figures.Add(fig);
            dc.DrawGeometry(null, pen, g);
        }
    }

    /// <summary>Карта диска: плитки, площадь пропорциональна размеру.</summary>
    public sealed class TreemapView : FrameworkElement
    {
        static readonly Color[] FolderColors = {
            Color.FromRgb(0x3B,0x82,0xF6), Color.FromRgb(0x63,0x66,0xF1), Color.FromRgb(0x06,0xA3,0xC4), Color.FromRgb(0x8B,0x5C,0xF6),
            Color.FromRgb(0x0E,0x9F,0x8E), Color.FromRgb(0x25,0x63,0xEB), Color.FromRgb(0x7C,0x3A,0xED), Color.FromRgb(0x08,0x91,0xB2) };

        public static Color KindColor(string ext)
        {
            switch (ext)
            {
                case ".mp4": case ".mkv": case ".avi": case ".mov": case ".wmv": case ".webm": case ".flv": case ".m4v": case ".ts": return Color.FromRgb(0xEA, 0x58, 0x0C);
                case ".jpg": case ".jpeg": case ".png": case ".bmp": case ".gif": case ".heic": case ".raw": case ".cr2": case ".nef": case ".psd": case ".webp": return Color.FromRgb(0xDB, 0x27, 0x77);
                case ".zip": case ".rar": case ".7z": case ".iso": case ".img": case ".gz": case ".tar": case ".vhd": case ".vhdx": case ".wim": case ".esd": return Color.FromRgb(0xC2, 0x8A, 0x04);
                case ".mp3": case ".flac": case ".wav": case ".aac": case ".ogg": case ".m4a": return Color.FromRgb(0x9B, 0x4D, 0xE0);
                case ".pdf": case ".doc": case ".docx": case ".xls": case ".xlsx": case ".ppt": case ".pptx": case ".txt": return Color.FromRgb(0x16, 0xA3, 0x4A);
                case ".exe": case ".dll": case ".sys": case ".msi": case ".pak": case ".dat": case ".bin": return Color.FromRgb(0x4B, 0x5E, 0x7A);
                default: return Color.FromRgb(0x78, 0x86, 0x9C);
            }
        }

        public static string KindName(string ext) { return Loc.L("kind." + KindKey(ext)); }

        /// <summary>Вид файла без привязки к языку: video | photo | arc | music | docs | apps | other.</summary>
        public static string KindKey(string ext)
        {
            switch (ext)
            {
                case ".mp4": case ".mkv": case ".avi": case ".mov": case ".wmv": case ".webm": case ".flv": case ".m4v": case ".ts": return "video";
                case ".jpg": case ".jpeg": case ".png": case ".bmp": case ".gif": case ".heic": case ".raw": case ".cr2": case ".nef": case ".psd": case ".webp": return "photo";
                case ".zip": case ".rar": case ".7z": case ".iso": case ".img": case ".gz": case ".tar": case ".vhd": case ".vhdx": case ".wim": case ".esd": return "arc";
                case ".mp3": case ".flac": case ".wav": case ".aac": case ".ogg": case ".m4a": return "music";
                case ".pdf": case ".doc": case ".docx": case ".xls": case ".xlsx": case ".ppt": case ".pptx": case ".txt": return "docs";
                case ".exe": case ".dll": case ".sys": case ".msi": case ".pak": case ".dat": case ".bin": return "apps";
                default: return "other";
            }
        }

        List<TreemapItem> _items = new List<TreemapItem>();
        TreemapItem _hover;
        Node _node;

        public event Action<Node> NodeActivated;   // двойной клик / клик по папке
        public event Action<Node> NodeHovered;
        public event Action<Node> NodeSelected;

        public Node Selected { get; private set; }

        public void SetNode(Node n)
        {
            _node = n; _hover = null; Selected = null;
            Rebuild();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo) { base.OnRenderSizeChanged(sizeInfo); Rebuild(); }

        void Rebuild()
        {
            _items = new List<TreemapItem>();
            if (_node != null && _node.Children != null && ActualWidth > 4 && ActualHeight > 4)
            {
                foreach (var c in _node.Children) if (c.Size > 0) _items.Add(new TreemapItem { Node = c, Value = c.Size });
                Treemap.Layout(_items, new Rect(0, 0, ActualWidth, ActualHeight));
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var bg = App.Brush("CardBrush");
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var faceN = new Typeface("Segoe UI");
            int fi = 0;
            foreach (var it in _items)
            {
                var n = it.Node; var r = it.Rect;
                bool folder = n.IsDir;
                Color col = folder ? FolderColors[(fi++) % FolderColors.Length] : n.IsOther ? Color.FromRgb(0x94, 0xA3, 0xB8) : KindColor(n.Ext);
                if (r.Width < 2 || r.Height < 2) continue;
                var rr = new Rect(r.X + 1, r.Y + 1, Math.Max(0, r.Width - 2), Math.Max(0, r.Height - 2));
                if (rr.Width < 1 || rr.Height < 1) continue;
                bool hot = _hover == it, sel = Selected == n;
                var fill = new LinearGradientBrush(Lighten(col, hot ? 0.22 : 0.08), Darken(col, 0.06), 90);
                fill.Freeze();
                var pen = sel ? new Pen(new SolidColorBrush(Colors.White), 2.5) : hot ? new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 1.5) : null;
                dc.DrawRoundedRectangle(fill, pen, rr, 5, 5);
                if (rr.Width > 64 && rr.Height > 34)
                {
                    var ft = new FormattedText(n.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 12.5, Brushes.White, dpi)
                    { MaxTextWidth = rr.Width - 12, MaxTextHeight = 18, Trimming = TextTrimming.CharacterEllipsis };
                    dc.DrawText(ft, new Point(rr.X + 7, rr.Y + 5));
                    if (rr.Height > 52)
                    {
                        var sz = new FormattedText(Fmt.Size(n.Size), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, faceN, 11.5,
                            new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)), dpi) { MaxTextWidth = rr.Width - 12, MaxTextHeight = 16 };
                        dc.DrawText(sz, new Point(rr.X + 7, rr.Y + 23));
                    }
                }
            }
        }

        static Color Lighten(Color c, double k) { return Color.FromRgb((byte)(c.R + (255 - c.R) * k), (byte)(c.G + (255 - c.G) * k), (byte)(c.B + (255 - c.B) * k)); }
        static Color Darken(Color c, double k) { return Color.FromRgb((byte)(c.R * (1 - k)), (byte)(c.G * (1 - k)), (byte)(c.B * (1 - k))); }

        TreemapItem Hit(Point p) { foreach (var it in _items) if (it.Rect.Contains(p)) return it; return null; }

        System.Windows.Controls.ToolTip _tip;

        /// <summary>Подсказка к плитке: что это, сколько весит, когда менялось, можно ли удалять.</summary>
        void ShowTip(TreemapItem h, Point p)
        {
            if (_tip == null) _tip = new System.Windows.Controls.ToolTip { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative };
            if (h == null) { _tip.IsOpen = false; return; }
            var n = h.Node;
            _tip.Content = n.IsOther
                ? Loc.L("tm.small", Fmt.Size(n.Size), Fmt.Plural(n.FileCount, "p.file"))
                : n.IsDir ? FileTip.ForFolder(n.Path, n.Size, n.FileCount) + "\n\n" + Loc.L("tm.click")
                : FileTip.ForFile(n.Path, n.Size, n.Modified);
            _tip.HorizontalOffset = p.X + 14; _tip.VerticalOffset = p.Y + 18;
            _tip.IsOpen = false; _tip.IsOpen = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var pos = e.GetPosition(this);
            var h = Hit(pos);
            if (h != _hover)
            {
                _hover = h; Cursor = h != null && h.Node.IsDir ? Cursors.Hand : Cursors.Arrow;
                InvalidateVisual();
                var ev = NodeHovered; if (ev != null) ev(h == null ? null : h.Node);
                ShowTip(h, pos);
            }
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            if (_tip != null) _tip.IsOpen = false;
            if (_hover != null) { _hover = null; InvalidateVisual(); var ev = NodeHovered; if (ev != null) ev(null); }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (_tip != null) _tip.IsOpen = false;
            var h = Hit(e.GetPosition(this));
            if (h == null) return;
            if (h.Node.IsDir) { var a = NodeActivated; if (a != null) a(h.Node); return; }
            Selected = h.Node; InvalidateVisual();
            var s = NodeSelected; if (s != null) s(h.Node);
        }
    }
}
