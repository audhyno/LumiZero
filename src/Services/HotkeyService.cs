using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using LumiZero.Models;
using LumiZero.Native;

namespace LumiZero.Services
{
    public enum HotkeyAction
    {
        Dim = 1,
        Brighten = 2,
        DimFine = 3,
        BrightenFine = 4,
        Warmer = 5,
        Cooler = 6,
        ToggleZero = 7,
        TogglePause = 8,
        PanicRestore = 9
    }

    public class HotkeyStatusInfo
    {
        public HotkeyAction Action { get; set; }
        public string BindingText { get; set; }
        public bool RegisteredViaKernel { get; set; }
        public bool RegisteredViaHook { get; set; }
        public bool IsActive { get { return RegisteredViaKernel || RegisteredViaHook; } }
    }

    public class HotkeyService : IDisposable
    {
        public const string MessageWindowTitle = "LumiZero_IPC_MessageHost_v1";

        private readonly Dispatcher _dispatcher;
        private readonly Window _hostWindow;
        private HwndSource _hwndSource;
        private IntPtr _hwnd = IntPtr.Zero;

        // Low-level hook fallback / priority
        private IntPtr _llHookHandle = IntPtr.Zero;
        private Win32Interop.LowLevelKeyboardProc _llHookProc;
        private readonly List<Tuple<HotkeyAction, int, int>> _hookBindings = new List<Tuple<HotkeyAction, int, int>>();

        // HID Raw Input preparsed data cache
        private readonly Dictionary<IntPtr, IntPtr> _hidPreparsedCache = new Dictionary<IntPtr, IntPtr>();
        private bool _rawInputRegistered;
        private bool _interceptHardwareKeys = true;

        private bool _suspended;
        private bool _disposed;
        private AppSettings _currentSettings;

        public Dictionary<HotkeyAction, HotkeyStatusInfo> StatusMap { get; private set; }
        public bool IsRawInputActive { get { return _rawInputRegistered; } }

        public event Action<HotkeyAction> HotkeyTriggered;
        public event Action<int> HardwareBrightnessKeyPressed; // -1 = down, +1 = up
        public event Action ShowDashboardRequested;

        public HotkeyService(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            StatusMap = new Dictionary<HotkeyAction, HotkeyStatusInfo>();

            // Hidden Win32 message-only-style host window for WM_HOTKEY, WM_INPUT, and single-instance IPC
            _hostWindow = new Window
            {
                Width = 0,
                Height = 0,
                Left = -32000,
                Top = -32000,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                ShowActivated = false,
                Title = MessageWindowTitle,
                Visibility = Visibility.Hidden
            };

            var helper = new WindowInteropHelper(_hostWindow);
            _hwnd = helper.EnsureHandle();
            _hwndSource = HwndSource.FromHwnd(_hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
            }

            RegisterConsumerRawInput();
        }

        public void ApplySettings(AppSettings settings)
        {
            _currentSettings = settings;
            _interceptHardwareKeys = settings.InterceptHardwareBrightnessKeys;
            if (!_suspended)
            {
                RegisterAll(settings);
            }
        }

        public void SuspendHotkeys()
        {
            _suspended = true;
            UnregisterAll();
        }

        public void ResumeHotkeys()
        {
            _suspended = false;
            if (_currentSettings != null)
            {
                RegisterAll(_currentSettings);
            }
        }

