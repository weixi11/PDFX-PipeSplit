using System;
using System.Collections.Generic;
using System.IO;
using P = PDFXEdit.PXC_Point;

namespace PipeSplit
{
    internal enum Mode
    {
        Cut,
        Gap,
        Polygon,
        Rectangle,
        Ellipse
    }

    internal static class Geometry
    {
        const double E = 1e-5;
        internal static P Point(double x, double y) { return new P { x = x, y = y }; }
        internal static double Distance(P a, P b)
        {
            double x = a.x - b.x, y = a.y - b.y;
            return Math.Sqrt(x * x + y * y);
        }
        internal static double Length(List<P> path)
        {
            double length = 0;
            for (int i = 1; i < path.Count; i++)
                length += Distance(path[i - 1], path[i]);
            return length;
        }
        internal static List<P> Box(P a, P b, bool ellipse)
        {
            double l = Math.Min(a.x, b.x), r = Math.Max(a.x, b.x), t = Math.Max(a.y, b.y),
                   bottom = Math.Min(a.y, b.y);
            if (r - l < E || t - bottom < E)
                throw new InvalidDataException("范围太小");
            var path = new List<P>();
            if (ellipse)
            {
                double rx = (r - l) / 2, ry = (t - bottom) / 2;
                int n =
                    Math.Max(64, (int)Math.Ceiling(Math.PI / Math.Acos(1 - Math.Min(1, 0.02 / Math.Max(rx, ry)))));
                if (n > 8192)
                    throw new InvalidDataException("椭圆过大");
                for (int i = 0; i < n; i++)
                {
                    double angle = 2 * Math.PI * i / n;
                    path.Add(Point(l + rx + rx * Math.Cos(angle), bottom + ry + ry * Math.Sin(angle)));
                }
            }
            else
                path.AddRange(new[] { Point(l, bottom), Point(r, bottom), Point(r, t), Point(l, t) });
            path.Add(path[0]);
            return path;
        }
        // Split has already cut at every crossing. Sample the actual path, skipping
        // runs on the boundary, since the chord between the cut points can lie outside.
        internal static bool InsidePart(List<P> part, List<P> boundary)
        {
            for (int i = 1; i < part.Count; i++)
            {
                double x = (part[i - 1].x + part[i].x) / 2, y = (part[i - 1].y + part[i].y) / 2;
                bool inside = false, onEdge = false;
                for (int j = 1; j < boundary.Count; j++)
                {
                    P a = boundary[j - 1], b = boundary[j];
                    double dx = b.x - a.x, dy = b.y - a.y;
                    double cross = dx * (y - a.y) - dy * (x - a.x);
                    if (Math.Abs(cross) <= E * (Math.Abs(dx) + Math.Abs(dy)) &&
                        x >= Math.Min(a.x, b.x) - E && x <= Math.Max(a.x, b.x) + E &&
                        y >= Math.Min(a.y, b.y) - E && y <= Math.Max(a.y, b.y) + E)
                    {
                        onEdge = true;
                        break;
                    }
                    if ((a.y > y) != (b.y > y) && (cross > 0) == (dy > 0))
                        inside = !inside;
                }
                if (!onEdge)
                    return inside;
            }
            return false;
        }
        static List<double> Hits(List<P> path, List<P> edge, bool closed)
        {
            var hits = new List<double>();
            double start = 0;
            for (int i = 1; i < path.Count; i++)
            {
                P a = path[i - 1], b = path[i];
                double x = b.x - a.x, y = b.y - a.y, len = Distance(a, b);
                for (int j = 1; j < edge.Count; j++)
                {
                    P c = edge[j - 1], d = edge[j];
                    double u = d.x - c.x, v = d.y - c.y, det = x * v - y * u;
                    if (Math.Abs(det) < 1e-10)
                        continue;
                    double t = ((c.x - a.x) * v - (c.y - a.y) * u) / det,
                           s = ((c.x - a.x) * y - (c.y - a.y) * x) / det;
                    if (t < -1e-9 || t > 1 + 1e-9 || s < -1e-9 || s > 1 + 1e-9)
                        continue;
                    hits.Add(start + Math.Max(0, Math.Min(1, t)) * len);
                    if (hits.Count > 8192)
                        throw new InvalidDataException("交点过多");
                }
                start += len;
            }
            // Distances along the contour disambiguate self-intersections.
            var unique = new List<double>();
            if (closed && hits.Exists(h => h < E || start - h < E))
                unique.Add(0);
            hits.Sort();
            foreach (double h in hits)
                if (h > E && start - h > E && (unique.Count == 0 || h - unique[unique.Count - 1] > E))
                    unique.Add(h);
            return unique;
        }
        static void Append(List<P> result, P v)
        {
            if (result.Count == 0 || Distance(result[result.Count - 1], v) > E)
                result.Add(v);
        }
        static List<P> Slice(List<P> path, double start, double end)
        {
            var result = new List<P>();
            double offset = 0;
            for (int cycle = 0; cycle < 2 && offset < end - E; cycle++)
            {
                for (int i = 1; i < path.Count && offset < end - E; i++)
                {
                    P a = path[i - 1], b = path[i];
                    double len = Distance(a, b);
                    if (len > E && offset + len >= start)
                    {
                        double from = Math.Max(0, (start - offset) / len), to = Math.Min(1, (end - offset) / len);
                        Append(result, Point(a.x + (b.x - a.x) * from, a.y + (b.y - a.y) * from));
                        Append(result, Point(a.x + (b.x - a.x) * to, a.y + (b.y - a.y) * to));
                    }
                    offset += len;
                }
            }
            if (result.Count < 2)
                throw new InvalidDataException("切点重合");
            return result;
        }
        internal static List<List<P>> Split(List<P> path, bool closed, Mode mode, List<P> cutter)
        {
            var result = new List<List<P>>();
            double total = Length(path);
            if (total < E)
                return result;
            var hits = Hits(path, mode == Mode.Gap ? cutter.GetRange(0, 2) : cutter, closed);
            if (hits.Count == 0)
                return result;
            if (mode == Mode.Gap)
            {
                var second = Hits(path, cutter.GetRange(2, 2), closed);
                if (second.Count == 0)
                    return result;
                if (second.Count != 1 || hits.Count != 1)
                    throw new InvalidDataException("切线多次穿过同一轮廓");
                double lo = Math.Min(hits[0], second[0]), hi = Math.Max(hits[0], second[0]);
                if (hi - lo < E)
                    throw new InvalidDataException("切点重合");
                if (closed)
                    result.Add(hi - lo <= total / 2 ? Slice(path, hi, total + lo) : Slice(path, lo, hi));
                else
                {
                    result.Add(Slice(path, 0, lo));
                    result.Add(Slice(path, hi, total));
                }
            }
            else
            {
                if (!closed && mode == Mode.Cut && hits.Count != 1)
                    throw new InvalidDataException("切线多次穿过同一折线");
                if (closed)
                    hits.Add(total + hits[0]);
                else
                {
                    hits.Insert(0, 0);
                    hits.Add(total);
                }
                for (int i = 1; i < hits.Count; i++)
                    result.Add(Slice(path, hits[i - 1], hits[i]));
            }
            return result;
        }
    }
}
