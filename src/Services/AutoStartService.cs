using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace LumiZero.Services
{
    public static class AutoStartService
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppValueName = "LumiZero";

        public static string ExecutablePath
        {
            get
            {
                try
                {
                    var p = Process.GetCurrentProcess().MainModule;
                    if (p != null && !string.IsNullOrEmpty(p.FileName))
                        return p.FileName;
                }
                catch { }
                return Assembly.GetExecutingAssembly().Location;
            }
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    var val = key.GetValue(AppValueName) as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetAutoStart(bool enable)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) return false;
                    if (enable)
                    {
                        string cmd = "\"" + ExecutablePath + "\" --minimized";
                        key.SetValue(AppValueName, cmd, RegistryValueKind.String);
                    }
                    else
                    {
                        if (key.GetValue(AppValueName) != null)
                            key.DeleteValue(AppValueName, false);
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsCareUEyesRunning()
        {
            try
            {
                var procs = Process.GetProcessesByName("careueyes");
                bool running = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
                return running;
            }
            catch
            {
                return false;
            }
        }
    }
}
