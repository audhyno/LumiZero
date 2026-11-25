using System;
using System.Windows.Threading;
using Microsoft.Win32;
using LumiZero.Models;
using LumiZero.Native;
using LumiZero.UI;

namespace LumiZero.Services
{
    public struct BrightnessDecomposition
    {
        public int VirtualBrightness;
        public int HardwarePercent;
        public double SoftwareFactor;
        public bool IsUltraDimZone;
        public bool IsTrueZero;
    }

    public class DisplayEngineService : IDisposable
    {
        private readonly HardwareBrightnessService _hwService;
        private readonly DimOverlayManager _overlayManager;
        private readonly DispatcherTimer _watchdogTimer;

        private bool _magInitialized;
        private bool _disposed;
        private float[] _lastAppliedMatrix;

        public bool IsDwmMatrixSupported { get { return _magInitialized; } }
        public BrightnessDecomposition LastDecomposition { get; private set; }

        public DisplayEngineService(HardwareBrightnessService hwService)
        {
            _hwService = hwService;
            _overlayManager = new DimOverlayManager();

            try
            {
                _magInitialized = Win32Interop.MagInitialize();
            }
            catch
            {
                _magInitialized = false;
            }

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            _watchdogTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3.0)
            };
            _watchdogTimer.Tick += OnWatchdogTick;
            _watchdogTimer.Start();
        }

        public event Action ReapplyRequested;

        public BrightnessDecomposition ComputeDecomposition(AppSettings settings)
        {
            var res = new BrightnessDecomposition
            {
                VirtualBrightness = settings.Brightness,
                HardwarePercent = 100,
                SoftwareFactor = 1.0,
                IsUltraDimZone = false,
                IsTrueZero = false
            };

            if (settings.IsPaused)
            {
                res.HardwarePercent = _hwService.LastKnownHardwareBrightness;
                res.SoftwareFactor = 1.0;
                return res;
            }

            int v = Math.Max(0, Math.Min(100, settings.Brightness));
            int split = Math.Max(10, Math.Min(60, settings.HardwareSplitPercent));

            if (!_hwService.IsWmiSupported)
            {
                // Desktop / monitor without WMI: entire 0..100 scale uses software dimming
                res.HardwarePercent = v;
                if (v == 0)
                {
                    res.SoftwareFactor = settings.AllowTrueZeroBlackout ? 0.0 : 0.05;
                    res.IsTrueZero = settings.AllowTrueZeroBlackout;
                    res.IsUltraDimZone = true;
                }
                else
                {
                    double t = v / 100.0;
                    res.SoftwareFactor = 0.05 + 0.95 * Math.Pow(t, 0.85);
                    res.IsUltraDimZone = v < split;
                }
                return res;
            }

            if (v >= split)
            {
                // Hardware backlight zone: split..100 -> HW 0..100, SW stays 1.00
                double frac = (v - split) / (double)(100 - split);
                res.HardwarePercent = (int)Math.Round(frac * 100.0);
                res.SoftwareFactor = 1.0;
                res.IsUltraDimZone = false;
                res.IsTrueZero = false;
            }
            else
            {
                // Ultra-Dim software zone: HW pinned at 0, SW smoothly drops from 1.0 to 0.0
                res.HardwarePercent = 0;
                res.IsUltraDimZone = true;

                if (v == 0)
                {
                    res.IsTrueZero = settings.AllowTrueZeroBlackout;
                    res.SoftwareFactor = settings.AllowTrueZeroBlackout ? 0.0 : 0.05;
                }
                else
                {
                    double t = v / (double)split; // (0, 1)
                    // Perceptually smooth curve: 1% is whisper-visible (~0.08), 30% connects cleanly to 1.0
                    res.SoftwareFactor = 0.045 + 0.955 * Math.Pow(t, 0.82);
                    res.IsTrueZero = false;
                }
            }

            return res;
        }

        public int HardwareToVirtualBrightness(int hwPercent, AppSettings settings)
        {
            int split = Math.Max(10, Math.Min(60, settings.HardwareSplitPercent));
            int clamped = Math.Max(0, Math.Min(100, hwPercent));
            return (int)Math.Round(split + (clamped / 100.0) * (100 - split));
        }

        public void Apply(AppSettings settings, bool updateHardware = true)
        {
            if (_disposed) return;

            _hwService.ControlExternalMonitors = settings.ControlExternalMonitors;
            _overlayManager.SetExcludeFromCapture(settings.OverlayExcludeFromCapture);

            if (settings.IsPaused)
            {
                ResetDwmMatrix();
                _overlayManager.HideAll();
                LastDecomposition = new BrightnessDecomposition
                {
                    VirtualBrightness = settings.Brightness,
                    HardwarePercent = _hwService.LastKnownHardwareBrightness,
                    SoftwareFactor = 1.0,
                    IsUltraDimZone = false,
                    IsTrueZero = false
                };
                return;
            }

            var dec = ComputeDecomposition(settings);
            LastDecomposition = dec;

            if (updateHardware)
            {
                _hwService.SetHardwareBrightnessAsync(dec.HardwarePercent);
            }

            double r, g, b;
            KelvinToRgbMultipliers(settings.ColorTempK, out r, out g, out b);

            bool useDwm = (settings.EngineType == (int)DimmingEngineType.DwmColorMatrix) && _magInitialized;

            if (useDwm)
            {
                _overlayManager.HideAll();
                ApplyDwmColorMatrix((float)(r * dec.SoftwareFactor), (float)(g * dec.SoftwareFactor), (float)(b * dec.SoftwareFactor));
            }
            else
            {
                ResetDwmMatrix();
                _overlayManager.Apply(dec.SoftwareFactor, r, g, b, true);
            }
        }

        private void ApplyDwmColorMatrix(float rScale, float gScale, float bScale)
        {
            if (!_magInitialized) return;

            rScale = Clamp01(rScale);
            gScale = Clamp01(gScale);
            bScale = Clamp01(bScale);

            var matrix = new float[25]
            {
                rScale, 0f,     0f,     0f, 0f,
                0f,     gScale, 0f,     0f, 0f,
                0f,     0f,     bScale, 0f, 0f,
                0f,     0f,     0f,     1f, 0f,
                0f,     0f,     0f,     0f, 1f
            };

            var effect = new Win32Interop.MAGCOLOREFFECT { transform = matrix };
            try
            {
                bool ok = Win32Interop.MagSetFullscreenColorEffect(ref effect);
                if (!ok)
                {
                    // Re-initialize Magnification API if DWM restarted
                    try { Win32Interop.MagUninitialize(); } catch { }
                    _magInitialized = Win32Interop.MagInitialize();
                    if (_magInitialized)
                    {
                        Win32Interop.MagSetFullscreenColorEffect(ref effect);
                    }
                }
                _lastAppliedMatrix = matrix;
            }
            catch { }
        }

        public void ResetDwmMatrix()
        {
            if (!_magInitialized) return;
            var identity = new float[25]
            {
                1f, 0f, 0f, 0f, 0f,
                0f, 1f, 0f, 0f, 0f,
                0f, 0f, 1f, 0f, 0f,
                0f, 0f, 0f, 1f, 0f,
                0f, 0f, 0f, 0f, 1f
            };
            var effect = new Win32Interop.MAGCOLOREFFECT { transform = identity };
            try
            {
                Win32Interop.MagSetFullscreenColorEffect(ref effect);
                _lastAppliedMatrix = identity;
            }
            catch { }
        }

        public static void KelvinToRgbMultipliers(int kelvin, out double r, out double g, out double b)
        {
            if (kelvin >= 6500)
            {
                r = 1.0; g = 1.0; b = 1.0;
                return;
            }

            double temp = Math.Max(1500, Math.Min(6500, kelvin)) / 100.0;

            // Tanner Helland blackbody approximation normalized to 6500K = (1, 1, 1)
            r = 1.0;

            double gRaw = 99.4708025861 * Math.Log(temp) - 161.1195681661;
            double g65 = 99.4708025861 * Math.Log(65.0) - 161.1195681661;
            g = Clamp01Double(gRaw / g65);

            double bRaw;
            if (temp <= 19.0)
            {
                bRaw = 0.0;
            }
            else
            {
                bRaw = 138.5177312231 * Math.Log(temp - 10.0) - 305.0447927307;
            }
            double b65 = 138.5177312231 * Math.Log(55.0) - 305.0447927307;
            b = Clamp01Double(bRaw / b65);
        }

        private void OnWatchdogTick(object sender, EventArgs e)
        {
            if (_disposed || !_magInitialized || _lastAppliedMatrix == null) return;
            try
            {
                // Verify DWM hasn't silently dropped our fullscreen matrix (e.g. after UAC or GPU reset)
                Win32Interop.MAGCOLOREFFECT current;
                if (Win32Interop.MagGetFullscreenColorEffect(out current) && current.transform != null && current.transform.Length == 25)
                {
                    if (Math.Abs(current.transform[0] - _lastAppliedMatrix[0]) > 0.02f ||
                        Math.Abs(current.transform[6] - _lastAppliedMatrix[6]) > 0.02f ||
                        Math.Abs(current.transform[12] - _lastAppliedMatrix[12]) > 0.02f)
                    {
                        var desired = new Win32Interop.MAGCOLOREFFECT { transform = (float[])_lastAppliedMatrix.Clone() };
                        Win32Interop.MagSetFullscreenColorEffect(ref desired);
                    }
                }
            }
            catch { }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                RaiseReapply();
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect)
            {
                RaiseReapply();
            }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            _overlayManager.RefreshMonitors();
            RaiseReapply();
        }

        private void RaiseReapply()
        {
            var handler = ReapplyRequested;
            if (handler != null) handler();
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static double Clamp01Double(double v)
        {
            if (v < 0.0) return 0.0;
            if (v > 1.0) return 1.0;
            return v;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try { _watchdogTimer.Stop(); } catch { }
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

            try
            {
                ResetDwmMatrix();
                if (_magInitialized)
                {
                    Win32Interop.MagUninitialize();
                    _magInitialized = false;
                }
            }
            catch { }

            _overlayManager.Dispose();
        }
    }
}
