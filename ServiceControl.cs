using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace ActionCenterWheel
{
    internal static class ServiceControl
    {
        internal const string BackgroundMutex = @"Local\ActionCenterWheel.F8FD7358-AAF7-4470-A9F8-1328027351C3";
        internal const string BackgroundStop = @"Local\ActionCenterWheel.Stop.6BDA1520-0C86-4FD6-9C1C-152DC2C54A20";
        internal const string BackgroundReady = @"Local\ActionCenterWheel.Ready.6BDA1520-0C86-4FD6-9C1C-152DC2C54A20";
        internal const string ManagerStop = @"Local\ActionCenterWheel.ManagerStop.6BDA1520-0C86-4FD6-9C1C-152DC2C54A20";
        private const string InstallKey = @"Software\ActionCenterWheel";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "ActionCenterWheel";
        private const string ProductCode = "{B66D40F9-8E15-4861-A1DC-3F831C40AA73}";

        internal static bool Supported
        {
            get
            {
                Version version = Environment.OSVersion.Version;
                return version.Major == 10 && version.Build == 19045;
            }
        }

        internal static bool IsRunning()
        {
            EventWaitHandle ready;
            if (!EventWaitHandle.TryOpenExisting(BackgroundReady, out ready)) return false;
            using (ready) return ready.WaitOne(0);
        }

        private static bool OwnsWorker()
        {
            Mutex mutex;
            if (!Mutex.TryOpenExisting(BackgroundMutex, out mutex)) return false;
            using (mutex)
            {
                try
                {
                    if (!mutex.WaitOne(0)) return true;
                }
                catch (AbandonedMutexException) { }
                mutex.ReleaseMutex();
                return false;
            }
        }

        internal static void Start()
        {
            if (!Supported) throw new InvalidOperationException("此版本适用于 Windows 10 22H2（内部版本 19045）。");
            if (IsRunning()) return;
            Launch(InstalledExecutable() ?? Assembly.GetExecutingAssembly().Location, "--background", false);
        }

        internal static bool StopAndWait(int timeoutMs)
        {
            var time = Stopwatch.StartNew();
            while (OwnsWorker())
            {
                EventWaitHandle handle;
                if (EventWaitHandle.TryOpenExisting(BackgroundStop, out handle))
                    using (handle) handle.Set();
                if (time.ElapsedMilliseconds >= timeoutMs) return false;
                Thread.Sleep(40);
            }
            return true;
        }

        internal static void NotifyManagersToClose()
        {
            EventWaitHandle handle;
            if (EventWaitHandle.TryOpenExisting(ManagerStop, out handle))
                using (handle) handle.Set();
        }

        internal static bool WaitForManagersToClose(int timeoutMs)
        {
            var time = Stopwatch.StartNew();
            EventWaitHandle handle;
            while (EventWaitHandle.TryOpenExisting(ManagerStop, out handle))
            {
                using (handle) handle.Set();
                if (time.ElapsedMilliseconds >= timeoutMs) return false;
                Thread.Sleep(40);
            }
            return true;
        }

        internal static bool StopForMaintenance()
        {
            var instances = new List<Process>();
            using (var self = Process.GetCurrentProcess())
            {
                string current = Assembly.GetExecutingAssembly().Location;
                foreach (Process candidate in Process.GetProcessesByName(self.ProcessName))
                {
                    bool peer = false;
                    try
                    {
                        peer = candidate.Id != self.Id && candidate.SessionId == self.SessionId &&
                            string.Equals(candidate.MainModule.FileName, current, StringComparison.OrdinalIgnoreCase);
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                    if (peer) instances.Add(candidate);
                    else candidate.Dispose();
                }
            }
            try
            {
                NotifyManagersToClose();
                bool stopped = StopAndWait(4500);
                if (!WaitForManagersToClose(1500) || !stopped) return false;
                foreach (Process instance in instances)
                    if (!instance.WaitForExit(1500)) return false;
                return true;
            }
            finally { foreach (Process instance in instances) instance.Dispose(); }
        }

        internal static bool IsInstalled() { return InstalledExecutable() != null; }

        internal static bool GetAutoStart()
        {
            string exe = InstalledExecutable();
            if (exe == null) return false;
            using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey))
                return run != null && string.Equals(run.GetValue(RunValue) as string, AutoStartCommand(exe),
                    StringComparison.OrdinalIgnoreCase);
        }

        internal static void SetAutoStart(bool enabled)
        {
            string exe = InstalledExecutable();
            if (exe == null) throw new InvalidOperationException("请先安装，再设置随 Windows 登录启动。");
            if (enabled)
            {
                using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey))
                    run.SetValue(RunValue, AutoStartCommand(exe), RegistryValueKind.String);
            }
            else
            {
                using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (run != null) run.DeleteValue(RunValue, false);
            }
        }

        internal static void RequestUninstall()
        {
            if (!IsInstalled()) throw new InvalidOperationException("没有找到已安装的 Action Center Wheel。");
            Launch(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/x " + ProductCode, true);
        }

        private static string InstalledExecutable()
        {
            using (RegistryKey product = Registry.CurrentUser.OpenSubKey(InstallKey))
            {
                string registered = product == null ? null : product.GetValue("InstallPath") as string;
                if (string.IsNullOrEmpty(registered)) return null;
                string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ActionCenterWheel");
                if (!string.Equals(registered.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    expected, StringComparison.OrdinalIgnoreCase)) return null;
                string exe = Path.Combine(expected, "ActionCenterWheel.exe");
                return File.Exists(exe) ? exe : null;
            }
        }

        private static string AutoStartCommand(string exe)
        {
            return "\"" + exe + "\" --autostart";
        }

        private static void Launch(string exe, string arguments, bool show)
        {
            var info = new ProcessStartInfo(exe, arguments) {
                UseShellExecute = show, CreateNoWindow = !show,
                WorkingDirectory = Path.GetDirectoryName(exe)
            };
            using (Process process = Process.Start(info))
                if (process == null) throw new InvalidOperationException("无法启动所请求的程序。");
        }
    }
}