        private void RegisterAll(AppSettings s)
        {
            UnregisterAll();
            StatusMap.Clear();
            _hookBindings.Clear();

            bool preferHook = s.PreferLowLevelHook;

            RegisterSingle(HotkeyAction.Dim, s.HotkeyDim, allowRepeat: true, preferHook: preferHook);
            RegisterSingle(HotkeyAction.Brighten, s.HotkeyBrighten, allowRepeat: true, preferHook: preferHook);

            if (s.EnableShiftFineStep)
            {
                if (s.HotkeyDim != null && !s.HotkeyDim.IsEmpty && (s.HotkeyDim.Modifiers & (int)Win32Interop.MOD_SHIFT) == 0)
                {
                    var fineDim = new HotkeyBinding(s.HotkeyDim.VirtualKey, s.HotkeyDim.Modifiers | (int)Win32Interop.MOD_SHIFT);
                    RegisterSingle(HotkeyAction.DimFine, fineDim, allowRepeat: true, preferHook: preferHook);
                }
                if (s.HotkeyBrighten != null && !s.HotkeyBrighten.IsEmpty && (s.HotkeyBrighten.Modifiers & (int)Win32Interop.MOD_SHIFT) == 0)
                {
                    var fineUp = new HotkeyBinding(s.HotkeyBrighten.VirtualKey, s.HotkeyBrighten.Modifiers | (int)Win32Interop.MOD_SHIFT);
                    RegisterSingle(HotkeyAction.BrightenFine, fineUp, allowRepeat: true, preferHook: preferHook);
                }
            }

            RegisterSingle(HotkeyAction.Warmer, s.HotkeyWarmer, allowRepeat: true, preferHook: preferHook);
            RegisterSingle(HotkeyAction.Cooler, s.HotkeyCooler, allowRepeat: true, preferHook: preferHook);
            RegisterSingle(HotkeyAction.ToggleZero, s.HotkeyToggleZero, allowRepeat: false, preferHook: preferHook);
            RegisterSingle(HotkeyAction.TogglePause, s.HotkeyTogglePause, allowRepeat: false, preferHook: preferHook);
            RegisterSingle(HotkeyAction.PanicRestore, s.HotkeyPanicRestore, allowRepeat: false, preferHook: false);

            if (_hookBindings.Count > 0)
            {
                InstallLowLevelHook();
            }
        }

        private void RegisterSingle(HotkeyAction action, HotkeyBinding binding, bool allowRepeat, bool preferHook)
        {
            if (binding == null || binding.IsEmpty)
            {
                StatusMap[action] = new HotkeyStatusInfo
                {
                    Action = action,
                    BindingText = "",
                    RegisteredViaKernel = false,
                    RegisteredViaHook = false
                };
                return;
            }

            bool kernelOk = false;
            bool hookOk = false;

            if (!preferHook && _hwnd != IntPtr.Zero)
            {
                uint mods = (uint)binding.Modifiers;
                if (!allowRepeat) mods |= Win32Interop.MOD_NOREPEAT;
                kernelOk = Win32Interop.RegisterHotKey(_hwnd, (int)action, mods, (uint)binding.VirtualKey);
            }

            // Automatic fallback to Low-Level Keyboard Hook if another app already took RegisterHotKey
            // or if user enabled Low-Level Hook Priority Mode
            if (!kernelOk)
            {
                _hookBindings.Add(Tuple.Create(action, binding.VirtualKey, binding.Modifiers));
                hookOk = true;
            }

            StatusMap[action] = new HotkeyStatusInfo
            {
                Action = action,
                BindingText = binding.ToDisplayString(),
                RegisteredViaKernel = kernelOk,
                RegisteredViaHook = hookOk
            };
        }

        private void UnregisterAll()
        {
            if (_hwnd != IntPtr.Zero)
            {
                foreach (HotkeyAction act in Enum.GetValues(typeof(HotkeyAction)))
                {
                    try { Win32Interop.UnregisterHotKey(_hwnd, (int)act); } catch { }
                }
            }
            UninstallLowLevelHook();
            _hookBindings.Clear();
        }

        private void InstallLowLevelHook()
        {
            if (_llHookHandle != IntPtr.Zero) return;
            _llHookProc = LowLevelHookCallback;
            using (var curProcess = Process.GetCurrentProcess())
            using (var curModule = curProcess.MainModule)
            {
                IntPtr hMod = Win32Interop.GetModuleHandle(curModule != null ? curModule.ModuleName : null);
                _llHookHandle = Win32Interop.SetWindowsHookEx(Win32Interop.WH_KEYBOARD_LL, _llHookProc, hMod, 0);
            }
        }

        private void UninstallLowLevelHook()
        {
            if (_llHookHandle != IntPtr.Zero)
            {
                try { Win32Interop.UnhookWindowsHookEx(_llHookHandle); } catch { }
                _llHookHandle = IntPtr.Zero;
            }
        }

