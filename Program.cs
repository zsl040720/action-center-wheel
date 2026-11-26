using System;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Action Center Wheel")]
[assembly: AssemblyDescription("Windows 10 通知中心的快捷操作与亮度滚轮手势")]
[assembly: AssemblyProduct("ActionCenterWheel")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace ActionCenterWheel
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 1) return 2;
            string command = args.Length == 0 ? "--manage" : args[0];
            try
            {
                if (command == "--stop-background")
                    return ServiceControl.StopForMaintenance() ? 0 : 1;
                if (command == "--autostart" && !ServiceControl.GetAutoStart()) return 0;
                if (command == "--background" || command == "--autostart")
                    return ServiceControl.Supported ? RunBackground() : 2;
                if (command != "--manage") return 2;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                RunManager();
                return 0;
            }
            catch (Exception error)
            {
                if (command == "--manage")
                    MessageBox.Show("启动失败：" + error.Message, "Action Center Wheel",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static void RunManager()
        {
            using (var signal = new EventWaitHandle(false, EventResetMode.ManualReset, ServiceControl.ManagerStop))
            using (var timer = new System.Windows.Forms.Timer { Interval = 120 })
            using (var form = new ManagerForm())
            {
                timer.Tick += delegate { if (signal.WaitOne(0)) form.Close(); };
                timer.Start();
                Application.Run(form);
            }
        }

        private static int RunBackground()
        {
            bool created;
            using (var instance = new Mutex(true, ServiceControl.BackgroundMutex, out created))
            {
                try { if (!created && !instance.WaitOne(0)) return 0; }
                catch (AbandonedMutexException) { }
                try
                {
                    using (var signal = new EventWaitHandle(false, EventResetMode.ManualReset, ServiceControl.BackgroundStop))
                    using (var worker = new ShellWorker())
                    using (var taskbar = new TaskbarWheel())
                    using (var hook = new NativeWheelHook(worker, taskbar))
                    using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ServiceControl.BackgroundReady))
                    using (var context = new ApplicationContext())
                    using (var timer = new System.Windows.Forms.Timer { Interval = 120 })
                    {
                        timer.Tick += delegate { if (signal.WaitOne(0)) context.ExitThread(); };
                        timer.Start();
                        ready.Set();
                        Application.Run(context);
                        ready.Reset();
                    }
                }
                finally { instance.ReleaseMutex(); }
            }
            return 0;
        }
    }

    internal sealed class NativeWheelHook : IDisposable
    {
        private const int WH_MOUSE_LL = 14;
        private const int HC_ACTION = 0;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_MOUSEWHEEL = 0x020A;

        private readonly ShellWorker worker;
        private readonly TaskbarWheel taskbar;
        private readonly MouseHookProc callback;
        private IntPtr hook;

        internal NativeWheelHook(ShellWorker worker, TaskbarWheel taskbar)
        {
            this.worker = worker;
            this.taskbar = taskbar;
            callback = HandleMouse;
            hook = SetWindowsHookExW(WH_MOUSE_LL, callback, GetModuleHandleW(null), 0);
            if (hook == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                throw new Win32Exception(error, "无法监听鼠标滚轮：" + new Win32Exception(error).Message);
            }
        }

        private IntPtr HandleMouse(int code, IntPtr message, IntPtr data)
        {
            if (code == HC_ACTION && data != IntPtr.Zero)
            {
                try
                {
                    int kind = unchecked((int)message.ToInt64());
                    if (kind == WM_MOUSEWHEEL || kind == WM_MOUSEMOVE)
                    {
                        // POINT comes first in MSLLHOOKSTRUCT, followed by DWORD mouseData.
                        // These positions are the same on x86 and x64.
                        int x = Marshal.ReadInt32(data, 0);
                        int y = Marshal.ReadInt32(data, 4);
                        if (kind == WM_MOUSEMOVE)
                        {
                            worker.ObservePointer(x, y);
                            taskbar.ObservePointer(x, y);
                        }
                        else
                        {
                            int delta = unchecked((short)(Marshal.ReadInt32(data, 8) >> 16));
                            if (delta != 0 && (taskbar.TryHandleWheel(x, y, delta) || worker.TryHandleWheel(x, y, delta)))
                                return new IntPtr(1);
                        }
                    }
                }
                catch (Exception)
                {
                    // Keep input working even if the helper cannot classify an event.
                }
            }
            return CallNextHookEx(hook, code, message, data);
        }

        public void Dispose()
        {
            if (hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr MouseHookProc(int code, IntPtr message, IntPtr data);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string moduleName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr SetWindowsHookExW(int idHook, MouseHookProc callback, IntPtr module, uint threadId);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);
    }
}
