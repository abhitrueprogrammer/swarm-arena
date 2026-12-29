using System;
using System.Windows;
using System.Windows.Media;
using Arena.Contracts;

namespace Arena.Desktop.Controls
{
    public partial class ArenaGridCanvas
    {
        private const double IconHalfSizeRatio = 0.34;

        private static void DrawPowerUp(DrawingContext dc, Rect tileRect, PowerUpSnapshot powerup)
        {
            switch (powerup.Type)
            {
                case PowerUpType.RepairKit:
                    DrawCross(dc, _repairKitBrush, tileRect);
                    break;
                case PowerUpType.WhirlwindBlade:
                    DrawDiamond(dc, null, _whirlwindPen, tileRect);
                    DrawX(dc, _whirlwindPen, tileRect, scale: 0.55);
                    break;
                case PowerUpType.PiercingLance:
                    DrawSpear(dc, _piercingLancePen, tileRect);
                    break;
                case PowerUpType.ReflectShield:
                    DrawHexagon(dc, null, _reflectShieldPen, tileRect);
                    break;
                case PowerUpType.ShockwaveCore:
                    DrawShockwave(dc, _shockwaveBrush, _shockwavePen, tileRect, powerup.ArmingTicksRemaining);
                    break;
            }
        }

        private void DrawShockwaveDangerZone(DrawingContext dc, PowerUpSnapshot powerup)
        {
            int radius = GameRules.ShockwaveRadius;
            double zoneSize = (2 * radius + 1) * _layout.Tile;
            var origin = TileRect(powerup.X - radius, powerup.Y - radius);
            var dangerRect = new Rect(origin.X, origin.Y, zoneSize, zoneSize);

            bool isArming = powerup.ArmingTicksRemaining > 0;
            dc.DrawRectangle(
                isArming ? _shockwaveDangerFillBrush : _shockwaveArmedDangerFillBrush,
                isArming ? _shockwaveDangerPen : _shockwaveArmedDangerPen,
                dangerRect);
        }

        private static void DrawCross(DrawingContext dc, Brush brush, Rect tileRect)
        {
            double centerX = tileRect.X + tileRect.Width / 2;
            double centerY = tileRect.Y + tileRect.Height / 2;
            double halfSize = tileRect.Width * IconHalfSizeRatio;
            double armThickness = Math.Max(2, tileRect.Width * 0.18);

            dc.DrawRectangle(brush, null, new Rect(centerX - armThickness / 2, centerY - halfSize, armThickness, halfSize * 2));
            dc.DrawRectangle(brush, null, new Rect(centerX - halfSize, centerY - armThickness / 2, halfSize * 2, armThickness));
        }

        private static void DrawDiamond(DrawingContext dc, Brush? brush, Pen? pen, Rect tileRect)
        {
            double centerX = tileRect.X + tileRect.Width / 2;
            double centerY = tileRect.Y + tileRect.Height / 2;
            double halfSize = tileRect.Width * IconHalfSizeRatio;

            var diamond = BuildPolygon(
                isFilled: brush is not null,
                isClosed: true,
                new Point(centerX, centerY - halfSize), // top
                new Point(centerX + halfSize, centerY), // right
                new Point(centerX, centerY + halfSize), // bottom
                new Point(centerX - halfSize, centerY)); // left

            dc.DrawGeometry(brush, pen, diamond);
        }

        private static void DrawX(DrawingContext dc, Pen pen, Rect tileRect, double scale = 1.0)
        {
            double centerX = tileRect.X + tileRect.Width / 2;
            double centerY = tileRect.Y + tileRect.Height / 2;
            double halfSize = tileRect.Width * IconHalfSizeRatio * scale;

            dc.DrawLine(pen, new Point(centerX - halfSize, centerY - halfSize), new Point(centerX + halfSize, centerY + halfSize));
            dc.DrawLine(pen, new Point(centerX + halfSize, centerY - halfSize), new Point(centerX - halfSize, centerY + halfSize));
        }

