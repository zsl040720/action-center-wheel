using System;
using System.Collections.Generic;
using System.Windows;

namespace ActionCenterWheel
{
    internal static class ColdLayoutGeometry
    {
        private const double PixelTolerance = 1.0;
        // Bound the fallback if the provider mistakenly includes non-tile elements.
        internal const int MaxTiles = 32;

        internal static double? ExpandedTop(double collapsedTop, int totalTiles, IReadOnlyList<Rect> compactRow, double measuredPitch)
        {
            if (!Finite(collapsedTop) || !Finite(measuredPitch) || compactRow == null || totalTiles > MaxTiles)
                return null;

            int columns = compactRow.Count;
            if (columns < 2 || totalTiles <= columns) return null;

            Rect previous = compactRow[0];
            if (!ValidTile(previous)) return null;

            double minTop = previous.Top, maxTop = previous.Top;
            double minWidth = previous.Width, maxWidth = previous.Width;
            double minHeight = previous.Height, maxHeight = previous.Height;
            double minGap = double.PositiveInfinity, maxGap = 0;
            for (int i = 1; i < columns; i++)
            {
                Rect tile = compactRow[i];
                if (!ValidTile(tile)) return null;

                double gap = tile.Left - previous.Right;
                if (!Finite(gap) || gap <= 0) return null;

                minTop = Math.Min(minTop, tile.Top);
                maxTop = Math.Max(maxTop, tile.Top);
                minWidth = Math.Min(minWidth, tile.Width);
                maxWidth = Math.Max(maxWidth, tile.Width);
                minHeight = Math.Min(minHeight, tile.Height);
                maxHeight = Math.Max(maxHeight, tile.Height);
                minGap = Math.Min(minGap, gap);
                maxGap = Math.Max(maxGap, gap);
                previous = tile;
            }

            if (maxTop - minTop > PixelTolerance || maxWidth - minWidth > PixelTolerance ||
                maxHeight - minHeight > PixelTolerance || maxGap - minGap > PixelTolerance ||
                maxGap >= minWidth || measuredPitch < maxHeight || measuredPitch - minHeight >= minHeight)
                return null;

            // The compact native grid height is one row's pitch. A partial final
            // row occupies one full pitch; optional controls are not counted here.
            int extraRows = (totalTiles - 1) / columns;
            double expandedTop = collapsedTop - extraRows * measuredPitch;
            return Finite(expandedTop) && expandedTop < collapsedTop ? (double?)expandedTop : null;
        }

        private static bool ValidTile(Rect tile)
        {
            return !tile.IsEmpty && Finite(tile.Left) && Finite(tile.Top) &&
                tile.Width > 0 && tile.Height > 0 && Finite(tile.Right) && Finite(tile.Bottom) &&
                tile.Right > tile.Left && tile.Bottom > tile.Top;
        }

        private static bool Finite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
