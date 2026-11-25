using System;
using System.Collections.Generic;
using System.Management;
using System.Threading;
using LumiZero.Native;

namespace LumiZero.Services
{
    public class HardwareBrightnessService : IDisposable
    {
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly Thread _workerThread;
        private ManagementEventWatcher _wmiWatcher;

        private volatile bool _disposed;
        private int _pendingTarget = -1;
        private volatile bool _controlExternal = true;
        private volatile int _lastAppliedHw = -1;
        private long _suppressExternalUntilTicks;

        public bool IsWmiSupported { get; private set; }
        public int LastKnownHardwareBrightness { get; private set; }
        public int ExternalMonitorCount { get; private set; }

        public event Action<int> ExternalHardwareBrightnessChanged;

        public HardwareBrightnessService()
        {
            LastKnownHardwareBrightness = ReadCurrentWmiBrightness();
            IsWmiSupported = LastKnownHardwareBrightness >= 0;
            if (!IsWmiSupported) LastKnownHardwareBrightness = 50;

            _workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "LumiZero.HwBrightnessWorker"
            };
            _workerThread.Start();

            StartWmiWatcher();
        }

        public bool ControlExternalMonitors
        {
            get { return _controlExternal; }
            set { _controlExternal = value; }
        }

        public void SetHardwareBrightnessAsync(int level0To100)
        {
            if (_disposed) return;
            int clamped = Math.Max(0, Math.Min(100, level0To100));
            Interlocked.Exchange(ref _pendingTarget, clamped);
            // Suppress echo notifications from our own WMI write for 450ms
            Interlocked.Exchange(ref _suppressExternalUntilTicks, DateTime.UtcNow.AddMilliseconds(450).Ticks);
            _signal.Set();
        }

        public int ReadCurrentWmiBrightness()
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\wmi");
                scope.Connect();
                using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness")))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        using (obj)
                        {
                            return Convert.ToInt32(obj["CurrentBrightness"]);
                        }
                    }
                }
            }
            catch
            {
                // WMI brightness unavailable (e.g., desktop PC)
            }
            return -1;
        }

        private void WorkerLoop()
        {
            ManagementScope wmiScope = null;
            try
            {
                wmiScope = new ManagementScope(@"\\.\root\wmi");
                wmiScope.Connect();
            }
            catch
            {
                wmiScope = null;
            }

            while (!_disposed)
            {
                _signal.WaitOne(1000);
                if (_disposed) break;

                int target = Interlocked.Exchange(ref _pendingTarget, -1);
                if (target < 0) continue;

                // Drain any immediate rapid updates so we only apply the newest target
                if (target == _lastAppliedHw) continue;

                Interlocked.Exchange(ref _suppressExternalUntilTicks, DateTime.UtcNow.AddMilliseconds(450).Ticks);

                if (IsWmiSupported && wmiScope != null)
                {
                    ApplyWmiBrightness(wmiScope, (byte)target);
                }

                if (_controlExternal)
                {
                    ApplyExternalDdcBrightness(target);
                }

                _lastAppliedHw = target;
                LastKnownHardwareBrightness = target;
            }
        }

        private void ApplyWmiBrightness(ManagementScope scope, byte level)
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM WmiMonitorBrightnessMethods")))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        using (obj)
                        {
                            obj.InvokeMethod("WmiSetBrightness", new object[] { (uint)0, level });
                        }
                    }
                }
            }
            catch
            {
                // Ignore transient WMI errors during sleep/display switch
            }
        }

        private void ApplyExternalDdcBrightness(int percent)
        {
            int count = 0;
            try
            {
                var monitors = new List<IntPtr>();
                Win32Interop.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
                    delegate (IntPtr hMon, IntPtr hdc, ref Win32Interop.RECT rect, IntPtr data)
                    {
                        monitors.Add(hMon);
                        return true;
                    }, IntPtr.Zero);

                foreach (var hMon in monitors)
                {
                    uint num = 0;
                    if (!Win32Interop.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out num) || num == 0)
                        continue;

                    var phys = new Win32Interop.PHYSICAL_MONITOR[num];
                    if (!Win32Interop.GetPhysicalMonitorsFromHMONITOR(hMon, num, phys))
                        continue;

                    try
                    {
                        for (int i = 0; i < num; i++)
                        {
                            uint min, cur, max;
                            if (Win32Interop.GetMonitorBrightness(phys[i].hPhysicalMonitor, out min, out cur, out max) && max > min)
                            {
                                count++;
                                uint scaled = min + (uint)Math.Round((max - min) * (percent / 100.0));
                                Win32Interop.SetMonitorBrightness(phys[i].hPhysicalMonitor, scaled);
                            }
                        }
                    }
                    finally
                    {
                        Win32Interop.DestroyPhysicalMonitors(num, phys);
                    }
                }
            }
            catch
            {
                // External DDC/CI optional
            }
            ExternalMonitorCount = count;
        }

        private void StartWmiWatcher()
        {
            if (!IsWmiSupported) return;
            try
            {
                var scope = new ManagementScope(@"\\.\root\wmi");
                scope.Connect();
                var query = new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent");
                _wmiWatcher = new ManagementEventWatcher(scope, query);
                _wmiWatcher.EventArrived += OnWmiBrightnessEvent;
                _wmiWatcher.Start();
            }
            catch
            {
                _wmiWatcher = null;
            }
        }

        private void OnWmiBrightnessEvent(object sender, EventArrivedEventArgs e)
        {
            if (_disposed) return;
            try
            {
                int newLevel = Convert.ToInt32(e.NewEvent["Brightness"]);
                LastKnownHardwareBrightness = newLevel;

                long suppressUntil = Interlocked.Read(ref _suppressExternalUntilTicks);
                if (DateTime.UtcNow.Ticks < suppressUntil)
                {
                    return;
                }

                _lastAppliedHw = newLevel;
                var handler = ExternalHardwareBrightnessChanged;
                if (handler != null)
                {
                    handler(newLevel);
                }
            }
            catch { }
        }

        public void ForceResyncHardware(int level0To100)
        {
            _lastAppliedHw = -1;
            SetHardwareBrightnessAsync(level0To100);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_wmiWatcher != null)
                {
                    _wmiWatcher.EventArrived -= OnWmiBrightnessEvent;
                    _wmiWatcher.Stop();
                    _wmiWatcher.Dispose();
                    _wmiWatcher = null;
                }
            }
            catch { }
            try { _signal.Set(); } catch { }
            try { _workerThread.Join(500); } catch { }
            try { _signal.Dispose(); } catch { }
        }
    }
}
