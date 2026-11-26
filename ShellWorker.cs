using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace ActionCenterWheel
{
    // UI Automation can block on the system panel. Keep it off the mouse hook thread.
    internal sealed class ShellWorker : IDisposable
    {
        private readonly GesturePolicy policy = new GesturePolicy();
        private readonly ConcurrentQueue<Request> requests = new ConcurrentQueue<Request>();
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly Thread worker;
        private readonly PanelBlankArea blankArea = new PanelBlankArea();
        private volatile bool stopping;
        private volatile Layout layout;
        private int togglePending;
        private GestureZone lastZone;
        private IntPtr lastZoneHost;

        // These fields are confined to the UI Automation thread.
        private IntPtr host, lastCheckedHost;
        private uint lastCheckedPid;
        private bool lastCheckedIsShell;
        private AutomationElement root, button, slider, brightnessTile;
        private int sliderSearch;
        private bool lastExpanded, settling, settleTarget;
        private int settleStart;

        internal ShellWorker()
        {
            worker = new Thread(Run) { IsBackground = true, Name = "Action Center UI Automation" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        internal void ObservePointer(int x, int y)
        {
            Layout active = layout;
            TrackZone(active, active == null ? GestureZone.None : active.ZoneAt(x, y));
        }

        internal bool TryHandleWheel(int x, int y, int delta)
        {
            Layout active = layout;
            if (stopping || active == null || Age(active.Stamp) > 350)
            {
                TrackZone(null, GestureZone.None);
                return false;
            }
            GestureZone zone = active.ZoneAt(x, y);
            if (zone == GestureZone.None || ShellWindow.Foreground != active.Host || ShellWindow.At(x, y) != active.Host)
            {
                TrackZone(null, GestureZone.None);
                return false;
            }
            TrackZone(active, zone);
            if (Interlocked.CompareExchange(ref togglePending, 0, 0) != 0 && zone != GestureZone.Brightness)
                return false;
            WheelDecision decision = policy.Decide(zone, active.Expanded, delta);
            if (!decision.ConsumesWheel) return false;
            bool adjust = decision.Action == WheelAction.Brightness;
            if (!adjust && Interlocked.CompareExchange(ref togglePending, 1, 0) != 0) return false;
            if (!adjust || decision.BrightnessDelta != 0)
            {
                requests.Enqueue(new Request(active.Host, x, y, decision));
                wake.Set();
            }
            return true;
        }

        private void TrackZone(Layout active, GestureZone zone)
        {
            IntPtr window = active == null || zone == GestureZone.None ? IntPtr.Zero : active.Host;
            if (zone == lastZone && window == lastZoneHost) return;
            policy.Reset();
            lastZone = zone;
            lastZoneHost = window;
        }

        private void Run()
        {
            try
            {
                while (!stopping)
                {
                    try
                    {
                        Request request;
                        while (!stopping && requests.TryDequeue(out request))
                        {
                            try { Perform(request); }
                            catch (Exception ex)
                            {
                                if (!Recoverable(ex)) throw;
                                Forget();
                                if (request.Decision.Action != WheelAction.Brightness) FinishToggle();
                            }
                        }
                        if (stopping) return;
                        Layout next = Capture();
                        Layout previous = layout;
                        layout = next;
                        if (settling && (next == null || previous == null || previous.Host != next.Host ||
                            (next.Expanded == settleTarget && Age(settleStart) >= 130) ||
                            Age(settleStart) > 500)) FinishToggle();
                    }
                    catch (Exception ex)
                    {
                        if (!Recoverable(ex)) throw;
                        Forget();
                        if (settling && Age(settleStart) > 500) FinishToggle();
                    }
                    if (!stopping) wake.WaitOne(65);
                }
            }
            finally
            {
                layout = null;
                wake.Dispose();
            }
        }

        private bool IsShell(IntPtr candidate)
        {
            if (candidate == IntPtr.Zero) return false;
            uint pid = ShellWindow.Pid(candidate);
            if (candidate != lastCheckedHost || pid != lastCheckedPid)
            {
                lastCheckedHost = candidate;
                lastCheckedPid = pid;
                lastCheckedIsShell = ShellWindow.IsHost(candidate, pid);
            }
            return lastCheckedIsShell && ShellWindow.IsActionCenter(candidate);
        }

        private Layout Capture()
        {
            IntPtr candidate = ShellWindow.Foreground;
            Rect bounds = IsShell(candidate) ? ShellWindow.Bounds(candidate) : Rect.Empty;
            if (bounds.IsEmpty)
            {
                if (host != IntPtr.Zero) Forget();
                return null;
            }
            if (host != candidate || root == null)
            {
                Forget();
                root = AutomationElement.FromHandle(candidate);
                host = candidate;
                if (root == null) return null;
            }

            bool expanded;
            Rect toggleBox;
            if (!TryReadToggle(button, out expanded, out toggleBox))
            {
                button = root.FindFirst(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "ExpandCollapseButton"),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new PropertyCondition(AutomationElement.IsInvokePatternAvailableProperty, true)));
                if (!TryReadToggle(button, out expanded, out toggleBox))
                {
                    // Quick actions may be in edit mode; a prior expanded size is no longer authoritative.
                    blankArea.InvalidateLayout();
                    return null;
                }
            }
            Rect live = Bounds(root);
            if (!live.IsEmpty) bounds.Intersect(live);
            if (bounds.IsEmpty || !bounds.IntersectsWith(toggleBox)) return null;
            Rect glow = BrightnessBounds(slider, brightnessTile, host);
            if (glow.IsEmpty && (sliderSearch == 0 || expanded != lastExpanded || Age(sliderSearch) >= 450))
            {
                sliderSearch = Environment.TickCount;
                slider = FindBrightness(root, toggleBox.Top);
                brightnessTile = FindBrightnessTile(slider);
                glow = BrightnessBounds(slider, brightnessTile, host);
            }
            lastExpanded = expanded;
            glow.Intersect(bounds);
            blankArea.Observe(host, bounds, toggleBox.Top, expanded);
            Rect borrowed = expanded ? Rect.Empty : blankArea.Compute(root, host, bounds, toggleBox.Top);
            return new Layout(host, bounds, glow, borrowed, toggleBox.Top, expanded, button, slider, brightnessTile);
        }

        private void Perform(Request request)
        {
            bool adjust = request.Decision.Action == WheelAction.Brightness;
            try
            {
                Layout active = layout;
                if (active == null || request.Host != active.Host || Age(request.Stamp) > 600 ||
                    ShellWindow.Foreground != request.Host || ShellWindow.At(request.X, request.Y) != request.Host) return;
                GestureZone zone = active.ZoneAt(request.X, request.Y);
                if (adjust)
                {
                    object pattern;
                    if (zone != GestureZone.Brightness || active.Slider == null ||
                        !Contains(BrightnessBounds(active.Slider, active.BrightnessTile, active.Host), request.X, request.Y) ||
                        !active.Slider.TryGetCurrentPattern(RangeValuePattern.Pattern, out pattern)) return;
                    var brightness = (RangeValuePattern)pattern;
                    var value = brightness.Current;
                    if (value.IsReadOnly || !(value.Maximum > value.Minimum)) return;
                    double next = value.Value + (value.Maximum - value.Minimum) * request.Decision.BrightnessDelta / 100.0;
                    next = Math.Max(value.Minimum, Math.Min(value.Maximum, next));
                    if (Math.Abs(value.Value - next) > 0.000001) brightness.SetValue(next);
                    return;
                }
                bool desired = request.Decision.Action == WheelAction.Expand;
                bool current;
                Rect live;
                object action;
                if (zone != GestureZone.QuickActions || !TryReadToggle(active.Button, out current, out live) ||
                    current == desired) return;
                if (request.Y < live.Top)
                {
                    if (!desired || !active.IsBorrowed(request.X, request.Y)) return;
                    Rect freshPanel = ShellWindow.Bounds(active.Host);
                    Rect freshContent = Bounds(root);
                    if (!freshContent.IsEmpty) freshPanel.Intersect(freshContent);
                    Rect stillBlank = blankArea.Compute(root, active.Host, freshPanel, live.Top, true);
                    if (!BorrowedBlank.Contains(stillBlank, request.X, request.Y)) return;
                }
                AutomationElement currentSlider = active.Slider;
                AutomationElement currentTile = active.BrightnessTile;
                if (BrightnessBounds(currentSlider, currentTile, active.Host).IsEmpty)
                {
                    currentSlider = FindBrightness(root, live.Top);
                    currentTile = FindBrightnessTile(currentSlider);
                }
                if (Contains(BrightnessBounds(currentSlider, currentTile, active.Host), request.X, request.Y) ||
                    !active.Button.TryGetCurrentPattern(InvokePattern.Pattern, out action)) return;
                ((InvokePattern)action).Invoke();
                settling = true;
                settleTarget = desired;
                settleStart = Environment.TickCount;
            }
            finally { if (!adjust && !settling) FinishToggle(); }
        }

        private static bool TryReadToggle(AutomationElement item, out bool expanded, out Rect box)
        {
            expanded = false;
            box = Rect.Empty;
            if (item == null) return false;
            try
            {
                var properties = item.Current;
                if (!properties.IsEnabled || properties.IsOffscreen) return false;
                string name = (properties.Name ?? "").Trim();
                if (name.StartsWith("折叠", StringComparison.Ordinal) || name.StartsWith("收起", StringComparison.Ordinal) ||
                    name.StartsWith("摺疊", StringComparison.Ordinal) || name.StartsWith("折疊", StringComparison.Ordinal) ||
                    name.StartsWith("收合", StringComparison.Ordinal) || name.StartsWith("Collapse", StringComparison.OrdinalIgnoreCase))
                    expanded = true;
                else if (!name.StartsWith("展开", StringComparison.Ordinal) && !name.StartsWith("展開", StringComparison.Ordinal) &&
                    !name.StartsWith("Expand", StringComparison.OrdinalIgnoreCase)) return false;
                box = properties.BoundingRectangle;
                return Valid(box);
            }
            catch (ElementNotAvailableException) { return false; }
        }

        private static AutomationElement FindBrightness(AutomationElement panel, double toggleTop)
        {
            var selector = new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider),
                new PropertyCondition(AutomationElement.IsRangeValuePatternAvailableProperty, true));
            foreach (AutomationElement item in panel.FindAll(TreeScope.Descendants, selector))
            {
                var properties = item.Current;
                string name = properties.Name ?? "";
                if (name.IndexOf("brightness", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("亮度", StringComparison.Ordinal) < 0) continue;
                Rect box = Bounds(item);
                if (properties.IsEnabled && !box.IsEmpty && box.Top >= toggleTop) return item;
            }
            return null;
        }

        private static AutomationElement FindBrightnessTile(AutomationElement item)
        {
            if (item == null) return null;
            AutomationElement parent = item;
            for (int depth = 0; depth < 4; depth++)
            {
                parent = TreeWalker.RawViewWalker.GetParent(parent);
                if (parent == null) break;
                if (parent.Current.ClassName == "GridViewItem") return parent;
            }
            return null;
        }

        private static Rect BrightnessBounds(AutomationElement item, AutomationElement tile, IntPtr window)
        {
            Rect control = Bounds(item);
            if (control.IsEmpty) return Rect.Empty;
            Rect nativeTile = Bounds(tile);
            if (nativeTile.IsEmpty || !nativeTile.IntersectsWith(control)) return control;
            // The native Reveal frame is drawn by the slider's GridViewItem, not the track.
            // Its upper border is inset 2 DIPs on 19045; light spill outside the frame is not part of the zone.
            double inset = Math.Round(2.0 * ShellWindow.Dpi(window) / 96.0);
            return nativeTile.Height > inset
                ? new Rect(nativeTile.Left, nativeTile.Top + inset, nativeTile.Width, nativeTile.Height - inset)
                : control;
        }

        private static Rect Bounds(AutomationElement item)
        {
            if (item == null) return Rect.Empty;
            try
            {
                var properties = item.Current;
                if (properties.IsOffscreen) return Rect.Empty;
                Rect box = properties.BoundingRectangle;
                return Valid(box) ? box : Rect.Empty;
            }
            catch (ElementNotAvailableException) { return Rect.Empty; }
        }

        private static bool Valid(Rect box) { return !box.IsEmpty && box.Width > 0 && box.Height > 0; }
        private static bool Contains(Rect box, int x, int y)
        {
            return !box.IsEmpty && x >= box.Left && x < box.Right && y >= box.Top && y < box.Bottom;
        }

        private void Forget()
        {
            host = IntPtr.Zero;
            root = button = slider = brightnessTile = null;
            sliderSearch = 0;
            layout = null;
            blankArea.Detached();
        }
        private void FinishToggle()
        {
            settling = false;
            Interlocked.Exchange(ref togglePending, 0);
        }
        public void Dispose()
        {
            stopping = true;
            try { wake.Set(); }
            catch (ObjectDisposedException) { }
            worker.Join(500);
        }

        private static int Age(int time) { return unchecked(Environment.TickCount - time); }
        private static bool Recoverable(Exception ex)
        {
            return ex is ElementNotAvailableException || ex is ElementNotEnabledException || ex is COMException ||
                ex is InvalidOperationException || ex is ArgumentException || ex is TimeoutException;
        }

        private sealed class Layout
        {
            internal readonly IntPtr Host;
            internal readonly bool Expanded;
            internal readonly int Stamp = Environment.TickCount;
            internal readonly AutomationElement Button, Slider, BrightnessTile;
            private readonly Rect panel, brightness, borrowed;
            private readonly double toggleTop;
            internal Layout(IntPtr host, Rect panel, Rect brightness, Rect borrowed, double toggleTop, bool expanded,
                AutomationElement button, AutomationElement slider, AutomationElement brightnessTile)
            {
                Host = host; this.panel = panel; this.brightness = brightness; this.borrowed = borrowed; this.toggleTop = toggleTop;
                Expanded = expanded; Button = button; Slider = slider; BrightnessTile = brightnessTile;
            }
            internal GestureZone ZoneAt(int x, int y)
            {
                if (!Contains(panel, x, y)) return GestureZone.None;
                if (Contains(brightness, x, y)) return GestureZone.Brightness;
                return y >= toggleTop || IsBorrowed(x, y) ? GestureZone.QuickActions : GestureZone.None;
            }
            internal bool IsBorrowed(int x, int y) { return BorrowedBlank.Contains(borrowed, x, y); }
        }

        private sealed class Request
        {
            internal readonly IntPtr Host;
            internal readonly int X, Y, Stamp = Environment.TickCount;
            internal readonly WheelDecision Decision;
            internal Request(IntPtr host, int x, int y, WheelDecision decision)
            {
                Host = host; X = x; Y = y; Decision = decision;
            }
        }
    }

    internal static class ShellWindow
    {
        internal static IntPtr Foreground { get { return Root(GetForegroundWindow()); } }
        internal static uint Dpi(IntPtr window) { uint dpi = GetDpiForWindow(window); return dpi == 0 ? 96u : dpi; }
        internal static IntPtr At(int x, int y) { return Root(WindowFromPoint(new PointData { X = x, Y = y })); }
        private static IntPtr Root(IntPtr window) { return window == IntPtr.Zero ? window : GetAncestor(window, 2); }

        internal static uint Pid(IntPtr window)
        {
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            return pid;
        }

        internal static bool IsHost(IntPtr window, uint pid)
        {
            if (window == IntPtr.Zero || pid == 0) return false;
            var name = new StringBuilder(128);
            GetClassName(window, name, name.Capacity);
            if (name.ToString() != "Windows.UI.Core.CoreWindow") return false;
            try
            {
                using (var process = Process.GetProcessById((int)pid))
                    return string.Equals(process.ProcessName, "ShellExperienceHost", StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        internal static bool IsActionCenter(IntPtr window)
        {
            var caption = new StringBuilder(64);
            GetWindowText(window, caption, caption.Capacity);
            string title = caption.ToString();
            return title == "操作中心" || title == "重要訊息中心" || title == "通知中心" ||
                string.Equals(title, "Action center", StringComparison.OrdinalIgnoreCase);
        }

        internal static Rect Bounds(IntPtr window)
        {
            Box box;
            int cloaked;
            if (!IsWindowVisible(window) || !GetWindowRect(window, out box) ||
                box.Right <= box.Left || box.Bottom <= box.Top ||
                (DwmGetWindowAttribute(window, 14, out cloaked, sizeof(int)) == 0 && cloaked != 0))
                return Rect.Empty;
            return new Rect(box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PointData { internal int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Box { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(PointData point);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder title, int length);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attr, out int value, int size);
    }
}
