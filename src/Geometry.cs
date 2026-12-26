using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace AsterPlot
{
    public class Frame
    {
        public double X1, Y1, X2, Y2;
        public double W { get { return X2 - X1; } }
        public double H { get { return Y2 - Y1; } }
        public string Label, Layer, Kind;
        public double DrawingScale;
        public bool Named;
        public int Id;
    }

    public class Edge
    {
        public double X1, Y1, X2, Y2;
        public string Layer;
        public int Id;
        public bool Named;
    }

    // All coordinates are drawing units. The caller supplies axis-aligned WCS boxes.
    public static class Frames
    {
        private static readonly Regex Title = new Regex(
            @"图框|圖框|图纸框|圖紙框|图幅|圖幅|图廓|圖廓|tu[\s_-]*kuang|title[\s_-]*block|(?:^|[^a-z])(?:tk|frame|border|sheet)(?:$|[^a-z])|^a[0-4](?:[+×x_-]\d+)?(?:横|竖|加长|图纸|图)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool IsFrameName(string s)
        {
            return !String.IsNullOrEmpty(s) && Title.IsMatch(s.Trim());
        }

        private static readonly double[] ShortSides = { 210, 297, 420, 594, 841 };
        // Model-space drawings are often in mm, but may use m or cm instead.
        private static readonly double[] Mantissas = { 1, 1.25, 1.5, 2, 2.5, 3, 4, 5, 6, 7.5, 8 };
        private static bool StandardScale(double shorter)
        {
            foreach (double paper in ShortSides)
            {
                double scale = shorter / paper;
                double factor = scale / Math.Pow(10, Math.Floor(Math.Log10(scale)));
                if (factor > 9.88) return true;
                foreach (double m in Mantissas)
                    if (Math.Abs(factor / m - 1) < 0.012) return true;
            }
            return false;
        }

        private static int Score(Frame f, bool strict)
        {
            if (f == null || !(f.W > 1e-8 && f.H > 1e-8) || Double.IsInfinity(f.W * f.H)) return -1;
            if (f.Kind == "Manual") return 100;
            double min = Math.Min(f.W, f.H), ratio = Math.Max(f.W, f.H) / min;
            bool named = f.Named || IsFrameName(f.Layer) || IsFrameName(f.Label);
            if (strict && ratio > (named ? 8.0 : 5.1)) return -1;
            double units = ratio / Math.Sqrt(2);
            bool regular = Math.Abs(units - 1) <= 0.018;
            // Extended sheets may be n/4 times the long side or n times half that side.
            bool extended = units >= 1.23 && Math.Abs(units - Math.Round(units * 4) / 4) < 0.018;
            bool standard = StandardScale(min);
            // A block's extents alone are weak evidence. Demand a tighter match for anonymous blocks.
            if (strict && !named && !(regular && (f.Kind != "Block" || standard ||
                Math.Abs(units - 1) <= 0.003)) && !(extended && standard)) return -1;
            return (named ? 30 : 0) + (regular || extended ? 8 : 0) + (standard ? 4 : 0)
                + (f.Kind == "Block" && named ? 1 : 0);
        }

        // Snap coordinates within one layer only; never join two unrelated drawing layers.
        private const double JoinTolerance = 0.01;
        private static Dictionary<double, double> Cluster(List<double> coords)
        {
            coords.Sort();
            Dictionary<double, double> result = new Dictionary<double, double>();
            double anchor = Double.NegativeInfinity;
            foreach (double v in coords)
            {
                if (v - anchor > JoinTolerance) anchor = v;
                result[v] = anchor;
            }
            return result;
        }

        private struct Point : IEquatable<Point>
        {
            public readonly double X, Y;
            public Point(double x, double y) { X = x; Y = y; }
            public bool Equals(Point p) { return X == p.X && Y == p.Y; }
            public override bool Equals(object o) { return o is Point && Equals((Point)o); }
            public override int GetHashCode() { return unchecked(X.GetHashCode() * 397 ^ Y.GetHashCode()); }
        }

        // Index segments by their lower or left endpoint. Four exact endpoint lookups replace
        // intersecting every horizontal line with every vertical line in the drawing.
        private sealed class Corner
        {
            public Dictionary<double, Edge> Right, Up;
        }

        private static IEnumerable<Frame> Rectangles(List<Edge> lines)
        {
            if (lines == null) yield break;
            Dictionary<string, List<Edge>> byLayer = new Dictionary<string, List<Edge>>(StringComparer.OrdinalIgnoreCase);
            foreach (Edge e in lines)
            {
                if (e == null) continue;
                double dx = Math.Abs(e.X2 - e.X1), dy = Math.Abs(e.Y2 - e.Y1);
                if (Double.IsNaN(dx + dy) || Double.IsInfinity(dx + dy) ||
                    (dx <= JoinTolerance) == (dy <= JoinTolerance)) continue;
                List<Edge> group;
                string key = e.Layer ?? "";
                if (!byLayer.TryGetValue(key, out group)) byLayer[key] = group = new List<Edge>();
                group.Add(e);
            }
            foreach (List<Edge> group in byLayer.Values)
            {
                if (group.Count < 4) continue;
                List<double> xs = new List<double>(), ys = new List<double>();
                foreach (Edge e in group)
                {
                    xs.Add(e.X1); xs.Add(e.X2); ys.Add(e.Y1); ys.Add(e.Y2);
                }
                Dictionary<double, double> xc = Cluster(xs), yc = Cluster(ys);
                Dictionary<Point, Corner> map = new Dictionary<Point, Corner>();
                foreach (Edge e in group)
                {
                    double l = xc[Math.Min(e.X1,e.X2)], r = xc[Math.Max(e.X1,e.X2)];
                    double b = yc[Math.Min(e.Y1,e.Y2)], t = yc[Math.Max(e.Y1,e.Y2)];
                    if ((l == r) == (b == t)) continue;
                    Point start = new Point(l, b);
                    Corner c;
                    if (!map.TryGetValue(start, out c)) map[start] = c = new Corner();
                    if (l == r)
                    {
                        if (c.Up == null) c.Up = new Dictionary<double, Edge>();
                        c.Up[t] = e;
                    }
                    else
                    {
                        if (c.Right == null) c.Right = new Dictionary<double, Edge>();
                        c.Right[r] = e;
                    }
                }
                foreach (KeyValuePair<Point, Corner> entry in map)
                {
                    Point p = entry.Key;
                    Corner origin = entry.Value;
                    if (origin.Right == null || origin.Up == null) continue;
                    foreach (KeyValuePair<double, Edge> bottom in origin.Right)
                    {
                        Corner br;
                        if (!map.TryGetValue(new Point(bottom.Key, p.Y), out br) || br.Up == null) continue;
                        Dictionary<double, Edge> shorter = origin.Up.Count < br.Up.Count ? origin.Up : br.Up;
                        foreach (double y in shorter.Keys)
                        {
                            Corner tl;
                            Edge left, right, top;
                            if (!origin.Up.TryGetValue(y, out left) || !br.Up.TryGetValue(y, out right) ||
                                !map.TryGetValue(new Point(p.X, y), out tl) || tl.Right == null ||
                                !tl.Right.TryGetValue(bottom.Key, out top)) continue;
                            Edge e = bottom.Value;
                            yield return new Frame { X1 = p.X, Y1 = p.Y, X2 = bottom.Key, Y2 = y,
                                Id = e.Id, Layer = e.Layer, Kind = "Line", Label = "四条直线",
                                Named = e.Named || top.Named || left.Named || right.Named };
                        }
                    }
                }
            }
        }

        private sealed class Item
        {
            public Frame Box;
            public int Rank, Index;
            public bool Drop;
            public double Area { get { return Box.W * Box.H; } }
        }

        // Balanced spatial index for dense drawings. Avoid checking every pair of sheets.
        private sealed class Node
        {
            private double l, b, r, t;
            private Node first, second;
            private List<Item> leaf;
            public Node(List<Item> source, int start, int count)
            {
                l = b = Double.PositiveInfinity;
                r = t = Double.NegativeInfinity;
                for (int i = start; i < start + count; ++i)
                {
                    Frame f = source[i].Box;
                    l = Math.Min(l, f.X1); b = Math.Min(b, f.Y1);
                    r = Math.Max(r, f.X2); t = Math.Max(t, f.Y2);
                }
                if (count <= 12) { leaf = source.GetRange(start, count); return; }
                source.Sort(start, count, r - l > t - b ? ByX : ByY);
                int n = count / 2;
                first = new Node(source, start, n);
                second = new Node(source, start + n, count - n);
            }
            private sealed class Center : IComparer<Item>
            {
                private readonly bool x;
                public Center(bool horizontal) { x = horizontal; }
                public int Compare(Item a, Item b)
                {
                    Frame u = a.Box, v = b.Box;
                    return x ? (u.X1 + u.X2).CompareTo(v.X1 + v.X2) : (u.Y1 + u.Y2).CompareTo(v.Y1 + v.Y2);
                }
            }
            private static readonly Center ByX = new Center(true), ByY = new Center(false);
            public void Find(Item item, List<Item> output)
            {
                Frame f = item.Box;
                if (l >= f.X2 || r <= f.X1 || b >= f.Y2 || t <= f.Y1) return;
                if (leaf == null) { first.Find(item, output); second.Find(item, output); return; }
                foreach (Item candidate in leaf)
                    if (candidate != item && !candidate.Drop && Overlap(f, candidate.Box)) output.Add(candidate);
            }
        }

        private static bool Overlap(Frame a, Frame b)
        {
            return a.X1 < b.X2 && b.X1 < a.X2 && a.Y1 < b.Y2 && b.Y1 < a.Y2;
        }

        private static bool Contains(Frame a, Frame b)
        {
            double pad = 0.002 * Math.Min(a.W, a.H);
            return a.X1 <= b.X1 + pad && a.Y1 <= b.Y1 + pad &&
                   a.X2 >= b.X2 - pad && a.Y2 >= b.Y2 - pad;
        }

        public static List<Frame> Detect(List<Frame> candidates, List<Edge> lines, bool strict)
        {
            List<Frame> all = candidates == null ? new List<Frame>() : new List<Frame>(candidates);
            all.AddRange(Rectangles(lines));
            List<Item> input = new List<Item>();
            for (int i = 0; i < all.Count; ++i)
            {
                int score = Score(all[i], strict);
                if (score >= 0) input.Add(new Item { Box = all[i], Rank = score, Index = i });
            }
            if (input.Count < 2) return input.ConvertAll<Frame>(delegate(Item a) { return a.Box; });
            List<Item> sorted = new List<Item>(input), hits = new List<Item>();
            Node root = new Node(sorted, 0, sorted.Count);
            sorted.Sort(delegate(Item a, Item b)
            {
                int c = b.Area.CompareTo(a.Area);
                if (c == 0) c = b.Rank.CompareTo(a.Rank);
                return c == 0 ? a.Index.CompareTo(b.Index) : c;
            });

            // Repeated inserts and the inner/outer lines of the same sheet count once.
            foreach (Item a in sorted)
            {
                if (a.Drop) continue;
                hits.Clear(); root.Find(a, hits);
                foreach (Item b in hits)
                {
                    if (b.Area > a.Area || b.Box.W < 0.83 * a.Box.W || b.Box.H < 0.83 * a.Box.H ||
                        !Contains(a.Box, b.Box)) continue;
                    bool same = Contains(b.Box, a.Box);
                    if (b.Box.Kind == "Manual" && !same)
                    {
                        if (a.Box.Kind != "Manual") a.Drop = true;
                        continue;
                    }
                    if (same && b.Rank > a.Rank) { a.Drop = true; break; }
                    b.Drop = true;
                    a.Rank = Math.Max(a.Rank, b.Rank);
                }
            }
            if (strict)
            {
                // Reject a non-sheet container around several distinct sheets, then remove
                // title-block cells and smaller geometry enclosed by each real sheet.
                foreach (Item a in sorted)
                {
                    if (a.Drop || a.Box.Kind == "Manual") continue;
                    hits.Clear(); root.Find(a, hits);
                    Item child = null;
                    foreach (Item b in hits)
                    {
                        if (b.Area >= a.Area || !Contains(a.Box, b.Box)) continue;
                        // A title grid often shares the frame layer. Tiny repeated cells
                        // do not make the sheet that contains them a group of sheets.
                        if (b.Area < a.Area * 0.04 && (a.Rank >= 30 || b.Rank < 30)) continue;
                        if (b.Rank >= 30 && a.Rank < 30)
                        {
                            if (b.Area >= a.Area * 0.04 || b.Rank >= 38 || b.Box.Kind == "Manual")
                            { a.Drop = true; break; }
                            continue;
                        }
                        if (b.Rank + 5 < a.Rank) continue;
                        if (child == null || b.Area > child.Area && Overlap(b.Box, child.Box)) child = b;
                        else if (!Overlap(child.Box, b.Box)) { a.Drop = true; break; }
                    }
                }
                foreach (Item a in sorted)
                {
                    if (a.Drop) continue;
                    hits.Clear(); root.Find(a, hits);
                    foreach (Item b in hits)
                        if (b.Box.Kind != "Manual" && a.Area > b.Area && Contains(a.Box, b.Box)) b.Drop = true;
                }
            }
            List<Frame> output = new List<Frame>();
            foreach (Item item in input) if (!item.Drop) output.Add(item.Box);
            return output;
        }

        // A row or column requires overlap along its transverse axis. This admits both
        // top- and bottom-aligned landscape/portrait sheets without a fixed unit tolerance.
        public static List<Frame> Order(List<Frame> frames, int mode)
        {
            List<Frame> result = frames == null ? new List<Frame>() : new List<Frame>(frames);
            if (mode == 2 || result.Count < 2) return result;
            bool column = mode == 1, fromBottom = mode == 3;
            Converter<Frame,double> start = delegate(Frame f) { return column ? f.X1 : fromBottom ? f.Y1 : -f.Y2; };
            Converter<Frame,double> end = delegate(Frame f) { return column ? f.X2 : fromBottom ? f.Y2 : -f.Y1; };
            Comparison<Frame> across = delegate(Frame a, Frame b)
            {
                int c = column ? b.Y2.CompareTo(a.Y2) : a.X1.CompareTo(b.X1);
                if (c == 0) c = start(a).CompareTo(start(b));
                return c == 0 ? a.Id.CompareTo(b.Id) : c;
            };
            result.Sort(delegate(Frame a, Frame b)
            {
                int c = start(a).CompareTo(start(b));
                return c == 0 ? across(a,b) : c;
            });
            IComparer<Frame> sorter = new FrameComparer(across);
            for (int i = 0; i < result.Count;)
            {
                double limit = end(result[i]), span = limit - start(result[i]);
                int j = i + 1;
                while (j < result.Count)
                {
                    double s = start(result[j]), e = end(result[j]);
                    if (limit - s < 0.45 * Math.Min(span, e - s)) break;
                    limit = Math.Min(limit, e);
                    span = Math.Min(span, e - s);
                    ++j;
                }
                if (j > i + 1) result.Sort(i, j - i, sorter);
                i = j;
            }
            return result;
        }

        private sealed class FrameComparer : IComparer<Frame>
        {
            private readonly Comparison<Frame> comparison;
            public FrameComparer(Comparison<Frame> comparison) { this.comparison = comparison; }
            public int Compare(Frame a, Frame b) { return comparison(a,b); }
        }
    }
}