        private IntPtr LowLevelHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !_suspended && (wParam == (IntPtr)Win32Interop.WM_KEYDOWN || wParam == (IntPtr)Win32Interop.WM_SYSKEYDOWN))
            {
                var kbd = (Win32Interop.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Win32Interop.KBDLLHOOKSTRUCT));
                int vk = (int)kbd.vkCode;
                int mods = GetCurrentModifiers();

                for (int i = 0; i < _hookBindings.Count; i++)
                {
                    var b = _hookBindings[i];
                    if (b.Item2 == vk && b.Item3 == mods)
                    {
                        var action = b.Item1;
                        _dispatcher.BeginInvoke(new Action(() => RaiseHotkey(action)), DispatcherPriority.Send);
                        return (IntPtr)1; // Swallow keystroke cleanly across all apps
                    }
                }
            }
            return Win32Interop.CallNextHookEx(_llHookHandle, nCode, wParam, lParam);
        }

        private static int GetCurrentModifiers()
        {
            int mods = 0;
            if ((Win32Interop.GetAsyncKeyState(Win32Interop.VK_MENU) & 0x8000) != 0) mods |= (int)Win32Interop.MOD_ALT;
            if ((Win32Interop.GetAsyncKeyState(Win32Interop.VK_CONTROL) & 0x8000) != 0) mods |= (int)Win32Interop.MOD_CONTROL;
            if ((Win32Interop.GetAsyncKeyState(Win32Interop.VK_SHIFT) & 0x8000) != 0) mods |= (int)Win32Interop.MOD_SHIFT;
            if ((Win32Interop.GetAsyncKeyState(Win32Interop.VK_LWIN) & 0x8000) != 0 ||
                (Win32Interop.GetAsyncKeyState(Win32Interop.VK_RWIN) & 0x8000) != 0) mods |= (int)Win32Interop.MOD_WIN;
            return mods;
        }

        private void RegisterConsumerRawInput()
        {
            if (_hwnd == IntPtr.Zero) return;
            try
            {
                var devices = new Win32Interop.RAWINPUTDEVICE[1];
                devices[0].usUsagePage = Win32Interop.HID_USAGE_PAGE_CONSUMER;
                devices[0].usUsage = Win32Interop.HID_USAGE_CONSUMER_CONTROL;
                devices[0].dwFlags = Win32Interop.RIDEV_INPUTSINK;
                devices[0].hwndTarget = _hwnd;

                _rawInputRegistered = Win32Interop.RegisterRawInputDevices(
                    devices,
                    (uint)devices.Length,
                    (uint)Marshal.SizeOf(typeof(Win32Interop.RAWINPUTDEVICE)));
            }
            catch
            {
                _rawInputRegistered = false;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32Interop.WM_HOTKEY && !_suspended)
            {
                int id = wParam.ToInt32();
                if (Enum.IsDefined(typeof(HotkeyAction), id))
                {
                    RaiseHotkey((HotkeyAction)id);
                    handled = true;
                }
            }
            else if (msg == Win32Interop.WM_INPUT && _interceptHardwareKeys && !_suspended)
            {
                ProcessRawHidInput(lParam);
            }
            else if (msg == Win32Interop.WM_APP_SHOW_DASHBOARD)
            {
                var showHandler = ShowDashboardRequested;
                if (showHandler != null) showHandler();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void ProcessRawHidInput(IntPtr hRawInput)
        {
            uint dwSize = 0;
            uint headerSize = (uint)Marshal.SizeOf(typeof(Win32Interop.RAWINPUTHEADER));
            if (Win32Interop.GetRawInputData(hRawInput, Win32Interop.RID_INPUT, IntPtr.Zero, ref dwSize, headerSize) != 0 || dwSize == 0)
                return;

            IntPtr buffer = Marshal.AllocHGlobal((int)dwSize);
            try
            {
                if (Win32Interop.GetRawInputData(hRawInput, Win32Interop.RID_INPUT, buffer, ref dwSize, headerSize) != dwSize)
                    return;

                var header = (Win32Interop.RAWINPUTHEADER)Marshal.PtrToStructure(buffer, typeof(Win32Interop.RAWINPUTHEADER));
                if (header.dwType != Win32Interop.RIM_TYPEHID)
                    return;

                IntPtr hidPtr = IntPtr.Add(buffer, (int)headerSize);
                var rawHid = (Win32Interop.RAWHID)Marshal.PtrToStructure(hidPtr, typeof(Win32Interop.RAWHID));
                if (rawHid.dwSizeHid == 0 || rawHid.dwCount == 0)
                    return;

                IntPtr preparsed = GetOrCachePreparsedData(header.hDevice);
                if (preparsed == IntPtr.Zero)
                    return;

                int dataOffset = (int)headerSize + Marshal.SizeOf(typeof(Win32Interop.RAWHID));
                byte[] report = new byte[rawHid.dwSizeHid];
                ushort[] usages = new ushort[16];

                for (uint i = 0; i < rawHid.dwCount; i++)
                {
                    int reportStart = dataOffset + (int)(i * rawHid.dwSizeHid);
                    if (reportStart + rawHid.dwSizeHid > dwSize) break;
                    Marshal.Copy(IntPtr.Add(buffer, reportStart), report, 0, (int)rawHid.dwSizeHid);

                    uint usageLen = (uint)usages.Length;
                    int status = Win32Interop.HidP_GetUsages(
                        0,
                        Win32Interop.HID_USAGE_PAGE_CONSUMER,
                        0,
                        usages,
                        ref usageLen,
                        preparsed,
                        report,
                        rawHid.dwSizeHid);

                    if (status >= 0 && usageLen > 0)
                    {
                        for (uint u = 0; u < usageLen; u++)
                        {
                            if (usages[u] == Win32Interop.HID_USAGE_BRIGHTNESS_DOWN)
                            {
                                var h = HardwareBrightnessKeyPressed;
                                if (h != null) h(-1);
                            }
                            else if (usages[u] == Win32Interop.HID_USAGE_BRIGHTNESS_UP)
                            {
                                var h = HardwareBrightnessKeyPressed;
                                if (h != null) h(+1);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Never crash on malformed HID packets
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private IntPtr GetOrCachePreparsedData(IntPtr hDevice)
        {
            IntPtr cached;
            if (_hidPreparsedCache.TryGetValue(hDevice, out cached))
                return cached;

            uint size = 0;
            Win32Interop.GetRawInputDeviceInfo(hDevice, Win32Interop.RIDI_PREPARSEDDATA, IntPtr.Zero, ref size);
            if (size == 0)
            {
                _hidPreparsedCache[hDevice] = IntPtr.Zero;
                return IntPtr.Zero;
            }

            IntPtr ptr = Marshal.AllocHGlobal((int)size);
            if (Win32Interop.GetRawInputDeviceInfo(hDevice, Win32Interop.RIDI_PREPARSEDDATA, ptr, ref size) == unchecked((uint)-1))
            {
                Marshal.FreeHGlobal(ptr);
                _hidPreparsedCache[hDevice] = IntPtr.Zero;
                return IntPtr.Zero;
            }

            _hidPreparsedCache[hDevice] = ptr;
            return ptr;
        }

        private void RaiseHotkey(HotkeyAction action)
        {
            var handler = HotkeyTriggered;
            if (handler != null) handler(action);
        }

        public static bool NotifyExistingInstance()
        {
            IntPtr existing = Win32Interop.FindWindow(null, MessageWindowTitle);
            if (existing != IntPtr.Zero)
            {
                Win32Interop.PostMessage(existing, Win32Interop.WM_APP_SHOW_DASHBOARD, IntPtr.Zero, IntPtr.Zero);
                return true;
            }
            return false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            UnregisterAll();

            foreach (var kv in _hidPreparsedCache)
            {
                if (kv.Value != IntPtr.Zero)
                {
                    try { Marshal.FreeHGlobal(kv.Value); } catch { }
                }
            }
            _hidPreparsedCache.Clear();

            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
            try { _hostWindow.Close(); } catch { }
        }
    }
}
