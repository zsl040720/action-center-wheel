using System;
using System.Linq;
using System.Text;

namespace ActionCenterWheel
{
    internal static class ColdLayoutProbeTests
    {
        private const string Prefix = "Microsoft.QuickAction.";
        private static int count;

        private static int Main()
        {
            string[] ordered = { "Example3", "Example1", "Example5", "Example2", "Example4" };
            string[] sliders = { "ExampleSlider" };
            string valid = Layout(ordered, new string[0], sliders, "4", "1");
            string signature = ExpectValid("use the generated groups after preferences; preserve toggle order", valid, 4, ordered);
            Expect("signature includes columns, ordered toggles and optional sliders",
                signature == "4|" + string.Join(",", ordered.Select(id => Prefix + id)) + "|" + Prefix + sliders[0]);

            string noSlider = ExpectValid("an absent optional slider adds no tiles", Layout(ordered, new string[0], new string[0], "4", "1"), 4, ordered);
            Expect("adding a slider changes the signature without changing tiles", signature != noSlider);
            string otherColumns = ExpectValid("use the configured row width", Layout(ordered, new string[0], sliders, "3", "1"), 3, ordered);
            Expect("a different row width changes the signature", otherColumns != signature);
            string[] reversed = ordered.Reverse().ToArray();
            string otherOrder = ExpectValid("do not sort the tiles", Layout(reversed, new string[0], sliders, "4", "1"), 4, reversed);
            Expect("reordering the tiles changes the signature", otherOrder != signature);
            ExpectValid("braces and escaped quotes inside strings do not end the object", valid.Replace("\"Groups\":", "\"Description\":\"{\\\"}\\\\\",\"Groups\":"), 4, ordered);

            ExpectInvalid("nonempty flows are an unsupported layout", Record(Layout(ordered, new[] { "ExampleFlow" }, sliders, "4", "1")));
            ExpectInvalid("duplicate toggles cannot establish the visible order", Record(Layout(new[] { "A", "A" }, new string[0], sliders, "4", "1")));
            ExpectInvalid("duplicate sliders cannot establish a signature", Record(Layout(ordered, new string[0], new[] { "A", "A" }, "4", "1")));
            ExpectInvalid("a signature delimiter inside an ID is invalid", Record(Layout(new[] { "A|B" }, new string[0], sliders, "4", "1")));
            ExpectInvalid("an empty ID is invalid", Record(Layout(new[] { "" }, new string[0], sliders, "4", "1")));
            ExpectInvalid("an unexpected ID namespace is invalid", Record(valid.Replace(Prefix + "Example3", "Unexpected.Example3")));
            ExpectInvalid("two compact rows are unsupported", Record(Layout(ordered, new string[0], sliders, "4", "2")));
            ExpectInvalid("a string cannot stand in for a row width", Record(Layout(ordered, new string[0], sliders, "\"4\"", "1")));
            ExpectInvalid("single-column layouts are unsupported", Record(Layout(ordered, new string[0], sliders, "1", "1")));
            ExpectInvalid("a missing group cannot establish the native layout", Record("{\"IsResizable\":true,\"Groups\":[" + Group("Toggles", ordered, ",\"RowWidth\":4,\"MinRows\":1") + "]}"));
            ExpectInvalid("group names are part of the native format", Record(valid.Replace("\"Toggles\"", "\"Sliders\"")));
            ExpectInvalid("a non-resizable layout is unsupported", Record(valid.Replace("\"IsResizable\":true", "\"IsResizable\":false")));
            ExpectInvalid("a corrupt JSON field is rejected", Record(valid.Replace("\"MinRows\":1", "\"MinRows\":?")));
            ExpectInvalid("a truncated generated object is rejected", Record(valid.Substring(0, valid.Length - 1)));
            ExpectInvalid("preferences by themselves are not layout evidence", Record(""));

            byte[] wrongMagic = Record(valid);
            wrongMagic[1] ^= 0xff;
            ExpectInvalid("wrong native signature bytes are rejected even with valid JSON", wrongMagic);
            ExpectInvalid("short records are rejected", new byte[] { 0x43, 0x42 });
            ExpectInvalid("missing records are rejected", null);

            Console.WriteLine("Passed " + count + " cold layout probe cases.");
            return 0;
        }

        private static string Layout(string[] toggles, string[] flows, string[] sliders, string width, string minRows)
        {
            return "{\"IsResizable\":true,\"Groups\":[" +
                Group("Toggles", toggles, ",\"RowWidth\":" + width + ",\"MinRows\":" + minRows) + "," +
                Group("Flows", flows, "") + "," + Group("Sliders", sliders, "") + "]}";
        }

        private static string Group(string name, string[] ids, string extra)
        {
            return "{\"Name\":\"" + name + "\",\"QuickActions\":[" +
                string.Join(",", ids.Select(id => "{\"FriendlyName\":\"" + Prefix + id + "\"}")) + "]" + extra + "}";
        }

        private static byte[] Record(string generated)
        {
            byte[] header = { 0x43, 0x42, 0x01, 0x00, 0x03, 0x80, 0x01, 0x00 };
            byte[] preferences = Encoding.Unicode.GetBytes("{\"Preferences\":[{\"FriendlyName\":\"" + Prefix +
                "Unavailable\"},{\"FriendlyName\":\"" + Prefix + "PreferredButHidden\"}]}");
            byte[] binarySeparator = { 0x00, 0x00, 0xa1, 0x03 };
            byte[] trailer = { 0x00, 0x00, 0xff, 0x00 };
            return header.Concat(preferences).Concat(binarySeparator).Concat(Encoding.Unicode.GetBytes(generated)).Concat(trailer).ToArray();
        }

        private static string ExpectValid(string scenario, string json, int width, string[] ordered)
        {
            string[] tiles;
            int columns;
            string signature;
            Expect(scenario, ColdLayoutProbe.TryParseLayout(Record(json), out tiles, out columns, out signature) &&
                columns == width && tiles.SequenceEqual(ordered.Select(id => Prefix + id)) && !string.IsNullOrEmpty(signature));
            return signature;
        }

        private static void ExpectInvalid(string scenario, byte[] record)
        {
            string[] tiles;
            int columns;
            string signature;
            Expect(scenario, !ColdLayoutProbe.TryParseLayout(record, out tiles, out columns, out signature) &&
                columns == 0 && signature == null);
        }

        private static void Expect(string scenario, bool passed)
        {
            if (!passed) throw new InvalidOperationException(scenario);
            count++;
        }
    }
}