        private static void DrawSpear(DrawingContext dc, Pen pen, Rect tileRect)
        {
            double centerX = tileRect.X + tileRect.Width / 2;
            double centerY = tileRect.Y + tileRect.Height / 2;
            double halfSize = tileRect.Width * IconHalfSizeRatio;

            // Vertical shaft
            dc.DrawLine(pen, new Point(centerX, centerY - halfSize * 0.9), new Point(centerX, centerY + halfSize));

            // Pointed spearhead (open chevron)
            var spearHead = BuildPolygon(
                isFilled: false,
                isClosed: false,
                new Point(centerX - halfSize * 0.75, centerY - halfSize * 0.15),
                new Point(centerX, centerY - halfSize),
                new Point(centerX + halfSize * 0.75, centerY - halfSize * 0.15));

            dc.DrawGeometry(null, pen, spearHead);
        }

        private static void DrawHexagon(DrawingContext dc, Brush? brush, Pen? pen, Rect tileRect)
        {
            double centerX = tileRect.X + tileRect.Width / 2;
            double centerY = tileRect.Y + tileRect.Height / 2;
            double halfSize = tileRect.Width * IconHalfSizeRatio;

            var points = new Point[6];
            for (int i = 0; i < 6; i++)
            {
                double angle = Math.PI / 3 * i - Math.PI / 2; // 60° steps, starting at top (12 o'clock)
                points[i] = new Point(
                    centerX + Math.Cos(angle) * halfSize,
                    centerY + Math.Sin(angle) * halfSize);
            }

            var hexagon = BuildPolygon(isFilled: brush is not null, isClosed: true, points);
            dc.DrawGeometry(brush, pen, hexagon);
        }

        private static void DrawShockwave(
            DrawingContext dc, Brush brush, Pen pen, Rect tileRect, int armingTicksRemaining)
        {
            double centerX = tileRect.X + tileRect.Width / 2;
            double centerY = tileRect.Y + tileRect.Height / 2;
            var center = new Point(centerX, centerY);

            double armingRatio = armingTicksRemaining / (double)GameRules.ShockwaveArmingTicks;
            double pulse = armingRatio > 0 ? 0.5 + 0.5 * Math.Sin((1 - armingRatio) * Math.PI * 6) : 0;

            double outerRadius = tileRect.Width * (armingRatio > 0 ? 0.25 + 0.09 * pulse : IconHalfSizeRatio);
            double innerRadius = tileRect.Width * (armingRatio > 0 ? 0.12 + 0.04 * (1 - pulse) : IconHalfSizeRatio * 0.5);
            double dotRadius = Math.Max(1.5, tileRect.Width * 0.06);

            dc.DrawEllipse(null, pen, center, outerRadius, outerRadius);
            dc.DrawEllipse(null, pen, center, innerRadius, innerRadius);
            dc.DrawEllipse(brush, null, center, dotRadius, dotRadius);
        }

        private static void DrawBuffRing(DrawingContext dc, Rect tileRect, ActiveBuff buff)
        {
            var pen = RingPenForBuff(buff.Type);
            if (pen is null) return;

            double fraction = buff.TicksRemaining / (double)GameRules.TimedBuffDurationTicks;
            if (fraction <= 0) return;

            double radius = Math.Min(tileRect.Width, tileRect.Height) / 2 - pen.Thickness / 2;
            if (radius <= 0) return;

            var center = new Point(tileRect.X + tileRect.Width / 2, tileRect.Y + tileRect.Height / 2);

            // Full circle edge case: ArcTo draws nothing when start == end
            if (fraction >= 0.999)
            {
                dc.DrawEllipse(null, pen, center, radius, radius);
                return;
            }

            double startAngle = -Math.PI / 2;                // 12 o'clock
            double endAngle = startAngle + fraction * Math.PI * 2;
            var start = new Point(center.X + Math.Cos(startAngle) * radius, center.Y + Math.Sin(startAngle) * radius);
            var end = new Point(center.X + Math.Cos(endAngle) * radius, center.Y + Math.Sin(endAngle) * radius);

            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(start, isFilled: false, isClosed: false);
                context.ArcTo(
                    end,
                    new Size(radius, radius),
                    rotationAngle: 0,
                    isLargeArc: fraction > 0.5,
                    sweepDirection: SweepDirection.Clockwise,
                    isStroked: true,
                    isSmoothJoin: false);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }

        private static StreamGeometry BuildPolygon(bool isFilled, bool isClosed, params Point[] points)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(points[0], isFilled, isClosed);
                for (int i = 1; i < points.Length; i++)
                    context.LineTo(points[i], isStroked: true, isSmoothJoin: false);
            }
            geometry.Freeze();
            return geometry;
        }
    }
}
