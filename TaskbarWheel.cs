using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using Accessibility;

namespace ActionCenterWheel
{
    // Resolve the taskbar and dispatch Win+A off the mouse hook and the panel automation thread.
    internal sealed class TaskbarWheel : IDisposable
    {
        private readonly Thread thread;
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly GesturePolicy policy = new GesturePolicy();
        private volatile bool stopping;
        private volatile View view;
        private Request queued;
        private int pending;
        private IntPtr hovered;

        internal TaskbarWheel()
        {
            thread = new Thread(Run) { IsBackground = true, Name = "Taskbar notification icon" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        internal void ObservePointer(int x, int y)
        {
            View current = view;
            if (hovered != IntPtr.Zero && (current == null || !current.Icon.Contains(x, y)))
                ResetHover();
        }

        internal bool TryHandleWheel(int x, int y, int delta)
        {
            View current = view;
            if (stopping || current == null || Age(current.Stamp) > 350 || !current.Icon.Hit(x, y) ||
                TaskbarIcon.ModifiersHeld())
            {
                ResetHover();
                return false;
            }
            if (hovered != current.Icon.Window)
            {
                policy.Reset();
                hovered = current.Icon.Window;
            }
            if (Interlocked.CompareExchange(ref pending, 0, 0) != 0) return false;
            WheelDecision decision = policy.Decide(GestureZone.TaskbarIcon, current.Open, delta);
            if (!decision.ConsumesWheel || Interlocked.CompareExchange(ref pending, 1, 0) != 0) return false;
            Interlocked.Exchange(ref queued, new Request(current.Icon.Window, x, y,
                decision.Action == WheelAction.OpenCenter));
            wake.Set();
            return true;
        }

        private void ResetHover()
        {
            if (hovered == IntPtr.Zero) return;
            hovered = IntPtr.Zero;
            policy.Reset();
        }

        private void Run()
        {
            TaskbarIcon icon = null;
            int refreshed = 0, sentAt = 0;
            bool settling = false, target = false;
            try
            {
                while (!stopping)
                {
                    try
                    {
                        IntPtr center = ShownCenter();
                        bool open = center != IntPtr.Zero;
                        if (refreshed == 0 || Age(refreshed) >= (icon == null ? 220 : 400))
                        {
                            refreshed = Environment.TickCount;
                            icon = TaskbarIcon.Find();
                        }
                        view = icon == null ? null : new View(icon, open);
                        // Opened through the button's accessible action, the panel can appear without
                        // activation; it needs focus for the panel gestures and for light dismiss.
                        bool focused = open && ShellWindow.Foreground == center;
                        if (settling && target && open && !focused) focused = Activate(center);
                        if (settling && ((target ? focused : !open) || Age(sentAt) >= 450))
                        {
                            settling = false;
                            Interlocked.Exchange(ref pending, 0);
                        }
                        Request request = Interlocked.Exchange(ref queued, null);
                        if (request != null)
                        {
                            if (icon != null && icon.Window == request.Window && Age(request.Stamp) < 500 &&
                                open != request.Open && icon.Hit(request.X, request.Y) &&
                                (ShownCenter() != IntPtr.Zero) != request.Open && icon.Invoke())
                            {
                                target = request.Open;
                                sentAt = Environment.TickCount;
                                settling = true;
                            }
                            else Interlocked.Exchange(ref pending, 0);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!(ex is ElementNotAvailableException || ex is ElementNotEnabledException ||
                            ex is InvalidOperationException || ex is ArgumentException || ex is COMException ||
                            ex is TimeoutException)) throw;
                        icon = null;
                        view = null;
                        settling = false;
                        Interlocked.Exchange(ref queued, null);
                        Interlocked.Exchange(ref pending, 0);
                    }
                    if (!stopping) wake.WaitOne(50);
                }
            }
            finally { view = null; wake.Dispose(); }
        }

        private static readonly string[] CenterTitles = { "操作中心", "通知中心", "重要訊息中心", "Action center" };

        // The Action Center window stays alive while closed but is cloaked; shown means visible and uncloaked.
        private static IntPtr ShownCenter()
        {
            foreach (string title in CenterTitles)
            {
                IntPtr window = FindWindow("Windows.UI.Core.CoreWindow", title);
                if (window != IntPtr.Zero && !ShellWindow.Bounds(window).IsEmpty &&
                    ShellWindow.IsHost(window, ShellWindow.Pid(window)))
                    return window;
            }
            return IntPtr.Zero;
        }

        private static bool Activate(IntPtr window)
        {
            IntPtr front = GetForegroundWindow();
            uint self = GetCurrentThreadId();
            uint owner = front == IntPtr.Zero ? 0 : GetWindowThreadProcessId(front, IntPtr.Zero);
            // A background process may only take the foreground after it produced the latest input;
            // a zero-distance relative mouse move satisfies that without any visible effect.
            var nudge = new[] { new MouseNudge { Kind = 0, Mouse = new MouseInput { Flags = 0x0001 } } };
            SendInput(1, nudge, Marshal.SizeOf(typeof(MouseNudge)));
            bool attached = owner != 0 && owner != self && AttachThreadInput(self, owner, true);
            try { SetForegroundWindow(window); }
            finally { if (attached) AttachThreadInput(self, owner, false); }
            return ShellWindow.Foreground == window;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string name);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr pid);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint thread, uint target, bool attach);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

