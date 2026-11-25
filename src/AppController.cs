using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Threading;
using LumiZero.Models;
using LumiZero.Native;
using LumiZero.Services;
using LumiZero.UI;
using Application = System.Windows.Application;

namespace LumiZero
{
    public class AppController : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly AppSettings _settings;
        private readonly HardwareBrightnessService _hwService;
        private readonly DisplayEngineService _displayEngine;
        private readonly HotkeyService _hotkeyService;
        private readonly ScheduleService _scheduleService;
        private readonly BrightnessOsdWindow _osdWindow;
        private readonly TrayFlyoutWindow _flyoutWindow;
        private readonly MainWindow _mainWindow;
        private readonly NotifyIcon _trayIcon;
        private readonly DispatcherTimer _saveDebounceTimer;
        private readonly EventWaitHandle _wakeupEvent;
        private readonly Thread _wakeupThread;

        private DateTime _suppressExternalHwUntilUtc = DateTime.MinValue;
        private int _lastTrayIconBrightness = -999;
        private bool _lastTrayIconPaused;
        private bool _disposed;

        public AppController(bool startMinimized)
        {
            _dispatcher = Application.Current.Dispatcher;

            bool firstRun = !File.Exists(AppSettings.SettingsPath);
            _settings = AppSettings.Load();

            _hwService = new HardwareBrightnessService();
            _displayEngine = new DisplayEngineService(_hwService);
            _hotkeyService = new HotkeyService(_dispatcher);
            _scheduleService = new ScheduleService();

            if (firstRun && _hwService.IsWmiSupported)
            {
                // Start cleanly matched to laptop's existing hardware brightness
                _settings.Brightness = _displayEngine.HardwareToVirtualBrightness(_hwService.LastKnownHardwareBrightness, _settings);
                if (_settings.Brightness > 0) _settings.LastNonZeroBrightness = _settings.Brightness;
                _settings.Save();
            }

            // Sync auto-start registry on first launch if enabled
            if (_settings.StartWithWindows && !AutoStartService.IsAutoStartEnabled())
            {
                AutoStartService.SetAutoStart(true);
            }

            _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
            _saveDebounceTimer.Tick += (s, e) =>
            {
                _saveDebounceTimer.Stop();
                _settings.Save();
            };

            _osdWindow = new BrightnessOsdWindow();
            _flyoutWindow = new TrayFlyoutWindow();
            _mainWindow = new MainWindow();

            _trayIcon = CreateTrayIcon();

            // Reliable kernel EventWaitHandle for single-instance wakeup (works even when hidden in tray!)
            _wakeupEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.WakeupEventName);
            _wakeupThread = new Thread(WakeupListenerLoop)
            {
                IsBackground = true,
                Name = "LumiZero.WakeupListener"
            };
            _wakeupThread.Start();

            WireEvents();

            _hotkeyService.ApplySettings(_settings);
            _displayEngine.Apply(_settings, updateHardware: !firstRun);
            _scheduleService.UpdateSettings(_settings, forceEvaluateNow: false);

            SyncAllUi();

