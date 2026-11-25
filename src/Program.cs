using System;
using System.IO;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using LumiZero.Models;
using LumiZero.Native;
using LumiZero.Services;

namespace LumiZero
{
    public static class Program
    {
        public const string MutexName = @"Local\LumiZero_SingleInstance_v1";
        public const string WakeupEventName = @"Local\LumiZero_Wakeup_v1";

        private static Mutex _singleInstanceMutex;
        private static AppController _controller;

        [STAThread]
        public static int Main(string[] args)
        {
            bool startMinimized = false;
            bool selfTest = false;

            if (args != null)
            {
                foreach (var a in args)
                {
                    if (string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase))
                        startMinimized = true;
                    else if (string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase))
                        selfTest = true;
                }
            }

            if (selfTest)
            {
                return RunSelfTest();
            }

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                // Reliably wake existing instance's dashboard via kernel EventWaitHandle
                try
                {
                    using (var ev = EventWaitHandle.OpenExisting(WakeupEventName))
                    {
                        ev.Set();
                    }
                }
                catch
                {
                    HotkeyService.NotifyExistingInstance();
                }
                return 0;
            }

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                LogError("UnhandledException", e.ExceptionObject as Exception);
                EmergencyCleanup();
            };
            SystemEvents.SessionEnding += (s, e) => EmergencyCleanup();

            try
            {
                var app = new Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                };
                app.DispatcherUnhandledException += (s, e) =>
                {
                    LogError("DispatcherUnhandledException", e.Exception);
                    e.Handled = true;
                };

                app.Startup += (s, e) =>
                {
                    try
                    {
                        _controller = new AppController(startMinimized);
                    }
                    catch (Exception ex)
                    {
                        LogError("Startup", ex);
                        MessageBox.Show(
                            "LumiZero gagal dimulai:\n\n" + ex.Message + "\n\nLog: " + Path.Combine(AppSettings.SettingsDir, "error.log"),
                            "LumiZero Error",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                        app.Shutdown(1);
                    }
                };
                app.Exit += (s, e) => EmergencyCleanup();

                app.Run();
                return 0;
            }
            catch (Exception ex)
            {
                LogError("Main", ex);
                return 1;
            }
            finally
            {
                EmergencyCleanup();
                if (_singleInstanceMutex != null)
                {
                    try { _singleInstanceMutex.ReleaseMutex(); } catch { }
                    _singleInstanceMutex.Dispose();
                }
            }
        }

        private static void LogError(string context, Exception ex)
        {
            try
            {
                if (!Directory.Exists(AppSettings.SettingsDir))
                    Directory.CreateDirectory(AppSettings.SettingsDir);
                string logPath = Path.Combine(AppSettings.SettingsDir, "error.log");
                File.AppendAllText(logPath,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + context + ": " +
                    (ex != null ? ex.ToString() : "null") + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }

        private static void EmergencyCleanup()
        {
            if (_controller != null)
            {
                try { _controller.Dispose(); } catch { }
                _controller = null;
            }
            else
            {
                try { Win32Interop.MagUninitialize(); } catch { }
            }
        }

        private static int RunSelfTest()
        {
            int failures = 0;
            Action<string, bool, string> check = (name, ok, detail) =>
            {
                Console.WriteLine((ok ? "[PASS] " : "[FAIL] ") + name + " -> " + detail);
                if (!ok) failures++;
            };

            try
            {
                // 1. Settings model & defaults
                var s = new AppSettings();
                check("Default Hotkeys", s.HotkeyDim.VirtualKey == 0x75 && s.HotkeyBrighten.VirtualKey == 0x76,
                    "Dim=" + s.HotkeyDim.ToDisplayString() + ", Brighten=" + s.HotkeyBrighten.ToDisplayString());

                // 2. Hardware WMI service
                using (var hw = new HardwareBrightnessService())
                {
                    check("WMI Backlight Read", hw.IsWmiSupported && hw.LastKnownHardwareBrightness >= 0 && hw.LastKnownHardwareBrightness <= 100,
                        "Supported=" + hw.IsWmiSupported + ", CurrentHW=" + hw.LastKnownHardwareBrightness + "%");

                    // 3. Display Engine & True 0% decomposition
                    using (var eng = new DisplayEngineService(hw))
                    {
                        check("DWM Magnification Init", eng.IsDwmMatrixSupported, "MagInitialize=" + eng.IsDwmMatrixSupported);

                        s.Brightness = 0;
                        s.AllowTrueZeroBlackout = true;
                        var d0 = eng.ComputeDecomposition(s);
                        check("True 0% Decomposition", d0.HardwarePercent == 0 && d0.SoftwareFactor == 0.0 && d0.IsTrueZero,
                            "HW=" + d0.HardwarePercent + "%, SW=" + d0.SoftwareFactor.ToString("0.000"));

                        s.Brightness = 1;
                        var d1 = eng.ComputeDecomposition(s);
                        check("1% Whisper-Dim Decomposition", d1.HardwarePercent == 0 && d1.SoftwareFactor > 0.04 && d1.SoftwareFactor < 0.25 && d1.IsUltraDimZone,
                            "HW=" + d1.HardwarePercent + "%, SW=" + d1.SoftwareFactor.ToString("0.000"));

                        s.Brightness = 30;
                        var d30 = eng.ComputeDecomposition(s);
                        check("Split Point (30%) Handoff", d30.HardwarePercent == 0 && Math.Abs(d30.SoftwareFactor - 1.0) < 0.001,
                            "HW=" + d30.HardwarePercent + "%, SW=" + d30.SoftwareFactor.ToString("0.000"));

                        s.Brightness = 100;
                        var d100 = eng.ComputeDecomposition(s);
                        check("100% Max Decomposition", d100.HardwarePercent == 100 && Math.Abs(d100.SoftwareFactor - 1.0) < 0.001,
                            "HW=" + d100.HardwarePercent + "%, SW=" + d100.SoftwareFactor.ToString("0.000"));

                        // 4. Kelvin blackbody math
                        double r, g, b;
                        DisplayEngineService.KelvinToRgbMultipliers(6500, out r, out g, out b);
                        bool k65 = Math.Abs(r - 1.0) < 0.001 && Math.Abs(g - 1.0) < 0.001 && Math.Abs(b - 1.0) < 0.001;
                        double rw, gw, bw;
                        DisplayEngineService.KelvinToRgbMultipliers(2700, out rw, out gw, out bw);
                        bool k27 = rw > 0.99 && gw > 0.5 && gw < 0.8 && bw > 0.2 && bw < 0.5;
                        check("Kelvin Color Math", k65 && k27,
                            string.Format("6500K=({0:0.00},{1:0.00},{2:0.00}) 2700K=({3:0.00},{4:0.00},{5:0.00})", r, g, b, rw, gw, bw));

                        // 5. Real DWM Fullscreen Color Effect live matrix write (0.0 -> 1.0 immediately)
                        var zeroFx = new Win32Interop.MAGCOLOREFFECT
                        {
                            transform = new float[]
                            {
                                0f,0f,0f,0f,0f,
                                0f,0f,0f,0f,0f,
                                0f,0f,0f,0f,0f,
                                0f,0f,0f,1f,0f,
                                0f,0f,0f,0f,1f
                            }
                        };
                        bool setZero = Win32Interop.MagSetFullscreenColorEffect(ref zeroFx);
                        Win32Interop.MAGCOLOREFFECT readBack;
                        bool gotZero = Win32Interop.MagGetFullscreenColorEffect(out readBack);
                        eng.ResetDwmMatrix();
                        check("Live DWM 0.0 Pitch-Black Matrix", setZero && gotZero && readBack.transform[0] == 0f,
                            "SetZero=" + setZero + ", ReadBackM00=" + (gotZero ? readBack.transform[0].ToString("0.00") : "ERR") + " (restored to 1.0)");
                    }
                }

                // 6. Hotkey Service registration (F6 & F7 + Raw Input HID)
                var app = new Application();
                using (var hk = new HotkeyService(app.Dispatcher))
                {
                    hk.ApplySettings(s);
                    HotkeyStatusInfo dimSt, upSt;
                    hk.StatusMap.TryGetValue(HotkeyAction.Dim, out dimSt);
                    hk.StatusMap.TryGetValue(HotkeyAction.Brighten, out upSt);
                    check("Global F6 Registration", dimSt != null && dimSt.IsActive,
                        dimSt != null ? ("Kernel=" + dimSt.RegisteredViaKernel + ", Hook=" + dimSt.RegisteredViaHook) : "null");
                    check("Global F7 Registration", upSt != null && upSt.IsActive,
                        upSt != null ? ("Kernel=" + upSt.RegisteredViaKernel + ", Hook=" + upSt.RegisteredViaHook) : "null");
                    check("HID Consumer Raw Input", hk.IsRawInputActive, "Registered=" + hk.IsRawInputActive);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] Exception: " + ex);
                failures++;
            }

            Console.WriteLine("Self-test completed with " + failures + " failure(s).");
            return failures == 0 ? 0 : 1;
        }
    }
}
