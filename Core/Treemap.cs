using System;
using System.Collections.Generic;
using System.Windows;

namespace Tidewrench.Core
{
    public sealed class TreemapItem
    {
        public Node Node;
        public double Value;
        public Rect Rect;
    }

    /// <summary>Squarified treemap (Bruls, Huizing, van Wijk). Элементы должны идти по убыванию Value.</summary>
    public static class Treemap
    {
        public static void Layout(List<TreemapItem> items, Rect bounds)
        {
            double total = 0;
            foreach (var i in items) total += i.Value;
            if (total <= 0 || bounds.Width < 1 || bounds.Height < 1) return;
            double scale = bounds.Width * bounds.Height / total;
            int start = 0;
            Rect r = bounds;
            while (start < items.Count)
            {
                bool horizontal = r.Width >= r.Height;   // кладём ряд вдоль короткой стороны
                double side = horizontal ? r.Height : r.Width;
                int end = start; double rowSum = 0, best = double.MaxValue;
                while (end < items.Count)
                {
                    double s = rowSum + items[end].Value * scale;
                    double worst = Worst(items, start, end + 1, s, side, scale);
                    if (worst > best && end > start) break;
                    best = worst; rowSum = s; end++;
                }
                double thick = side > 0 ? rowSum / side : 0;
                double pos = horizontal ? r.Top : r.Left;
                for (int k = start; k < end; k++)
                {
                    double len = rowSum > 0 ? items[k].Value * scale / rowSum * side : 0;
                    items[k].Rect = horizontal ? new Rect(r.Left, pos, thick, len) : new Rect(pos, r.Top, len, thick);
                    pos += len;
                }
                r = horizontal ? new Rect(r.Left + thick, r.Top, Math.Max(0, r.Width - thick), r.Height)
                               : new Rect(r.Left, r.Top + thick, r.Width, Math.Max(0, r.Height - thick));
                start = end;
            }
        }

        static double Worst(List<TreemapItem> items, int from, int to, double sum, double side, double scale)
        {
            double max = 0, min = double.MaxValue;
            for (int i = from; i < to; i++) { double v = items[i].Value * scale; if (v > max) max = v; if (v < min) min = v; }
            if (min <= 0) min = 1e-9;
            double s2 = sum * sum, w2 = side * side;
            return Math.Max(w2 * max / s2, s2 / (w2 * min));
        }
    }
}
