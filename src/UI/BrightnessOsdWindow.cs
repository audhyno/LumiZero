using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LumiZero.Models;
using LumiZero.Native;

namespace LumiZero.UI
{
    public class BrightnessOsdWindow : Window
    {
        private readonly Border _pillBorder;
        private readonly ContentControl _iconHost;
        private readonly Grid _barContainer;
        private readonly Border _barFill;
        private readonly Border _splitNotch;
        private readonly TextBlock _valueText;
        private readonly Border _badgeBorder;
        private readonly TextBlock _badgeText;
        private readonly DispatcherTimer _hideTimer;

        private bool _win32Styled;
        private double _barTrackWidth = 128.0;
        private double _lastBarRatio = 0.5;
        private double _lastSplitRatio = 0.3;
        private bool _lastBarAllowZero;

        public BrightnessOsdWindow()
        {
            Width = 244;
            Height = 64;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false;
            Opacity = 0.0;
            Title = "LumiZeroOSD";

            _pillBorder = new Border
            {
                Margin = new Thickness(12, 10, 12, 10),
                CornerRadius = new CornerRadius(10),
                Background = Theme.Freeze(Color.FromArgb(236, 26, 29, 35)),
                BorderBrush = Theme.Freeze(Color.FromArgb(50, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(13, 0, 13, 0),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 14,
                    ShadowDepth = 3,
                    Opacity = 0.42
                }
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _iconHost = new ContentControl
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_iconHost, 0);
            row.Children.Add(_iconHost);

            // Compact Windows 11-style progress bar
            _barContainer = new Grid
            {
                Height = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 10, 0)
            };

            var barBg = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = Theme.Freeze(Color.FromArgb(72, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center
            };
            _barContainer.Children.Add(barBg);

            _barFill = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Background = Theme.AccentCyan,
                Width = 64
            };
            _barContainer.Children.Add(_barFill);

            // Subtle notch marking hardware 0% boundary
            _splitNotch = new Border
            {
                Width = 1.5,
                Height = 7,
                CornerRadius = new CornerRadius(0.75),
                Background = Theme.Freeze(Color.FromArgb(140, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(38, 0, 0, 0)
            };
            _barContainer.Children.Add(_splitNotch);
            _barContainer.SizeChanged += (s, e) => UpdateBarGeometry();

            Grid.SetColumn(_barContainer, 1);
            row.Children.Add(_barContainer);

            // Compact value + optional micro-badge
            var rightStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                MinWidth = 34
            };

            _valueText = new TextBlock
            {
                Text = "50%",
                FontFamily = Theme.UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            rightStack.Children.Add(_valueText);

            _badgeText = new TextBlock
            {
                Text = "",
                FontFamily = Theme.UiFont,
                FontSize = 7.5,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.AccentCyan
            };
            _badgeBorder = new Border
            {
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3, 0.5, 3, 0.5),
                Margin = new Thickness(0, 1, 0, 0),
                Background = Theme.AccentCyanDim,
                HorizontalAlignment = HorizontalAlignment.Right,
                Visibility = Visibility.Collapsed,
                Child = _badgeText
            };
            rightStack.Children.Add(_badgeBorder);

            Grid.SetColumn(rightStack, 2);
            row.Children.Add(rightStack);

            _pillBorder.Child = row;
            Content = _pillBorder;

            _hideTimer = new DispatcherTimer();
            _hideTimer.Tick += OnHideTimerTick;

            SourceInitialized += (s, e) => ApplyWin32NoActivateStyles();
        }

        public void ShowBrightness(int percent, int splitPercent, bool isPaused, AppSettings settings)
        {
            if (settings == null || !settings.ShowOsd) return;

            percent = Math.Max(0, Math.Min(100, percent));
            bool isUltraDim = !isPaused && percent < splitPercent;
            bool isZero = !isPaused && percent == 0;

            string iconKey = isPaused ? "pause" : (isZero ? "zero" : (isUltraDim ? "moon" : "sun"));
            Brush accent = isPaused
                ? Theme.TextSecondary
                : (isUltraDim ? Theme.AccentUltraDim : Theme.AccentCyan);

            _iconHost.Content = Theme.CreateVectorIcon(iconKey, 16, accent);
            _valueText.Text = percent + "%";
            _barFill.Background = accent;

            _splitNotch.Visibility = Visibility.Visible;
            _lastBarRatio = percent / 100.0;
            _lastSplitRatio = splitPercent / 100.0;
            _lastBarAllowZero = (percent == 0);
            UpdateBarGeometry();

            if (isPaused)
            {
                _badgeText.Text = "PAUSE";
                _badgeText.Foreground = Theme.TextSecondary;
                _badgeBorder.Background = Theme.Freeze(Color.FromArgb(40, 148, 163, 184));
                _badgeBorder.Visibility = Visibility.Visible;
            }
            else if (isZero)
            {
                _badgeText.Text = "ZERO";
                _badgeText.Foreground = Theme.AccentUltraDim;
                _badgeBorder.Background = Theme.AccentUltraDimBg;
                _badgeBorder.Visibility = Visibility.Visible;
            }
            else if (isUltraDim)
            {
                _badgeText.Text = "DIM";
                _badgeText.Foreground = Theme.AccentUltraDim;
                _badgeBorder.Background = Theme.AccentUltraDimBg;
                _badgeBorder.Visibility = Visibility.Visible;
            }
            else
            {
                _badgeBorder.Visibility = Visibility.Collapsed;
            }

            ShowAndScheduleHide(settings);
        }

        public void ShowColorTemp(int kelvin, AppSettings settings)
        {
            if (settings == null || !settings.ShowOsd) return;

            kelvin = Math.Max(1800, Math.Min(6500, kelvin));
            double ratio = (kelvin - 1800.0) / (6500.0 - 1800.0);

            _iconHost.Content = Theme.CreateVectorIcon("warm", 16, Theme.AccentWarm);
            _valueText.Text = kelvin + "K";
            _barFill.Background = Theme.CreateWarmCoolBrush();
            _splitNotch.Visibility = Visibility.Collapsed;

            _lastBarRatio = ratio;
            _lastBarAllowZero = false;
            UpdateBarGeometry();

            _badgeText.Text = kelvin <= 3500 ? "WARM" : (kelvin >= 6000 ? "COOL" : "TEMP");
            _badgeText.Foreground = Theme.AccentWarm;
            _badgeBorder.Background = Theme.Freeze(Color.FromArgb(42, 245, 158, 11));
            _badgeBorder.Visibility = Visibility.Visible;

            ShowAndScheduleHide(settings);
        }

        public void ShowStatusToast(string label, string badge, string iconKey, Brush accent, AppSettings settings)
        {
            if (settings == null || !settings.ShowOsd) return;

            _iconHost.Content = Theme.CreateVectorIcon(iconKey, 16, accent);
            _valueText.Text = label;
            _barFill.Background = accent;
            _splitNotch.Visibility = Visibility.Collapsed;
            double trackW = _barContainer.ActualWidth > 40 ? _barContainer.ActualWidth : _barTrackWidth;
            _barFill.Width = trackW;

            _badgeText.Text = badge;
            _badgeText.Foreground = accent;
            _badgeBorder.Background = Theme.Freeze(Color.FromArgb(40, 255, 255, 255));
            _badgeBorder.Visibility = Visibility.Visible;

            ShowAndScheduleHide(settings);
        }

        private void UpdateBarGeometry()
        {
            double trackW = _barContainer.ActualWidth > 40 ? _barContainer.ActualWidth : _barTrackWidth;
            _barFill.Width = _lastBarAllowZero ? 0 : Math.Max(4, trackW * _lastBarRatio);
            _splitNotch.Margin = new Thickness(Math.Max(0, trackW * _lastSplitRatio - 1), 0, 0, 0);
        }

        private void ShowAndScheduleHide(AppSettings settings)
        {
            PositionOnScreen((OsdPosition)settings.OsdPosition);

            if (!IsVisible)
            {
                Show();
                ApplyWin32NoActivateStyles();
            }
            EnsureTopmostWithoutFocus();

            var fadeIn = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(95))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fadeIn);

