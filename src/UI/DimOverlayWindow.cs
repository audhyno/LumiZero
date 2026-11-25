using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using LumiZero.Native;

namespace LumiZero.UI
{
    public class DimOverlayManager : IDisposable
    {
        private readonly List<Window> _overlays = new List<Window>();
        private bool _excludeFromCapture = true;
        private bool _disposed;

        public void SetExcludeFromCapture(bool exclude)
        {
            _excludeFromCapture = exclude;
            foreach (var w in _overlays)
            {
                ApplyAffinity(w, exclude);
            }
        }

        public void Apply(double softwareFactor, double rMul, double gMul, double bMul, bool active)
        {
            if (_disposed) return;

            if (!active || (softwareFactor >= 0.999 && rMul >= 0.999 && gMul >= 0.999 && bMul >= 0.999))
            {
                HideAll();
                return;
            }

            EnsureOverlaysCreated();

            // Compute blended darkness + warm tint for overlay fallback mode
            double dimOpacity = 1.0 - Math.Max(0.0, Math.Min(1.0, softwareFactor));
            double warmthStrength = Math.Max(0.0, 1.0 - bMul); // 0 at 6500K, ~0.85 at 1800K

            Color overlayColor;
            double finalAlpha;

            if (dimOpacity >= 0.995)
            {
                overlayColor = Color.FromRgb(0, 0, 0);
                finalAlpha = 1.0;
            }
            else if (warmthStrength > 0.02 && dimOpacity < 0.7)
            {
                // Blend amber warmth with black dim
                double warmAlpha = warmthStrength * 0.42;
                finalAlpha = Math.Min(0.99, dimOpacity + warmAlpha * (1.0 - dimOpacity));
                double warmRatio = warmAlpha / Math.Max(0.001, finalAlpha);
                byte rr = (byte)Math.Round(255 * warmRatio * 0.85);
                byte gg = (byte)Math.Round(135 * warmRatio * 0.70);
                byte bb = (byte)Math.Round(25 * warmRatio * 0.30);
                overlayColor = Color.FromRgb(rr, gg, bb);
            }
            else
            {
                overlayColor = Color.FromRgb(0, 0, 0);
                finalAlpha = Math.Max(0.0, Math.Min(1.0, dimOpacity));
            }

            byte a = (byte)Math.Round(finalAlpha * 255.0);
            var brush = new SolidColorBrush(Color.FromArgb(a, overlayColor.R, overlayColor.G, overlayColor.B));
            brush.Freeze();

            foreach (var w in _overlays)
            {
                w.Background = brush;
                if (!w.IsVisible)
                {
                    w.Show();
                    ConfigureOverlayWin32(w);
                }
                else
                {
                    EnsureTopmost(w);
                }
            }
        }

        public void RefreshMonitors()
        {
            HideAll();
            foreach (var w in _overlays)
            {
                try { w.Close(); } catch { }
            }
            _overlays.Clear();
        }

        public void HideAll()
        {
            foreach (var w in _overlays)
            {
                try
                {
                    if (w.IsVisible) w.Hide();
                }
                catch { }
            }
        }

        private void EnsureOverlaysCreated()
        {
            if (_overlays.Count > 0) return;

            // Cover entire virtual screen across all monitors
            var w = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                ResizeMode = ResizeMode.NoResize,
                IsHitTestVisible = false,
                Left = SystemParameters.VirtualScreenLeft - 4,
                Top = SystemParameters.VirtualScreenTop - 4,
                Width = SystemParameters.VirtualScreenWidth + 8,
                Height = SystemParameters.VirtualScreenHeight + 8,
                Title = "LumiZeroOverlay"
            };
            w.SourceInitialized += (s, e) => ConfigureOverlayWin32(w);
            _overlays.Add(w);
        }

        private void ConfigureOverlayWin32(Window w)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                int exStyle = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
                exStyle |= Win32Interop.WS_EX_TRANSPARENT
                        | Win32Interop.WS_EX_TOOLWINDOW
                        | Win32Interop.WS_EX_NOACTIVATE
                        | Win32Interop.WS_EX_LAYERED
                        | Win32Interop.WS_EX_TOPMOST;
                Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, exStyle);
                ApplyAffinity(w, _excludeFromCapture);
                EnsureTopmost(w);
            }
            catch { }
        }

        private void ApplyAffinity(Window w, bool exclude)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                Win32Interop.SetWindowDisplayAffinity(hwnd,
                    exclude ? Win32Interop.WDA_EXCLUDEFROMCAPTURE : Win32Interop.WDA_NONE);
            }
            catch { }
        }

        private void EnsureTopmost(Window w)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                Win32Interop.SetWindowPos(
                    hwnd,
                    Win32Interop.HWND_TOPMOST,
                    0, 0, 0, 0,
                    Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            RefreshMonitors();
        }
    }
}
