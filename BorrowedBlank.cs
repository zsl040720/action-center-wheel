using System;
using System.Windows;

namespace ActionCenterWheel
{
    internal static class BorrowedBlank
    {
        internal static Rect Compute(Rect panel, double collapsedTop, double? expandedTop, double? occupiedBottom)
        {
            if (!HasArea(panel) || !IsFinite(collapsedTop) || !expandedTop.HasValue
                || !IsFinite(expandedTop.Value) || !occupiedBottom.HasValue || !IsFinite(occupiedBottom.Value))
                return Rect.Empty;

            // All coordinates are physical screen coordinates in the same snapshot.
            double top = Math.Max(panel.Top, Math.Max(expandedTop.Value, occupiedBottom.Value));
            double bottom = Math.Min(panel.Bottom, collapsedTop);
            if (bottom <= top)
                return Rect.Empty;

            var bounds = new Rect(panel.Left, top, panel.Width, bottom - top);
            // Rect stores height, so rounding while reconstructing Bottom can add an edge pixel.
            if (bounds.Bottom > bottom)
                bounds.Height = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(bounds.Height) - 1);
            return HasArea(bounds) ? bounds : Rect.Empty;
        }

        internal static bool Contains(Rect bounds, int x, int y)
        {
            // WPF Rect.Contains includes its right and bottom edges.
            return HasArea(bounds) && x >= bounds.Left && x < bounds.Right
                && y >= bounds.Top && y < bounds.Bottom;
        }

        private static bool HasArea(Rect bounds)
        {
            return !bounds.IsEmpty && IsFinite(bounds.Left) && IsFinite(bounds.Top)
                && IsFinite(bounds.Right) && IsFinite(bounds.Bottom)
                && bounds.Right > bounds.Left && bounds.Bottom > bounds.Top;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
