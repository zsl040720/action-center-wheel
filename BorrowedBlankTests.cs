using System;
using System.Windows;

namespace ActionCenterWheel
{
    internal static class BorrowedBlankTests
    {
        private static int _count;

        private static int Main()
        {
            var panel = new Rect(1520, 24, 400, 1016);
            var emptyList = BorrowedBlank.Compute(panel, 940, 720, panel.Top);
            Expect("borrow only the difference between quick action tops", emptyList == new Rect(1520, 720, 400, 220));
            Expect("notifications and group controls carve out the occupied part",
                BorrowedBlank.Compute(panel, 940, 720, 815) == new Rect(1520, 815, 400, 125));
            Expect("notification content above expanded top is irrelevant",
                BorrowedBlank.Compute(panel, 940, 720, 700) == emptyList);
            Expect("panel clips both vertical ends",
                BorrowedBlank.Compute(panel, 1200, 0, panel.Top) == panel);
            Expect("scrolling or unverified content cannot create a zone",
                BorrowedBlank.Compute(panel, 940, 720, null).IsEmpty);
            Expect("unverified expanded top cannot create a zone",
                BorrowedBlank.Compute(panel, 940, null, panel.Top).IsEmpty);
            Expect("reversed quick action positions cannot create a zone",
                BorrowedBlank.Compute(panel, 720, 940, panel.Top).IsEmpty);
            Expect("content exactly at the collapsed top leaves no blank",
                BorrowedBlank.Compute(panel, 940, 720, 940).IsEmpty);
            Expect("content below the collapsed top leaves no blank",
                BorrowedBlank.Compute(panel, 940, 720, 975).IsEmpty);
            Expect("collapsed top above the panel leaves no blank",
                BorrowedBlank.Compute(panel, 10, 0, panel.Top).IsEmpty);
            Expect("expanded top below the panel leaves no blank",
                BorrowedBlank.Compute(panel, 1200, 1100, panel.Top).IsEmpty);

            Expect("empty panel is rejected", BorrowedBlank.Compute(Rect.Empty, 940, 720, panel.Top).IsEmpty);
            Expect("zero-width panel is rejected", BorrowedBlank.Compute(new Rect(1520, 24, 0, 1016), 940, 720, panel.Top).IsEmpty);
            Expect("NaN panel coordinate is rejected",
                BorrowedBlank.Compute(new Rect(double.NaN, 24, 400, 1016), 940, 720, panel.Top).IsEmpty);
            Expect("overflowing panel edge is rejected",
                BorrowedBlank.Compute(new Rect(double.MaxValue, 24, double.MaxValue, 1016), 940, 720, panel.Top).IsEmpty);
            Expect("non-finite collapsed top is rejected", BorrowedBlank.Compute(panel, double.PositiveInfinity, 720, panel.Top).IsEmpty);
            Expect("non-finite expanded top is rejected", BorrowedBlank.Compute(panel, 940, double.NegativeInfinity, panel.Top).IsEmpty);
            Expect("non-finite occupied bottom is rejected", BorrowedBlank.Compute(panel, 940, 720, double.NaN).IsEmpty);

            Expect("top and left edges are included", BorrowedBlank.Contains(emptyList, 1520, 720));
            Expect("last interior pixel is included", BorrowedBlank.Contains(emptyList, 1919, 939));
            Expect("point immediately left is excluded", !BorrowedBlank.Contains(emptyList, 1519, 720));
            Expect("point immediately above is excluded", !BorrowedBlank.Contains(emptyList, 1520, 719));
            Expect("right edge is excluded", !BorrowedBlank.Contains(emptyList, 1920, 720));
            Expect("bottom edge is excluded", !BorrowedBlank.Contains(emptyList, 1520, 940));
            Expect("empty region contains no point", !BorrowedBlank.Contains(Rect.Empty, 0, 0));
            Expect("invalid region contains no point", !BorrowedBlank.Contains(new Rect(0, 0, double.PositiveInfinity, 10), 0, 0));

            var otherMonitor = new Rect(-1900.25, -500.5, 405.5, 500);
            var fraction = BorrowedBlank.Compute(otherMonitor, -50.25, -121.25, -90.5);
            Expect("fractional screen coordinates after DPI scaling are preserved",
                fraction == new Rect(-1900.25, -90.5, 405.5, 40.25));
            Expect("fractional left edge uses actual point coordinates", !BorrowedBlank.Contains(fraction, -1901, -90));
            Expect("fractional top edge uses actual point coordinates", !BorrowedBlank.Contains(fraction, -1900, -91));
            Expect("negative coordinates inside the zone are included", BorrowedBlank.Contains(fraction, -1900, -90));
            Expect("last pixels before fractional right and bottom edges are included", BorrowedBlank.Contains(fraction, -1495, -51));
            Expect("first pixel after fractional right edge is excluded", !BorrowedBlank.Contains(fraction, -1494, -51));
            Expect("first pixel after fractional bottom edge is excluded", !BorrowedBlank.Contains(fraction, -1900, -50));

            var crossingZero = BorrowedBlank.Compute(new Rect(-400, -200, 400, 500), 100, -156.1, -200);
            Expect("mixed-sign fractional height does not add an edge pixel", !BorrowedBlank.Contains(crossingZero, -1, 100));
            Expect("last allowed pixel survives mixed-sign rounding", BorrowedBlank.Contains(crossingZero, -1, 99));

            Console.WriteLine("Passed {0} borrowed blank checks.", _count);
            return 0;
        }

        private static void Expect(string name, bool condition)
        {
            if (!condition)
                throw new InvalidOperationException(name);
            _count++;
        }
    }
}
