using System;
using System.Collections.Generic;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Spatial
{
    /// <summary>
    /// Host-agnostic 2D vector geometry and crisp rounded-stroke glyph generator
    /// shared by Navisworks 2D Overlay and Revit DirectContext3D Billboard pushpins.
    /// Coordinate convention: +X = Right, +Y = Up, (0, 0) = 3D Anchor point.
    /// </summary>
    public readonly struct PushpinVec2D
    {
        public PushpinVec2D(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double X { get; }
        public double Y { get; }
    }

    public static class PushpinVectorGeometry
    {
        public static double GetHeadCenterOffsetPixels(PushpinShapeStyle shape, double scale)
        {
            double baseOffset = shape == PushpinShapeStyle.Teardrop ? 21.0 : 27.0;
            return baseOffset * scale;
        }

        public static double GetHeadBottomBoundaryOffsetPixels(
            PushpinShapeStyle shape,
            double headRadius,
            double outerPadding)
        {
            double outerR = headRadius + outerPadding;
            switch (shape)
            {
                case PushpinShapeStyle.Teardrop:
                    return outerR * 1.44;
                case PushpinShapeStyle.Hexagon:
                    return outerR * 1.08;
                case PushpinShapeStyle.Pill:
                    return (headRadius * 0.86) + outerPadding;
                default:
                    return outerR;
            }
        }

        public static double GetPillExtraHalfWidthPixels(string badgeLabel, double scale)
        {
            if (string.IsNullOrEmpty(badgeLabel))
            {
                return 0.0;
            }

            if (badgeLabel.Length >= 5)
            {
                return 11.0 * scale;
            }

            if (badgeLabel.Length >= 4)
            {
                return 8.5 * scale;
            }

            if (badgeLabel.Length == 3)
            {
                return 4.5 * scale;
            }

            return 0.0;
        }

        /// <summary>
        /// Builds a closed counter-clockwise 2D polygon in (+X Right, +Y Up) space.
        /// Star-shaped around (cx, cy) so fan triangulation from (cx, cy) is exact.
        /// </summary>
        public static PushpinVec2D[] BuildHeadPolygon(
            PushpinShapeStyle shape,
            double cx,
            double cy,
            double radius,
            double pillExtraHalfWidth = 0.0,
            int circleSegments = 48)
        {
            double r = Math.Max(0.001, radius);
            int segs = Math.Max(12, circleSegments);

            switch (shape)
            {
                case PushpinShapeStyle.Hexagon:
                {
                    var pts = new PushpinVec2D[6];
                    double hr = r * 1.08;
                    for (int i = 0; i < 6; i++)
                    {
                        double ang = (Math.PI * 0.5) + (i * (Math.PI / 3.0));
                        pts[i] = new PushpinVec2D(
                            cx + (Math.Cos(ang) * hr),
                            cy + (Math.Sin(ang) * hr));
                    }

                    return pts;
                }
                case PushpinShapeStyle.Teardrop:
                {
                    // Pointed tip at (cx, cy - 1.46r) pointing down toward (0,0) in +Y=Up coordinates.
                    int arcSteps = Math.Max(20, (segs * 2) / 3);
                    var pts = new List<PushpinVec2D>(arcSteps + 9);
                    double topCy = cy + (r * 0.08);
                    double topR = r * 0.96;
                    double startAng = -Math.PI * 0.18;
                    double endAng = Math.PI * 1.18;

                    for (int i = 0; i <= arcSteps; i++)
                    {
                        double t = (double)i / arcSteps;
                        double a = startAng + ((endAng - startAng) * t);
                        pts.Add(new PushpinVec2D(
                            cx + (Math.Cos(a) * topR),
                            topCy + (Math.Sin(a) * topR)));
                    }

                    PushpinVec2D leftTan = pts[pts.Count - 1];
                    PushpinVec2D rightTan = pts[0];
                    PushpinVec2D tip = new PushpinVec2D(cx, cy - (r * 1.46));
                    PushpinVec2D leftCtrl = new PushpinVec2D(cx - (topR * 0.44), cy - (r * 0.78));
                    PushpinVec2D rightCtrl = new PushpinVec2D(cx + (topR * 0.44), cy - (r * 0.78));

                    const int sideSteps = 4;
                    for (int s = 1; s < sideSteps; s++)
                    {
                        double t = (double)s / sideSteps;
                        pts.Add(EvalQuadBezier(leftTan, leftCtrl, tip, t));
                    }

                    pts.Add(tip);

                    for (int s = 1; s < sideSteps; s++)
                    {
                        double t = (double)s / sideSteps;
                        pts.Add(EvalQuadBezier(tip, rightCtrl, rightTan, t));
                    }

                    return pts.ToArray();
                }
                case PushpinShapeStyle.Pill:
                {
                    int halfSegs = Math.Max(10, segs / 2);
                    double hw = Math.Max(r * 1.38, (r * 1.08) + Math.Max(0.0, pillExtraHalfWidth));
                    double hh = Math.Max(0.001, r * 0.86);
                    double flatHalf = Math.Max(0.0, hw - hh);
                    var pts = new List<PushpinVec2D>((halfSegs * 2) + 2);

                    // Right cap: -90 deg to +90 deg
                    for (int i = 0; i <= halfSegs; i++)
                    {
                        double a = (-Math.PI * 0.5) + ((Math.PI * i) / halfSegs);
                        pts.Add(new PushpinVec2D(
                            cx + flatHalf + (Math.Cos(a) * hh),
                            cy + (Math.Sin(a) * hh)));
                    }

                    // Left cap: +90 deg to +270 deg
                    for (int i = 0; i <= halfSegs; i++)
                    {
                        double a = (Math.PI * 0.5) + ((Math.PI * i) / halfSegs);
                        pts.Add(new PushpinVec2D(
                            cx - flatHalf + (Math.Cos(a) * hh),
                            cy + (Math.Sin(a) * hh)));
                    }

                    return pts.ToArray();
                }
                default:
                {
                    var pts = new PushpinVec2D[segs];
                    for (int i = 0; i < segs; i++)
                    {
                        double ang = (2.0 * Math.PI * i) / segs;
                        pts[i] = new PushpinVec2D(
                            cx + (Math.Cos(ang) * r),
                            cy + (Math.Sin(ang) * r));
                    }

                    return pts;
                }
            }
        }

        /// <summary>
        /// Builds 2D triangles (every 3 PushpinVec2D entries = 1 CCW triangle) for a crisp centered badge label
        /// supporting '#', 'I', 'S', '-', and '0'..'9' in (+X Right, +Y Up) coordinates.
        /// </summary>
        public static List<PushpinVec2D> BuildBadgeLabelTriangles(
            string label,
            double centerX,
            double centerY,
            double capHeight)
        {
            var tris = new List<PushpinVec2D>();
            if (string.IsNullOrWhiteSpace(label) || capHeight <= 1e-6)
            {
                return tris;
            }

            string text = label.Trim().ToUpperInvariant();
            int len = text.Length;

            // Auto-condense slightly when 4+ chars (e.g. IS-01 / IS-100) so text fits comfortably inside head
            double widthFactor = len >= 5 ? 0.52 : (len == 4 ? 0.56 : 0.62);
            double charSpacing = capHeight * (len >= 4 ? 0.14 : 0.18);
            double strokeHalf = capHeight * (len >= 4 ? 0.088 : 0.098);

            var advances = new double[len];
            double totalWidth = 0.0;
            for (int i = 0; i < len; i++)
            {
                double adv = GetCharRelativeAdvance(text[i]) * capHeight * widthFactor;
                advances[i] = adv;
                totalWidth += adv;
                if (i > 0)
                {
                    totalWidth += charSpacing;
                }
            }

            double cursorX = centerX - (totalWidth * 0.5);
            double baseY = centerY - (capHeight * 0.5);

            for (int i = 0; i < len; i++)
            {
                double w = advances[i];
                AppendGlyphStrokes(tris, text[i], cursorX, baseY, w, capHeight, strokeHalf);
                cursorX += w + charSpacing;
            }

            return tris;
        }

        private static double GetCharRelativeAdvance(char c)
        {
            switch (c)
            {
                case 'I':
                    return 0.42;
                case '1':
                    return 0.62;
                case '-':
                    return 0.58;
                case '#':
                    return 1.06;
                default:
                    return 0.92;
            }
        }

        private static void AppendGlyphStrokes(
            List<PushpinVec2D> tris,
            char c,
            double x0,
            double y0,
            double w,
            double h,
            double halfThick)
        {
            PushpinVec2D P(double nx, double ny) => new PushpinVec2D(x0 + (nx * w), y0 + (ny * h));

            switch (c)
            {
                case '#':
                    AddStrokePolyline(tris, new[] { P(0.28, 0.04), P(0.40, 0.96) }, halfThick * 0.86);
                    AddStrokePolyline(tris, new[] { P(0.64, 0.04), P(0.76, 0.96) }, halfThick * 0.86);
                    AddStrokePolyline(tris, new[] { P(0.06, 0.35), P(0.94, 0.35) }, halfThick * 0.84);
                    AddStrokePolyline(tris, new[] { P(0.10, 0.65), P(0.98, 0.65) }, halfThick * 0.84);
                    break;

                case '-':
                    AddStrokePolyline(tris, new[] { P(0.12, 0.50), P(0.88, 0.50) }, halfThick);
                    break;

                case 'I':
                    AddStrokePolyline(tris, new[] { P(0.50, 0.06), P(0.50, 0.94) }, halfThick);
                    AddStrokePolyline(tris, new[] { P(0.15, 0.94), P(0.85, 0.94) }, halfThick * 0.88);
                    AddStrokePolyline(tris, new[] { P(0.15, 0.06), P(0.85, 0.06) }, halfThick * 0.88);
                    break;

                case 'S':
                {
                    var pts = new List<PushpinVec2D>();
                    AppendEllipticalArc(pts, x0 + (0.52 * w), y0 + (0.73 * h), 0.38 * w, 0.22 * h, 25.0, 255.0, 8);
                    AppendEllipticalArc(pts, x0 + (0.50 * w), y0 + (0.27 * h), 0.40 * w, 0.22 * h, 75.0, -155.0, 8);
                    AddStrokePolyline(tris, pts, halfThick * 0.94);
                    break;
                }

                case '0':
                {
                    var pts = new List<PushpinVec2D>();
                    AppendEllipticalArc(pts, x0 + (0.50 * w), y0 + (0.70 * h), 0.40 * w, 0.25 * h, 0.0, 180.0, 8);
                    AppendEllipticalArc(pts, x0 + (0.50 * w), y0 + (0.30 * h), 0.40 * w, 0.25 * h, 180.0, 360.0, 8);
                    pts.Add(pts[0]);
                    AddStrokePolyline(tris, pts, halfThick);
                    break;
                }

                case '1':
                    AddStrokePolyline(tris, new[] { P(0.22, 0.74), P(0.56, 0.95), P(0.56, 0.06) }, halfThick);
                    AddStrokePolyline(tris, new[] { P(0.22, 0.06), P(0.86, 0.06) }, halfThick * 0.92);
                    break;

                case '2':
                {
                    var pts = new List<PushpinVec2D>();
                    AppendEllipticalArc(pts, x0 + (0.50 * w), y0 + (0.71 * h), 0.39 * w, 0.24 * h, 155.0, -35.0, 9);
                    pts.Add(P(0.10, 0.06));
                    pts.Add(P(0.92, 0.06));
                    AddStrokePolyline(tris, pts, halfThick);
                    break;
                }

                case '3':
                {
                    var topPts = new List<PushpinVec2D>();
                    AppendEllipticalArc(topPts, x0 + (0.48 * w), y0 + (0.73 * h), 0.38 * w, 0.22 * h, 150.0, -90.0, 8);
                    AddStrokePolyline(tris, topPts, halfThick * 0.95);

                    var botPts = new List<PushpinVec2D>();
                    AppendEllipticalArc(botPts, x0 + (0.50 * w), y0 + (0.28 * h), 0.41 * w, 0.23 * h, 90.0, -155.0, 8);
                    AddStrokePolyline(tris, botPts, halfThick * 0.95);
                    break;
                }

                case '4':
                    AddStrokePolyline(tris, new[] { P(0.68, 0.05), P(0.68, 0.95), P(0.08, 0.32), P(0.92, 0.32) }, halfThick * 0.95);
                    break;

                case '5':
                {
                    var pts = new List<PushpinVec2D> { P(0.86, 0.94), P(0.18, 0.94), P(0.15, 0.54) };
                    AppendEllipticalArc(pts, x0 + (0.50 * w), y0 + (0.31 * h), 0.40 * w, 0.26 * h, 135.0, -145.0, 9);
                    AddStrokePolyline(tris, pts, halfThick * 0.95);
                    break;
                }

                case '6':
                {
                    var spine = new List<PushpinVec2D>();
                    AppendEllipticalArc(spine, x0 + (0.54 * w), y0 + (0.52 * h), 0.42 * w, 0.43 * h, 55.0, 195.0, 8);
                    AddStrokePolyline(tris, spine, halfThick * 0.95);

                    var bowl = new List<PushpinVec2D>();
                    AppendEllipticalArc(bowl, x0 + (0.50 * w), y0 + (0.30 * h), 0.39 * w, 0.24 * h, 0.0, 360.0, 12);
                    AddStrokePolyline(tris, bowl, halfThick * 0.94);
                    break;
                }

                case '7':
                    AddStrokePolyline(tris, new[] { P(0.10, 0.94), P(0.90, 0.94), P(0.36, 0.06) }, halfThick);
                    break;

                case '8':
                {
                    var topLoop = new List<PushpinVec2D>();
                    AppendEllipticalArc(topLoop, x0 + (0.50 * w), y0 + (0.73 * h), 0.36 * w, 0.21 * h, 0.0, 360.0, 11);
                    AddStrokePolyline(tris, topLoop, halfThick * 0.90);

                    var botLoop = new List<PushpinVec2D>();
                    AppendEllipticalArc(botLoop, x0 + (0.50 * w), y0 + (0.28 * h), 0.41 * w, 0.23 * h, 0.0, 360.0, 12);
                    AddStrokePolyline(tris, botLoop, halfThick * 0.92);
                    break;
                }

                case '9':
                {
                    var topBowl = new List<PushpinVec2D>();
                    AppendEllipticalArc(topBowl, x0 + (0.50 * w), y0 + (0.70 * h), 0.39 * w, 0.24 * h, 0.0, 360.0, 12);
                    AddStrokePolyline(tris, topBowl, halfThick * 0.94);

                    var tail = new List<PushpinVec2D>();
                    AppendEllipticalArc(tail, x0 + (0.46 * w), y0 + (0.48 * h), 0.42 * w, 0.43 * h, 15.0, -125.0, 8);
                    AddStrokePolyline(tris, tail, halfThick * 0.95);
                    break;
                }
            }
        }

        private static void AppendEllipticalArc(
            List<PushpinVec2D> target,
            double cx,
            double cy,
            double rx,
            double ry,
            double startDeg,
            double endDeg,
            int steps)
        {
            int n = Math.Max(3, steps);
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i / n;
                double rad = (startDeg + ((endDeg - startDeg) * t)) * (Math.PI / 180.0);
                target.Add(new PushpinVec2D(
                    cx + (Math.Cos(rad) * rx),
                    cy + (Math.Sin(rad) * ry)));
            }
        }

        private static void AddStrokePolyline(
            List<PushpinVec2D> tris,
            IReadOnlyList<PushpinVec2D> points,
            double halfThick)
        {
            if (points == null || points.Count < 2 || halfThick <= 1e-6)
            {
                return;
            }

            for (int i = 0; i < points.Count - 1; i++)
            {
                PushpinVec2D a = points[i];
                PushpinVec2D b = points[i + 1];
                double dx = b.X - a.X;
                double dy = b.Y - a.Y;
                double len = Math.Sqrt((dx * dx) + (dy * dy));
                if (len < 1e-7)
                {
                    continue;
                }

                double nx = (-dy / len) * halfThick;
                double ny = (dx / len) * halfThick;

                var aL = new PushpinVec2D(a.X + nx, a.Y + ny);
                var aR = new PushpinVec2D(a.X - nx, a.Y - ny);
                var bL = new PushpinVec2D(b.X + nx, b.Y + ny);
                var bR = new PushpinVec2D(b.X - nx, b.Y - ny);

                tris.Add(aR);
                tris.Add(bR);
                tris.Add(bL);

                tris.Add(aR);
                tris.Add(bL);
                tris.Add(aL);
            }

            // Rounded joint/cap disks (6-segment mini circles) so corners & tips are crisp and gap-free
            const int capSegs = 6;
            for (int pIdx = 0; pIdx < points.Count; pIdx++)
            {
                PushpinVec2D c = points[pIdx];
                for (int s = 0; s < capSegs; s++)
                {
                    double a0 = (2.0 * Math.PI * s) / capSegs;
                    double a1 = (2.0 * Math.PI * (s + 1)) / capSegs;
                    tris.Add(c);
                    tris.Add(new PushpinVec2D(c.X + (Math.Cos(a0) * halfThick), c.Y + (Math.Sin(a0) * halfThick)));
                    tris.Add(new PushpinVec2D(c.X + (Math.Cos(a1) * halfThick), c.Y + (Math.Sin(a1) * halfThick)));
                }
            }
        }

        private static PushpinVec2D EvalQuadBezier(PushpinVec2D p0, PushpinVec2D p1, PushpinVec2D p2, double t)
        {
            double u = 1.0 - t;
            return new PushpinVec2D(
                (u * u * p0.X) + (2.0 * u * t * p1.X) + (t * t * p2.X),
                (u * u * p0.Y) + (2.0 * u * t * p1.Y) + (t * t * p2.Y));
        }

        /// <summary>
        /// Computes the positive distance along unit/non-zero ray (dx, dy, dz) from origin (ox, oy, oz)
        /// to exit an axis-aligned bounding box. Returns false when the origin is already on/past the viewer side.
        /// </summary>
        public static bool TryComputeRayAabbExitDistance(
            double ox,
            double oy,
            double oz,
            double dx,
            double dy,
            double dz,
            double minX,
            double minY,
            double minZ,
            double maxX,
            double maxY,
            double maxZ,
            out double exitDistance)
        {
            exitDistance = 0.0;
            double loX = Math.Min(minX, maxX);
            double hiX = Math.Max(minX, maxX);
            double loY = Math.Min(minY, maxY);
            double hiY = Math.Max(minY, maxY);
            double loZ = Math.Min(minZ, maxZ);
            double hiZ = Math.Max(minZ, maxZ);

            double tNear = double.NegativeInfinity;
            double tFar = double.PositiveInfinity;

            if (!ClipRaySlab(ox, dx, loX, hiX, ref tNear, ref tFar)
                || !ClipRaySlab(oy, dy, loY, hiY, ref tNear, ref tFar)
                || !ClipRaySlab(oz, dz, loZ, hiZ, ref tNear, ref tFar))
            {
                return false;
            }

            if (double.IsInfinity(tFar) || tFar < tNear || tFar <= 0.0)
            {
                return false;
            }

            exitDistance = Math.Max(0.0, tFar);
            return true;
        }

        public static double ComputePerspectiveCompensationScale(double distanceToEyeFeet, double pullFeet)
        {
            if (distanceToEyeFeet <= 1e-6)
            {
                return 1.0;
            }

            double ratio = (distanceToEyeFeet - Math.Max(0.0, pullFeet)) / distanceToEyeFeet;
            if (ratio < 0.05) return 0.05;
            if (ratio > 1.0) return 1.0;
            return ratio;
        }

        private static bool ClipRaySlab(double origin, double dir, double minVal, double maxVal, ref double tNear, ref double tFar)
        {
            if (Math.Abs(dir) < 1e-9)
            {
                return origin >= minVal - 1e-6 && origin <= maxVal + 1e-6;
            }

            double inv = 1.0 / dir;
            double t1 = (minVal - origin) * inv;
            double t2 = (maxVal - origin) * inv;
            double slabMin = Math.Min(t1, t2);
            double slabMax = Math.Max(t1, t2);
            if (slabMin > tNear) tNear = slabMin;
            if (slabMax < tFar) tFar = slabMax;
            return tFar >= tNear;
        }
    }
}