            if (!startMinimized)
            {
                ShowDashboard();
            }
        }

        private void WireEvents()
        {
            _hotkeyService.HotkeyTriggered += OnHotkeyTriggered;
            _hotkeyService.HardwareBrightnessKeyPressed += OnHardwareBrightnessKeyPressed;
            _hotkeyService.ShowDashboardRequested += ShowDashboard;

            _hwService.ExternalHardwareBrightnessChanged += OnExternalHardwareBrightnessChanged;
            _displayEngine.ReapplyRequested += () => _dispatcher.BeginInvoke(new Action(() =>
            {
                _displayEngine.Apply(_settings, updateHardware: true);
            }));

            _scheduleService.SchedulePeriodTriggered += (isNight, b, k) =>
            {
                _settings.IsPaused = false;
                _settings.Brightness = b;
                _settings.ColorTempK = k;
                _settings.ActiveMode = isNight ? "night" : "custom";
                if (b > 0) _settings.LastNonZeroBrightness = b;
                ApplyAndSync(showBrightnessOsd: true);
            };

            // Flyout events
            _flyoutWindow.BrightnessChanged += SetBrightnessFromUi;
            _flyoutWindow.ColorTempChanged += SetColorTempFromUi;
            _flyoutWindow.PauseToggled += TogglePause;
            _flyoutWindow.PresetSelected += ApplyPresetById;
            _flyoutWindow.OpenDashboardClicked += ShowDashboard;

            // Main Dashboard events
            _mainWindow.BrightnessChanged += SetBrightnessFromUi;
            _mainWindow.ColorTempChanged += SetColorTempFromUi;
            _mainWindow.PresetClicked += ApplyPreset;
            _mainWindow.SettingsChanged += () =>
            {
                _scheduleService.UpdateSettings(_settings, forceEvaluateNow: false);
                ApplyAndSync(showBrightnessOsd: false);
            };
            _mainWindow.HotkeysChanged += () =>
            {
                _hotkeyService.ApplySettings(_settings);
                ScheduleSave();
                SyncAllUi();
            };
            _mainWindow.AutoStartToggled += () =>
            {
                AutoStartService.SetAutoStart(_settings.StartWithWindows);
                ScheduleSave();
                SyncAllUi();
            };
            _mainWindow.ScheduleApplyNowClicked += () =>
            {
                _settings.AutoScheduleEnabled = true;
                _scheduleService.UpdateSettings(_settings, forceEvaluateNow: true);
                ScheduleSave();
                SyncAllUi();
            };
            _mainWindow.HotkeyCaptureStarted += () => _hotkeyService.SuspendHotkeys();
            _mainWindow.HotkeyCaptureEnded += () => _hotkeyService.ResumeHotkeys();
            _mainWindow.ExitAppRequested += ExitCompletely;

            _mainWindow.IsVisibleChanged += (s, e) =>
            {
                if (!_mainWindow.IsVisible && !_disposed && !_settings.ShowTrayMinimizeTipShown)
                {
                    _settings.ShowTrayMinimizeTipShown = true;
                    ScheduleSave();
                    try
                    {
                        bool id = _settings.Language == "id";
                        _trayIcon.ShowBalloonTip(
                            2600,
                            "LumiZero",
                            id ? "Tetap berjalan di System Tray — tombol F6 & F7 tetap aktif di semua aplikasi."
                               : "Still running in System Tray — F6 & F7 remain active in all apps.",
                            ToolTipIcon.Info);
                    }
                    catch { }
                }
            };
        }

        private void OnHotkeyTriggered(HotkeyAction action)
        {
            switch (action)
            {
                case HotkeyAction.Dim:
                    StepBrightness(-_settings.BrightnessStep);
                    break;
                case HotkeyAction.Brighten:
                    StepBrightness(+_settings.BrightnessStep);
                    break;
                case HotkeyAction.DimFine:
                    StepBrightness(-_settings.FineBrightnessStep);
                    break;
                case HotkeyAction.BrightenFine:
                    StepBrightness(+_settings.FineBrightnessStep);
                    break;
                case HotkeyAction.Warmer:
                    StepColorTemp(-_settings.ColorTempStep);
                    break;
                case HotkeyAction.Cooler:
                    StepColorTemp(+_settings.ColorTempStep);
                    break;
                case HotkeyAction.ToggleZero:
                    ToggleZeroBlackout();
                    break;
                case HotkeyAction.TogglePause:
                    TogglePause();
                    break;
                case HotkeyAction.PanicRestore:
                    EmergencyRestore();
                    break;
            }
        }

        private void OnHardwareBrightnessKeyPressed(int direction)
        {
            // Seamless Dell/Laptop Fn+F6 / Fn+F7 hardware key bridge:
            // Lets laptop brightness keys continue past hardware 0% down into 0% Ultra-Dim!
            if (_settings.IsPaused) return;

            int split = _settings.HardwareSplitPercent;
            if (direction < 0)
            {
                // Once at or below hardware 0% boundary, step down software ultra-dim smoothly to 0%
                if (_settings.Brightness <= split || _hwService.LastKnownHardwareBrightness <= 1)
                {
                    _suppressExternalHwUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
                    StepBrightness(-_settings.BrightnessStep);
                }
            }
            else if (direction > 0)
            {
                // While inside ultra-dim software zone, lift software brightness smoothly first
                if (_settings.Brightness < split)
                {
                    _suppressExternalHwUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
                    StepBrightness(+_settings.BrightnessStep);
                    if (_settings.Brightness < split)
                    {
                        // Keep physical backlight pinned at 0 while lifting software dim
                        _hwService.ForceResyncHardware(0);
                    }
                }
            }
        }

        private void OnExternalHardwareBrightnessChanged(int hwLevel)
        {
            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed || _settings.IsPaused) return;

                if (DateTime.UtcNow < _suppressExternalHwUntilUtc)
                {
                    // If user is climbing inside Ultra-Dim via hardware Fn key, keep hardware pinned at 0
                    if (_settings.Brightness < _settings.HardwareSplitPercent && hwLevel > 0)
                    {
                        _hwService.ForceResyncHardware(0);
                    }
                    return;
                }

                // User adjusted brightness via Windows Quick Settings or laptop hardware key in HW zone
                int virtualB = _displayEngine.HardwareToVirtualBrightness(hwLevel, _settings);
                if (Math.Abs(virtualB - _settings.Brightness) >= 1)
                {
                    _settings.Brightness = virtualB;
                    if (virtualB > 0) _settings.LastNonZeroBrightness = virtualB;
                    _settings.ActiveMode = "custom";
                    _displayEngine.Apply(_settings, updateHardware: false);
                    SyncAllUi();
                    ScheduleSave();
                }
            }));
        }

        private void StepBrightness(int delta)
        {
            if (_settings.IsPaused) _settings.IsPaused = false;
            int minVal = _settings.AllowTrueZeroBlackout ? 0 : 1;
            int next = Math.Max(minVal, Math.Min(100, _settings.Brightness + delta));
            _settings.Brightness = next;
            if (next > 0) _settings.LastNonZeroBrightness = next;
            _settings.ActiveMode = next == 0 ? "zero" : "custom";
            ApplyAndSync(showBrightnessOsd: true);
        }

        private void StepColorTemp(int deltaK)
        {
            if (_settings.IsPaused) _settings.IsPaused = false;
            int next = Math.Max(1800, Math.Min(6500, _settings.ColorTempK + deltaK));
            _settings.ColorTempK = next;
            _settings.ActiveMode = "custom";
            _displayEngine.Apply(_settings, updateHardware: false);
            _osdWindow.ShowColorTemp(_settings.ColorTempK, _settings);
            SyncAllUi();
            ScheduleSave();
        }

        private void SetBrightnessFromUi(int value)
        {
            if (_settings.IsPaused) _settings.IsPaused = false;
            int minVal = _settings.AllowTrueZeroBlackout ? 0 : 1;
            _settings.Brightness = Math.Max(minVal, Math.Min(100, value));
            if (_settings.Brightness > 0) _settings.LastNonZeroBrightness = _settings.Brightness;
            _settings.ActiveMode = _settings.Brightness == 0 ? "zero" : "custom";
            ApplyAndSync(showBrightnessOsd: false);
        }

        private void SetColorTempFromUi(int kelvin)
        {
            if (_settings.IsPaused) _settings.IsPaused = false;
            _settings.ColorTempK = Math.Max(1800, Math.Min(6500, kelvin));
            _settings.ActiveMode = "custom";
            _displayEngine.Apply(_settings, updateHardware: false);
            SyncAllUi();
            ScheduleSave();
        }

        private void ApplyPreset(DisplayPreset preset)
        {
            if (preset == null) return;
            if (preset.IsPause)
            {
                _settings.IsPaused = !_settings.IsPaused;
                _settings.ActiveMode = _settings.IsPaused ? "pause" : "custom";
            }
            else
            {
                _settings.IsPaused = false;
                _settings.Brightness = preset.Brightness;
                _settings.ColorTempK = preset.ColorTempK;
                _settings.ActiveMode = preset.Id;
                if (preset.Brightness > 0) _settings.LastNonZeroBrightness = preset.Brightness;
            }
            ApplyAndSync(showBrightnessOsd: true);
        }

        private void ApplyPresetById(string id)
        {
            var presets = AppSettings.GetBuiltInPresets();
            foreach (var p in presets)
            {
                if (p.Id == id)
                {
                    ApplyPreset(p);
                    return;
                }
            }
        }

        private void ToggleZeroBlackout()
        {
            _settings.IsPaused = false;
            if (_settings.Brightness == 0)
            {
                _settings.Brightness = Math.Max(15, _settings.LastNonZeroBrightness);
                _settings.ActiveMode = "custom";
            }
            else
            {
                _settings.LastNonZeroBrightness = _settings.Brightness;
                _settings.Brightness = 0;
                _settings.ActiveMode = "zero";
            }
            ApplyAndSync(showBrightnessOsd: true);
        }

        private void TogglePause()
        {
            _settings.IsPaused = !_settings.IsPaused;
            _settings.ActiveMode = _settings.IsPaused ? "pause" : "custom";
            ApplyAndSync(showBrightnessOsd: true);
        }

        private void EmergencyRestore()
        {
            _settings.IsPaused = false;
            _settings.Brightness = 65;
            _settings.ColorTempK = 6500;
            _settings.ActiveMode = "custom";
            _settings.LastNonZeroBrightness = 65;
            ApplyAndSync(showBrightnessOsd: true);
        }

        private void ApplyAndSync(bool showBrightnessOsd)
        {
            _displayEngine.Apply(_settings, updateHardware: true);
            if (showBrightnessOsd)
            {
                _osdWindow.ShowBrightness(_settings.Brightness, _settings.HardwareSplitPercent, _settings.IsPaused, _settings);
            }
            SyncAllUi();
            ScheduleSave();
        }

        private void SyncAllUi()
        {
            var dec = _displayEngine.LastDecomposition;
            _mainWindow.BindState(
                _settings,
                dec,
                _hotkeyService.StatusMap,
                _hwService.IsWmiSupported,
                _displayEngine.IsDwmMatrixSupported,
                _hotkeyService.IsRawInputActive);

            if (_flyoutWindow.IsVisible)
            {
                _flyoutWindow.SyncState(_settings, dec);
            }

            UpdateTrayVisuals();
        }

        private void ScheduleSave()
        {
            _saveDebounceTimer.Stop();
            _saveDebounceTimer.Start();
        }

        private void WakeupListenerLoop()
        {
            while (!_disposed)
            {
                try
                {
                    if (_wakeupEvent.WaitOne(1000))
                    {
                        if (_disposed) break;
                        _dispatcher.BeginInvoke(new Action(ShowDashboard));
                    }
                }
                catch
                {
                    break;
                }
            }
        }

        private void ShowDashboard()
        {
            if (!_mainWindow.IsVisible)
            {
                _mainWindow.Show();
            }
            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }
            try
            {
                var hwnd = new WindowInteropHelper(_mainWindow).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    Win32Interop.ShowWindow(hwnd, Win32Interop.SW_SHOWNORMAL);
                    Win32Interop.SetForegroundWindow(hwnd);
                }
            }
            catch { }
            _mainWindow.Activate();
            _mainWindow.Topmost = true;
            _mainWindow.Topmost = false;
            _mainWindow.Focus();
            SyncAllUi();
        }

        private NotifyIcon CreateTrayIcon()
        {
            var icon = new NotifyIcon
            {
                Text = "LumiZero (0% - 100%)",
                Visible = true
            };

            icon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    _dispatcher.BeginInvoke(new Action(() =>
                        _flyoutWindow.ToggleNearTray(_settings, _displayEngine.LastDecomposition)));
                }
            };
            icon.DoubleClick += (s, e) => _dispatcher.BeginInvoke(new Action(ShowDashboard));

            var menu = new ContextMenuStrip();
            menu.Opening += (s, e) => RebuildTrayMenu(menu);
            icon.ContextMenuStrip = menu;
            return icon;
        }

        private void RebuildTrayMenu(ContextMenuStrip menu)
        {
            menu.Items.Clear();
            bool id = _settings.Language == "id";

            menu.Items.Add(id ? "Buka Dashboard LumiZero" : "Open LumiZero Dashboard", null, (s, e) => ShowDashboard());
            menu.Items.Add(new ToolStripSeparator());

            var levels = new[]
            {
                Tuple.Create(0, id ? "0%  Gelap Total (Blackout)" : "0%  Pitch Black"),
                Tuple.Create(5, id ? "5%  Ultra-Dim Malam" : "5%  Night Ultra-Dim"),
                Tuple.Create(25, id ? "25% Redup Nyaman" : "25% Comfy Dim"),
                Tuple.Create(55, id ? "55% Seimbang" : "55% Balanced"),
                Tuple.Create(100, id ? "100% Maksimal" : "100% Maximum")
            };
            foreach (var lv in levels)
            {
                int val = lv.Item1;
                var item = new ToolStripMenuItem(lv.Item2);
                item.Checked = (!_settings.IsPaused && _settings.Brightness == val);
                item.Click += (s, e) =>
                {
                    _settings.IsPaused = false;
                    _settings.Brightness = val;
                    if (val > 0) _settings.LastNonZeroBrightness = val;
                    ApplyAndSync(showBrightnessOsd: true);
                };
                menu.Items.Add(item);
            }

            menu.Items.Add(new ToolStripSeparator());

            var pauseItem = new ToolStripMenuItem(id ? "Jeda Filter (Tampilan Asli)" : "Pause Filter (Original Screen)");
            pauseItem.Checked = _settings.IsPaused;
            pauseItem.Click += (s, e) => TogglePause();
            menu.Items.Add(pauseItem);

            var restoreItem = new ToolStripMenuItem(id ? "Reset Darurat (65% / 6500K)" : "Emergency Restore (65% / 6500K)");
            restoreItem.Click += (s, e) => EmergencyRestore();
            menu.Items.Add(restoreItem);

            var autoItem = new ToolStripMenuItem(id ? "Mulai Otomatis Saat Startup" : "Start with Windows");
            autoItem.Checked = _settings.StartWithWindows;
            autoItem.Click += (s, e) =>
            {
                _settings.StartWithWindows = !_settings.StartWithWindows;
                AutoStartService.SetAutoStart(_settings.StartWithWindows);
                ScheduleSave();
                SyncAllUi();
            };
            menu.Items.Add(autoItem);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(id ? "Keluar Sepenuhnya" : "Exit Completely", null, (s, e) => ExitCompletely());
        }

        private void UpdateTrayVisuals()
        {
            if (_trayIcon == null) return;
            try
            {
                string tip = _settings.IsPaused
                    ? "LumiZero — Paused"
                    : ("LumiZero — " + _settings.Brightness + "% · " + _settings.ColorTempK + "K (F6/F7)");
                if (tip.Length > 63) tip = tip.Substring(0, 63);
                _trayIcon.Text = tip;

                // Only regenerate GDI icon bitmap if bucket changed
                int bucket = (_settings.Brightness / 5) * 5;
                if (_settings.Brightness == 0) bucket = 0;
                if (bucket != _lastTrayIconBrightness || _settings.IsPaused != _lastTrayIconPaused)
                {
                    var old = _trayIcon.Icon;
                    _trayIcon.Icon = Theme.CreateTrayIcon(_settings.Brightness, _settings.IsPaused);
                    if (old != null) old.Dispose();
                    _lastTrayIconBrightness = bucket;
                    _lastTrayIconPaused = _settings.IsPaused;
                }
            }
            catch { }
        }

        public void ExitCompletely()
        {
            Dispose();
            Application.Current.Shutdown();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try { _saveDebounceTimer.Stop(); } catch { }
            try { _settings.Save(); } catch { }
            try { if (_wakeupEvent != null) { _wakeupEvent.Set(); _wakeupEvent.Dispose(); } } catch { }
            try { _scheduleService.Dispose(); } catch { }
            try { _hotkeyService.Dispose(); } catch { }
            try { _displayEngine.Dispose(); } catch { }
            try { _hwService.Dispose(); } catch { }
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    if (_trayIcon.Icon != null) _trayIcon.Icon.Dispose();
                    _trayIcon.Dispose();
                }
            }
            catch { }
            try { _osdWindow.Close(); } catch { }
            try { _flyoutWindow.Close(); } catch { }
            try
            {
                _mainWindow.PrepareRealClose();
                _mainWindow.Close();
            }
            catch { }
        }
    }
}
