using System;
using System.Collections.Generic;
using System.Security;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using Microsoft.Win32;

namespace ActionCenterWheel
{
    // Match the shell's configured tile order with the live compact row.
    internal sealed class ColdLayoutProbe
    {
        private const string LayoutPath = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.controlcenter.uistate\windows.data.controlcenter.uistate";
        private static readonly Condition WrapperSelector =
            new PropertyCondition(AutomationElement.AutomationIdProperty, "ScrollWrapper");
        private AutomationElement grid;
        private double? result;
        private string lastSignature;
        private int lastCheck;
        private double lastTop;

        internal void Reset()
        {
            grid = null;
            lastCheck = 0;
            lastSignature = null;
            result = null;
        }

        internal double? Estimate(AutomationElement root, double collapsedTop, bool refresh)
        {
            string[] ids;
            string signature;
            int columns;
            if (!ReadConfiguration(out ids, out columns, out signature)) { Reset(); return null; }
            int now = Environment.TickCount;
            if (!refresh && lastCheck != 0 && unchecked(now - lastCheck) < 250 &&
                lastTop == collapsedTop && signature == lastSignature) return result;
            lastCheck = now;
            lastTop = collapsedTop;
            lastSignature = signature;
            result = null;
            try
            {
                if (grid == null)
                {
                    AutomationElement wrapper = root.FindFirst(TreeScope.Children, WrapperSelector);
                    if (wrapper != null)
                        foreach (AutomationElement entry in RawChildren(wrapper))
                            if (entry.Current.ClassName == "GridView" && entry.Current.ControlType == ControlType.List)
                            { grid = entry; break; }
                }
                if (grid == null || grid.Current.IsOffscreen) return null;
                Rect gridBox = grid.Current.BoundingRectangle;
                var row = new List<Rect>();
                foreach (AutomationElement tile in RawChildren(grid))
                {
                    if (tile.Current.ClassName != "GridViewItem" || tile.Current.ControlType != ControlType.ListItem)
                        continue;
                    if (tile.Current.IsOffscreen || row.Count >= ids.Length) return null;
                    bool matchingButton = false;
                    foreach (AutomationElement button in RawChildren(tile))
                        if (button.Current.ControlType == ControlType.Button &&
                            button.Current.AutomationId == ids[row.Count] && !button.Current.IsOffscreen)
                        { matchingButton = true; break; }
                    if (!matchingButton) return null;
                    row.Add(tile.Current.BoundingRectangle);
                }
                if (gridBox.IsEmpty || gridBox.Top < collapsedTop || row.Count != columns ||
                    Math.Abs(row[0].Left - gridBox.Left) > 1 ||
                    Math.Abs(row[row.Count - 1].Right - gridBox.Right) > 1)
                    return null; // A partially exposed row cannot establish the column count.
                double? top = ColdLayoutGeometry.ExpandedTop(collapsedTop, ids.Length, row, gridBox.Height);
                // Leave one pixel of leeway for the button row's native rounding.
                result = top.HasValue && top.Value + 1 < collapsedTop ? top.Value + 1 : (double?)null;
                return result;
            }
            catch (ElementNotAvailableException)
            {
                Reset();
                return null;
            }
        }

        private static IEnumerable<AutomationElement> RawChildren(AutomationElement parent)
        {
            var walker = TreeWalker.RawViewWalker;
            AutomationElement child = walker.GetFirstChild(parent);
            for (int remaining = 40; child != null && remaining > 0; remaining--)
            {
                yield return child;
                child = walker.GetNextSibling(child);
            }
        }

        internal static string CurrentSignature()
        {
            string[] ignored;
            int columns;
            string signature;
            return ReadConfiguration(out ignored, out columns, out signature) ? signature : null;
        }
        private static bool ReadConfiguration(out string[] tiles, out int columns, out string signature)
        {
            tiles = null;
            columns = 0;
            signature = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(LayoutPath, false))
                {
                    return key != null && TryParseLayout(key.GetValue("Data") as byte[], out tiles, out columns, out signature);
                }
            }
            catch (SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.IO.IOException) { return false; }
        }

        internal static bool TryParseLayout(byte[] data, out string[] tiles, out int columns, out string signature)
        {
            tiles = null;
            columns = 0;
            signature = null;
            if (data == null || data.Length < 8 || data.Length > 131072 || data[0] != 0x43 || data[1] != 0x42) return false;
            // CloudStore also records a preference list with unavailable tiles. Only the
            // generated Groups object contains the shell's currently usable quick actions.
            string text = Encoding.Unicode.GetString(data);
            const string marker = "{\"IsResizable\":";
            int start = text.IndexOf(marker, StringComparison.Ordinal);
            int end = FindObjectEnd(text, start);
            if (end < 0) return false;
            Dictionary<string, object> layout;
            try
            {
                var reader = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 12 };
                layout = reader.DeserializeObject(text.Substring(start, end - start + 1)) as Dictionary<string, object>;
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            var groups = Property(layout, "Groups") as object[];
            if (!Equals(Property(layout, "IsResizable"), true) || groups == null || groups.Length != 3)
                return false;
            var toggles = groups[0] as Dictionary<string, object>;
            var flows = groups[1] as Dictionary<string, object>;
            var sliders = groups[2] as Dictionary<string, object>;
            var width = Property(toggles, "RowWidth");
            if (!(width is int) || (int)width < 2 || (int)width > 8 ||
                !Equals(Property(toggles, "MinRows"), 1)) return false;
            string[] flowIds, sliderIds;
            if (!ReadGroup(toggles, "Toggles", out tiles) || !ReadGroup(flows, "Flows", out flowIds) ||
                flowIds.Length != 0 || !ReadGroup(sliders, "Sliders", out sliderIds)) return false;
            columns = (int)width;
            signature = columns + "|" + string.Join(",", tiles) + "|" + string.Join(",", sliderIds);
            return true;
        }

        private static object Property(Dictionary<string, object> source, string key)
        {
            object value;
            return source != null && source.TryGetValue(key, out value) ? value : null;
        }

        private static bool ReadGroup(Dictionary<string, object> group, string name, out string[] ids)
        {
            ids = null;
            var items = Property(group, "QuickActions") as object[];
            if (!Equals(Property(group, "Name"), name) || items == null || items.Length > ColdLayoutGeometry.MaxTiles)
                return false;
            var unique = new HashSet<string>(StringComparer.Ordinal);
            var ordered = new string[items.Length];
            for (int index = 0; index < items.Length; index++)
            {
                var id = Property(items[index] as Dictionary<string, object>, "FriendlyName") as string;
                if (string.IsNullOrEmpty(id) || id.Length > 120 ||
                    !id.StartsWith("Microsoft.QuickAction.", StringComparison.Ordinal) ||
                    id.Length == "Microsoft.QuickAction.".Length || id.IndexOfAny(new[] { ',', '|' }) >= 0 || !unique.Add(id))
                    return false;
                ordered[index] = id;
            }
            ids = ordered;
            return true;
        }

        private static int FindObjectEnd(string text, int start)
        {
            if (start < 0) return -1;
            int depth = 0;
            bool quoted = false;
            for (int index = start; index < text.Length; index++)
            {
                char ch = text[index];
                if (quoted && ch == (char)92) { index++; continue; }
                if (ch == '"') { quoted = !quoted; continue; }
                if (quoted) continue;
                if (ch == '{') depth++;
                if (ch == '}' && --depth == 0) return index;
            }
            return -1;
        }
    }
}