        // INPUT with a MOUSEINPUT payload. The nested struct holds a pointer-sized field, so it is
        // aligned like the native union on both x86 and x64.
        [StructLayout(LayoutKind.Sequential)]
        private struct MouseNudge
        {
            internal uint Kind;
            internal MouseInput Mouse;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            internal int X, Y;
            internal uint Data, Flags, Time;
            internal UIntPtr Extra;
        }
        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, [In] MouseNudge[] events, int eventSize);
        private static int Age(int time) { return unchecked(Environment.TickCount - time); }

        public void Dispose()
        {
            stopping = true;
            try { wake.Set(); }
            catch (ObjectDisposedException) { }
            thread.Join(500);
        }

        private sealed class View
        {
            internal readonly TaskbarIcon Icon;
            internal readonly bool Open;
            internal readonly int Stamp = Environment.TickCount;
            internal View(TaskbarIcon icon, bool open) { Icon = icon; Open = open; }
        }
        private sealed class Request
        {
            internal readonly IntPtr Window;
            internal readonly int X, Y, Stamp = Environment.TickCount;
            internal readonly bool Open;
            internal Request(IntPtr window, int x, int y, bool open)
            {
                Window = window; X = x; Y = y; Open = open;
            }
        }
    }

    internal sealed class TaskbarIcon
    {
        internal readonly IntPtr Window;
        private readonly IntPtr taskbar;
        private readonly Rect bounds;

        private TaskbarIcon(IntPtr window, IntPtr taskbar, Rect bounds)
        {
            Window = window; this.taskbar = taskbar; this.bounds = bounds;
        }

        internal bool Contains(int x, int y)
        {
            return x >= bounds.Left && x < bounds.Right && y >= bounds.Top && y < bounds.Bottom;
        }

        internal bool Hit(int x, int y)
        {
            if (!Contains(x, y) || ShellWindow.At(x, y) != taskbar) return false;
            // Recheck the live button when a user moves or resizes the taskbar.
            Rect live = ShellWindow.Bounds(Window);
            return !live.IsEmpty && x >= live.Left && x < live.Right && y >= live.Top && y < live.Bottom;
        }

        internal static TaskbarIcon Find()
        {
            IntPtr bar = FindWindow("Shell_TrayWnd", null);
            IntPtr desktop = GetShellWindow();
            if (bar == IntPtr.Zero || desktop == IntPtr.Zero || ShellWindow.Pid(desktop) != ShellWindow.Pid(bar)) return null;
            IntPtr tray = FindWindowEx(bar, IntPtr.Zero, "TrayNotifyWnd", null);
            if (tray == IntPtr.Zero) return null;
            IntPtr button = IntPtr.Zero;
            var title = new StringBuilder(128);
            while ((button = FindWindowEx(tray, button, "TrayButton", null)) != IntPtr.Zero)
            {
                GetWindowText(button, title, title.Capacity);
                string name = title.ToString();
                if (!name.StartsWith("操作中心", StringComparison.Ordinal) &&
                    !name.StartsWith("通知中心", StringComparison.Ordinal) &&
                    !name.StartsWith("重要訊息中心", StringComparison.Ordinal) &&
                    !name.StartsWith("Action center", StringComparison.OrdinalIgnoreCase))
                    continue;
                Rect box = ShellWindow.Bounds(button);
                if (!box.IsEmpty) return new TaskbarIcon(button, bar, box);
            }
            return null;
        }

        internal static bool ModifiersHeld()
        {
            return Held(0x10) || Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C);
        }
        private static bool Held(int key) { return GetAsyncKeyState(key) < 0; }

        internal bool Invoke()
        {
            // This TrayButton has no UIA Invoke pattern on Windows 10, but its MSAA default action
            // ("press") toggles Action Center. Synthesized Win+A is not used: when anything on the
            // system drops the injected Win key, the "A" is typed into the foreground window.
            if (ModifiersHeld()) return false;
            Guid iid = AccessibleId;
            object found;
            if (AccessibleObjectFromWindow(Window, ClientObject, ref iid, out found) != 0 || found == null) return false;
            try
            {
                var button = found as IAccessible;
                if (button == null) return false;
                button.accDoDefaultAction(0);
                return true;
            }
            finally { Marshal.ReleaseComObject(found); }
        }

        private const uint ClientObject = 0xFFFFFFFC;
        private static readonly Guid AccessibleId = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
        [DllImport("oleacc.dll")]
        private static extern int AccessibleObjectFromWindow(IntPtr window, uint objectId, ref Guid iid,
            [MarshalAs(UnmanagedType.IUnknown)] out object accessible);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder title, int maxCount);
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    }
}
