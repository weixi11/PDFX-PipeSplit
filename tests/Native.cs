using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using P = PDFXEdit.PXC_Point;

namespace PipeSplit
{
    internal static class Native
    {
        static int count;
        static List<P> Path(params double[] v)
        {
            var path = new List<P>();
            for (int i = 0; i < v.Length; i += 2)
                path.Add(Geometry.Point(v[i], v[i + 1]));
            return path;
        }
        static void Check(bool ok, string text)
        {
            if (!ok)
                throw new Exception(text);
            count++;
        }
        static void Reject(Action action, string text)
        {
            try
            {
                action();
            }
            catch (InvalidDataException)
            {
                count++;
                return;
            }
            throw new Exception(text);
        }
        static void Main()
        {
            var line = Path(0, 0, 100, 0);
            var cut = Path(30, -5, 30, 5);
            var parts = Geometry.Split(line, false, Mode.Cut, cut);
            Check(parts.Count == 2, "cross");
            Check(Geometry.Length(parts[0]) == 30, "left");
            Check(Geometry.Length(parts[1]) == 70, "right");
            Check(Geometry.Split(line, false, Mode.Cut, Path(0, 0, 0, 10)).Count == 0, "endpoint");
            Check(Geometry.Split(line, false, Mode.Cut, Path(0, 1, 30, 1)).Count == 0, "parallel");
            Check(Geometry.Split(line, false, Mode.Cut, Path(2, 0, 30, 0)).Count == 0, "collinear");
            var elbow = Path(0, 0, 30, 0, 30, 0, 30, 40);
            Check(Geometry.Split(elbow, false, Mode.Cut, Path(28, -1, 32, 1)).Count == 2, "elbow");
            Reject(() => Geometry.Split(Path(0, 0, 60, 0, 60, 3, 0, 3), false, Mode.Cut, cut),
                   "double intersection");
            Reject(() => Geometry.Split(line, false, Mode.Gap, Path(30, -1, 30, 1, 30, -8, 30, 8)), "same gap");
            Check(Geometry.Split(line, false, Mode.Gap, Path(40, -2, 40, 1, 10, -1, 10, 1))
                          .Sum(path => Geometry.Length(path)) == 70,
                  "reverse gap");
            var box = Geometry.Box(Geometry.Point(0, 0), Geometry.Point(100, 100), false);
            var opened = Geometry.Split(box, true, Mode.Cut, cut);
            Check(opened.Count == 1 && Geometry.Length(opened[0]) == 400, "single cut contour");
            Check(Geometry.Split(box, true, Mode.Cut, Path(-1, -1, 1, 1)).Count == 1, "ring start");
            Check(Geometry.Split(box, true, Mode.Cut, Path(30, -1, 30, 101)).Count == 2, "box");
            Check(Geometry.Split(box, true, Mode.Gap, Path(40, -1, 40, 1, 50, -1, 50, 1))
                          .Sum(path => Geometry.Length(path)) == 390,
                  "short arc");
            Check(Geometry.Split(box, true, Mode.Gap, Path(-1, 10, 1, 10, 10, -1, 10, 1))
                          .Sum(path => Geometry.Length(path)) == 380,
                  "wrap gap");
            Reject(() => Geometry.Split(box, true, Mode.Gap, Path(0, 50, 110, 50, -1, 12, 110, 12)),
                   "ambiguous arc");
            var round = Geometry.Box(Geometry.Point(20, -10), Geometry.Point(80, 10), true);
            Check(round.Count >= 65 && Geometry.Distance(round[0], round.Last()) == 0, "ellipse");
            Check(Geometry.Split(line, false, Mode.Ellipse, round).Count == 3, "ellipse boundary");
            var rect = Geometry.Box(Geometry.Point(60, 10), Geometry.Point(20, -10), false);
            Check(Geometry.Split(line, false, Mode.Rectangle, rect).Count == 3, "rectangle boundary");
            Check(Geometry.Split(Path(25, 0, 55, 0), false, Mode.Rectangle, rect).Count == 0, "inside");
            var poly = Path(10, -1, 80, -1, 80, 1, 50, 1, 50, -0.5, 30, -0.5, 30, 1, 10, 1, 10, -1);
            var multi = Geometry.Split(line, false, Mode.Polygon, poly);
            Check(multi.Count == 5 && multi.Sum(path => Geometry.Length(path)) == 100, "concave");
            Check(multi.Select(p => Geometry.InsidePart(p, poly)).SequenceEqual(
                      new[] { false, true, false, true, false }), "two inside runs");
            poly.Reverse();
            Check(multi.Count(p => Geometry.InsidePart(p, poly)) == 2, "reverse winding");
            foreach (var edge in new[] { rect, round })
            {
                var mode = edge == rect ? Mode.Rectangle : Mode.Ellipse;
                var across = Geometry.Split(line, false, mode, edge);
                Check(across.Select(p => Geometry.InsidePart(p, edge)).SequenceEqual(
                          new[] { false, true, false }), "middle only " + mode);
                var end = Geometry.Split(Path(0, 0, 45, 0), false, mode, edge);
                Check(end.Count == 2 && !Geometry.InsidePart(end[0], edge) && Geometry.InsidePart(end[1], edge),
                      "end inside " + mode);
            }
            Check(!Geometry.InsidePart(Path(20, 10, 60, 10), rect), "edge only");
            Check(Geometry.InsidePart(Path(20, 10, 30, 10, 30, 0), rect), "edge to interior");
            Check(!Geometry.InsidePart(Path(20, 0, 0, 0, 0, 20, 60, 20, 60, 0), rect), "outside elbow");
            var strip = Geometry.Box(Geometry.Point(20, -5), Geometry.Point(60, 110), false);
            var arcs = Geometry.Split(box, true, Mode.Rectangle, strip);
            Check(arcs.Count == 4 && arcs.Count(p => Geometry.InsidePart(p, strip)) == 2, "closed outline");
            var tangent = Geometry.Split(Path(10, 0, 30, 20), false, Mode.Rectangle, rect);
            Check(tangent.Count == 2 && !tangent.Any(p => Geometry.InsidePart(p, rect)), "tangent corner");
            Check(Annotations.Rich("<body><p>A &amp; B</p><p>10.00 m </p></body>", "10.00 m", "5.00 m")
                      .Contains("5.00 m "),
                  "rich");
            Reject(() => Annotations.Rich("<body>2.00 m</body>", "1.00 m", "3.00 m"), "inconsistent label");
            Reject(() => Annotations.Rich("<body>", "1.00 m", "3.00 m"), "invalid xml");
            for (int i = 1; i < 100; i++)
            {
                var split = Geometry.Split(line, false, Mode.Cut, Path(i, -1, i, 1));
                Check(split.Count == 2 && Math.Abs(split.Sum(path => Geometry.Length(path)) - 100) < 1e-7,
                      "length conservation");
            }
            Console.WriteLine("PASS " + count + " checks");
        }
    }
}
