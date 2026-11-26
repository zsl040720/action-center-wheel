using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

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
                        bool open = IsCenterOpen();
                        if (refreshed == 0 || Age(refreshed) >= (icon == null ? 220 : 400))
                        {
                            refreshed = Environment.TickCount;
                            icon = TaskbarIcon.Find();
                        }
                        view = icon == null ? null : new View(icon, open);
                        if (settling && (open == target || Age(sentAt) >= 450))
                        {
                            settling = false;
                            Interlocked.Exchange(ref pending, 0);
                        }
                        Request request = Interlocked.Exchange(ref queued, null);
                        if (request != null)
                        {
                            if (icon != null && icon.Window == request.Window && Age(request.Stamp) < 500 &&
                                open != request.Open && icon.Hit(request.X, request.Y) &&
                                IsCenterOpen() != request.Open && icon.Invoke())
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

        private static bool IsCenterOpen()
        {
            IntPtr front = ShellWindow.Foreground;
            return front != IntPtr.Zero && ShellWindow.IsActionCenter(front) &&
                ShellWindow.IsHost(front, ShellWindow.Pid(front)) && !ShellWindow.Bounds(front).IsEmpty;
        }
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
            return Held(0x10) || Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C) || Held(0x41);
        }
        private static bool Held(int key) { return GetAsyncKeyState(key) < 0; }

        internal bool Invoke()
        {
            // This TrayButton has no Invoke pattern on Windows 10. Use the system shortcut;
            // a simulated click would risk hitting another control if the mouse moves.
            if (ModifiersHeld()) return false;
            Input[] events = { Key(0x5B, false), Key(0x41, false), Key(0x41, true), Key(0x5B, true) };
            int size = Marshal.SizeOf(typeof(Input));
            uint sent = SendInput((uint)events.Length, events, size);
            if (sent == events.Length) return true;
            if (sent == 1 || sent == 3) SendInput(1, new[] { events[3] }, size);
            if (sent == 2) SendInput(2, new[] { events[2], events[3] }, size);
            return false;
        }

        private static Input Key(ushort vk, bool up)
        {
            return new Input { Kind = 1, Data = new InputData {
                Key = new KeyInput { VKey = vk, Flags = (up ? 2u : 0u) | (vk == 0x5B ? 1u : 0u) }
            }};
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input { internal uint Kind; internal InputData Data; }
        [StructLayout(LayoutKind.Explicit)]
        private struct InputData
        {
            [FieldOffset(0)] internal KeyInput Key;
            [FieldOffset(0)] internal MouseInput Mouse;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct KeyInput
        {
            internal ushort VKey, ScanCode;
            internal uint Flags, Time;
            internal UIntPtr Extra;
        }
        // The union must be wide enough for MOUSEINPUT, even though only keyboard events are sent.
        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            internal int X, Y;
            internal uint Data, Flags, Time;
            internal UIntPtr Extra;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder title, int maxCount);
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, [In] Input[] events, int eventSize);
    }
}
