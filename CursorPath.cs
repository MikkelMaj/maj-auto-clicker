using System;

namespace ClickRecorder
{
    internal sealed class CursorPath
    {
        private readonly NativeMouse.Point start;
        private readonly NativeMouse.Point end;
        private readonly double dx, dy;
        private readonly double firstBend, secondBend;

        internal double Length { get; private set; }

        internal CursorPath(NativeMouse.Point start, NativeMouse.Point end, Random variation)
        {
            this.start = start;
            this.end = end;
            dx = (double)end.X - start.X;
            dy = (double)end.Y - start.Y;
            Length = Math.Sqrt(dx * dx + dy * dy);
            if (variation != null)
            {
                double limit = Math.Min(6, Length * 0.06);
                firstBend = (variation.NextDouble() * 2 - 1) * limit;
                secondBend = (variation.NextDouble() * 2 - 1) * limit;
            }
        }

        internal NativeMouse.Point PointAt(double progress, bool vary, bool smooth = false)
        {
            if (progress <= 0 || Length == 0) return start;
            if (progress >= 1) return end;
            if (smooth) progress = progress * progress * (3 - 2 * progress);
            double offset = vary ? 3 * progress * (1 - progress) *
                ((1 - progress) * firstBend + progress * secondBend) : 0;
            return new NativeMouse.Point(
                Pixel(start.X + progress * dx - offset * dy / Length),
                Pixel(start.Y + progress * dy + offset * dx / Length));
        }

        private static int Pixel(double value)
        {
            return (int)Math.Round(Math.Max(int.MinValue, Math.Min(int.MaxValue, value)));
        }
    }
}