            _hideTimer.Stop();
            _hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(600, settings.OsdDurationMs));
            _hideTimer.Start();
        }

        private void OnHideTimerTick(object sender, EventArgs e)
        {
            _hideTimer.Stop();
            var fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };
            fadeOut.Completed += (s2, e2) =>
            {
                if (!_hideTimer.IsEnabled && Opacity < 0.05)
                {
                    Hide();
                }
            };
            BeginAnimation(OpacityProperty, fadeOut);
        }

        private void PositionOnScreen(OsdPosition pos)
        {
            var wa = SystemParameters.WorkArea;
            switch (pos)
            {
                case OsdPosition.TopCenter:
                    Left = wa.Left + (wa.Width - Width) / 2.0;
                    Top = wa.Top + 26;
                    break;
                case OsdPosition.TopLeft:
                    Left = wa.Left + 26;
                    Top = wa.Top + 26;
                    break;
                case OsdPosition.BottomRight:
                    Left = wa.Right - Width - 20;
                    Top = wa.Bottom - Height - 14;
                    break;
                case OsdPosition.BottomCenter:
                default:
                    // Native Windows 11 brightness OSD position (bottom center above taskbar)
                    Left = wa.Left + (wa.Width - Width) / 2.0;
                    Top = wa.Bottom - Height - 12;
                    break;
            }
        }

        private void ApplyWin32NoActivateStyles()
        {
            if (_win32Styled) return;
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int exStyle = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
                exStyle |= Win32Interop.WS_EX_TRANSPARENT
                        | Win32Interop.WS_EX_TOOLWINDOW
                        | Win32Interop.WS_EX_NOACTIVATE
                        | Win32Interop.WS_EX_TOPMOST;
                Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, exStyle);
                _win32Styled = true;
            }
            catch { }
        }

        private void EnsureTopmostWithoutFocus()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                Win32Interop.SetWindowPos(
                    hwnd,
                    Win32Interop.HWND_TOPMOST,
                    0, 0, 0, 0,
                    Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
            }
            catch { }
        }
    }
}
