using System;
using System.Windows;

namespace ActionCenterWheel
{
    internal static class ColdLayoutGeometryTests
    {
        private static int count;

        private static int Main()
        {
            var compact = new[] { new Rect(1530, 970, 88, 96), new Rect(1622, 970, 88, 96),
                new Rect(1714, 970, 88, 96), new Rect(1806, 970, 88, 96) };
            Expect("use the measured pitch rather than the horizontal gap", 838, 940, 102, 5, compact);
            Expect("a full second row has the same pitch", 838, 940, 102, 8, compact);
            Expect("a partial third row needs two pitches", 736, 940, 102, 9, compact);
            Expect("a full fourth row needs three pitches", 634, 940, 102, 16, compact);
            Expect("equal tile height and native pitch is usable", 844, 940, 96, 5, compact);
            var native = new[] { new Rect(1990, 1278, 132, 96), new Rect(2128, 1278, 132, 96),
                new Rect(2266, 1278, 132, 96), new Rect(2404, 1278, 132, 96) };
            Expect("native 15-tile capture counts rows without the separate brightness control", 894, 1200, 102, 15, native);
            Expect("no extra row cannot establish a borrowed region", null, 940, 102, 4, compact);
            Expect("count smaller than the measured row is inconsistent", null, 940, 102, 3, compact);
            Expect("a negative count is inconsistent", null, 940, 102, -1, compact);
            Expect("an excessive count is unsupported", null, 940, 102, ColdLayoutGeometry.MaxTiles + 1, compact);
            Expect("an overflowing raw count is unsupported", null, 940, 102, int.MaxValue, compact);
            Expect("no row cannot estimate pitch", null, 940, 102, 5, null);
            Expect("an empty row cannot estimate pitch", null, 940, 102, 5, new Rect[0]);
            Expect("a single rectangle cannot validate a row", null, 940, 102, 5, new[] { compact[0] });

            var scaled = new[] { new Rect(-1800.5, -22.5, 110.25, 62.75),
                new Rect(-1684.75, -22.5, 110.25, 62.75) };
            Expect("negative coordinates and DPI preserve fractional pixels", -189.75, -50.25, 69.75, 5, scaled);
            Expect("rounding within one pixel is usable", 838, 940, 102, 5, new[] {
                new Rect(1530, 970, 88, 96), new Rect(1622, 971, 89, 95), new Rect(1716, 970, 88, 96) });
            Expect("a second row cannot be used as part of the compact row", null, 940, 102, 5, new[] {
                compact[0], new Rect(1622, 1072, 88, 96) });
            Expect("tile widths must agree within one pixel", null, 940, 102, 5, new[] {
                compact[0], new Rect(1622, 970, 89.25, 96) });
            Expect("tile heights must agree within one pixel", null, 940, 102, 5, new[] {
                compact[0], new Rect(1622, 970, 88, 97.25) });
            Expect("all tile tops must agree within one pixel", null, 940, 102, 5, new[] {
                compact[0], new Rect(1622, 969.25, 88, 96), new Rect(1714, 970.75, 88, 96) });
            Expect("different gaps are rejected", null, 940, 102, 5, new[] {
                compact[0], compact[1], new Rect(1715.25, 970, 88, 96) });
            Expect("a large gap could be a missing tile", null, 940, 102, 5, new[] { compact[0], compact[2] });
            Expect("a touching tile is unsupported", null, 940, 102, 5, new[] {
                compact[0], new Rect(1618, 970, 88, 96) });
            Expect("overlapping tiles are unsupported", null, 940, 102, 5, new[] {
                compact[0], new Rect(1617.5, 970, 88, 96) });
            Expect("a reversed row is rejected", null, 940, 102, 5, new[] { compact[1], compact[0] });
            Expect("an empty tile is rejected", null, 940, 102, 5, new[] { compact[0], Rect.Empty });
            Expect("a zero-height tile is rejected", null, 940, 102, 5, new[] {
                compact[0], new Rect(1622, 970, 88, 0) });
            Expect("non-finite tile geometry is rejected", null, 940, 102, 5, new[] {
                compact[0], new Rect(1622, double.NaN, 88, 96) });
            Expect("overflowing tile edges are rejected", null, 940, 102, 5, new[] {
                compact[0], new Rect(1622, double.MaxValue, 88, double.MaxValue) });
            Expect("native pitch must fit the full tile", null, 940, 95, 5, compact);
            Expect("native pitch cannot fit two full tiles", null, 940, 192, 5, compact);
            Expect("non-finite native pitch is rejected", null, 940, double.NaN, 5, compact);
            Expect("non-finite collapsed top is rejected", null, double.PositiveInfinity, 102, 5, compact);
            Expect("collapsed top must change at the representable precision", null, -double.MaxValue, 102, 5, compact);
            var enormous = new[] { new Rect(0, 0, 5e306, 5e306), new Rect(6e306, 0, 5e306, 5e306) };
            Expect("an overflowing difference cannot create a rectangle", null, -double.MaxValue, 6e306, 5, enormous);

            Console.WriteLine("Passed " + count + " cold layout geometry cases.");
            return 0;
        }

        private static void Expect(string scenario, double? expected, double collapsedTop, double pitch, int tiles, Rect[] row)
        {
            double? actual = ColdLayoutGeometry.ExpandedTop(collapsedTop, tiles, row, pitch);
            if (actual != expected)
                throw new InvalidOperationException(scenario + ": expected " + expected + ", got " + actual);
            count++;
        }
    }
}
