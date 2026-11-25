using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using LumiZero.Models;
using LumiZero.Services;

namespace LumiZero.UI
{
    public class TrayFlyoutWindow : Window
    {
        private readonly Slider _brightnessSlider;
        private readonly Slider _tempSlider;
        private readonly TextBlock _brightnessValText;
        private readonly TextBlock _tempValText;
        private readonly TextBlock _zoneInfoText;
        private readonly Button _pauseBtn;
        private readonly Button _openDashBtn;

        private bool _updatingUi;
        private AppSettings _settings;

        public event Action<int> BrightnessChanged;
        public event Action<int> ColorTempChanged;
        public event Action PauseToggled;
        public event Action<string> PresetSelected;
        public event Action OpenDashboardClicked;

        public TrayFlyoutWindow()
        {
            Width = 340;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Title = "LumiZero Quick Control";

            var btnStyle = new Style(typeof(Button));
            var btnTpl = new ControlTemplate(typeof(Button));
            var btnBorder = new FrameworkElementFactory(typeof(Border));
            btnBorder.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            btnBorder.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            btnBorder.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            btnBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            btnBorder.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            btnBorder.AppendChild(cp);
            btnTpl.VisualTree = btnBorder;
            var hoverTr = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTr.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            btnTpl.Triggers.Add(hoverTr);
            btnStyle.Setters.Add(new Setter(Control.TemplateProperty, btnTpl));
            Resources[typeof(Button)] = btnStyle;

            var shell = new Border
            {
                Margin = new Thickness(10),
                CornerRadius = new CornerRadius(14),
                Background = Theme.Freeze(Color.FromArgb(245, 22, 25, 31)),
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 16, 18, 16),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 22,
                    ShadowDepth = 4,
                    Opacity = 0.55
                }
            };

            var stack = new StackPanel();

            // Header row
            var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(Theme.CreateVectorIcon("sun", 18, Theme.AccentCyan));
            titleStack.Children.Add(new TextBlock
            {
                Text = "LumiZero",
                FontFamily = Theme.UiFont,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            DockPanel.SetDock(titleStack, Dock.Left);
            hdr.Children.Add(titleStack);

            _zoneInfoText = new TextBlock
            {
                Text = "F6 / F7 Aktif",
                FontFamily = Theme.UiFont,
                FontSize = 11,
                Foreground = Theme.AccentCyan,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            hdr.Children.Add(_zoneInfoText);
            stack.Children.Add(hdr);

            // Brightness section
            var bRow = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            bRow.Children.Add(new TextBlock
            {
                Text = "Brightness (0% - 100%)",
                FontFamily = Theme.UiFont,
                FontSize = 12,
                Foreground = Theme.TextSecondary
            });
            _brightnessValText = new TextBlock
            {
                Text = "60%",
                FontFamily = Theme.UiFont,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            bRow.Children.Add(_brightnessValText);
            stack.Children.Add(bRow);

            _brightnessSlider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Value = 60,
                Style = Theme.CreateFluentSliderStyle(Theme.CreateBrightnessTrackBrush()),
                Margin = new Thickness(0, 2, 0, 6)
            };
            _brightnessSlider.ValueChanged += (s, e) =>
            {
                if (_updatingUi) return;
                int v = (int)Math.Round(e.NewValue);
                _brightnessValText.Text = v + "%";
                var h = BrightnessChanged;
                if (h != null) h(v);
            };
            stack.Children.Add(_brightnessSlider);

            // Quick percent chips: 0%, 5%, 20%, 50%, 100%
            var chipGrid = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, 0, 14) };
            int[] quickVals = { 0, 5, 20, 50, 100 };
            foreach (int q in quickVals)
            {
                int val = q;
                var chip = CreateSmallChip(val == 0 ? "0% Off" : (val + "%"), val == 0);
                chip.Click += (s, e) =>
                {
                    var h = BrightnessChanged;
                    if (h != null) h(val);
                };
                chipGrid.Children.Add(chip);
            }
            stack.Children.Add(chipGrid);

            // Color Temperature section
            var tRow = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            tRow.Children.Add(new TextBlock
            {
                Text = "Color Temperature",
                FontFamily = Theme.UiFont,
                FontSize = 12,
                Foreground = Theme.TextSecondary
            });
            _tempValText = new TextBlock
            {
                Text = "6500K",
                FontFamily = Theme.UiFont,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.AccentWarm,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            tRow.Children.Add(_tempValText);
            stack.Children.Add(tRow);

            _tempSlider = new Slider
            {
                Minimum = 1800,
                Maximum = 6500,
                Value = 6500,
                Style = Theme.CreateFluentSliderStyle(Theme.CreateWarmCoolBrush()),
                Margin = new Thickness(0, 2, 0, 14)
            };
            _tempSlider.ValueChanged += (s, e) =>
            {
                if (_updatingUi) return;
                int k = (int)(Math.Round(e.NewValue / 50.0) * 50);
                _tempValText.Text = k + "K";
                var h = ColorTempChanged;
                if (h != null) h(k);
            };
            stack.Children.Add(_tempSlider);

            // Quick Mode row
            var modeGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 14) };
            var mNight = CreateSmallChip("Night", false);
            mNight.Click += (s, e) => { if (PresetSelected != null) PresetSelected("night"); };
            var mRead = CreateSmallChip("Read", false);
            mRead.Click += (s, e) => { if (PresetSelected != null) PresetSelected("reading"); };
            var mHealth = CreateSmallChip("Health", false);
            mHealth.Click += (s, e) => { if (PresetSelected != null) PresetSelected("health"); };
            _pauseBtn = CreateSmallChip("Pause", false);
            _pauseBtn.Click += (s, e) => { if (PauseToggled != null) PauseToggled(); };

            modeGrid.Children.Add(mNight);
            modeGrid.Children.Add(mRead);
            modeGrid.Children.Add(mHealth);
            modeGrid.Children.Add(_pauseBtn);
            stack.Children.Add(modeGrid);

            // Footer button
            _openDashBtn = new Button
            {
                Content = "Pengaturan Lengkap & Hotkeys  →",
                FontFamily = Theme.UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary,
                Background = Theme.BgCard,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 12, 8),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            _openDashBtn.Click += (s, e) =>
            {
                Hide();
                if (OpenDashboardClicked != null) OpenDashboardClicked();
            };
            stack.Children.Add(_openDashBtn);

            shell.Child = stack;
            Content = shell;

            Deactivated += (s, e) =>
            {
                if (IsVisible) Hide();
            };
        }

        public void SyncState(AppSettings settings, BrightnessDecomposition dec)
        {
            _settings = settings;
            _updatingUi = true;
            try
            {
                bool id = settings.Language == "id";
                _brightnessSlider.Value = settings.Brightness;
                _brightnessValText.Text = settings.Brightness + "%";
                _tempSlider.Value = settings.ColorTempK;
                _tempValText.Text = settings.ColorTempK + "K";

                if (settings.IsPaused)
                {
                    _zoneInfoText.Text = id ? "Dijeda" : "Paused";
                    _zoneInfoText.Foreground = Theme.TextSecondary;
                    _pauseBtn.Content = id ? "Lanjut" : "Resume";
                    _pauseBtn.BorderBrush = Theme.AccentCyan;
                }
                else if (dec.IsTrueZero)
                {
                    _zoneInfoText.Text = "0% BLACKOUT";
                    _zoneInfoText.Foreground = Theme.AccentUltraDim;
                    _pauseBtn.Content = id ? "Jeda" : "Pause";
                    _pauseBtn.BorderBrush = Theme.BorderSubtle;
                }
                else if (dec.IsUltraDimZone)
                {
                    _zoneInfoText.Text = "ULTRA-DIM (" + (int)Math.Round(dec.SoftwareFactor * 100) + "% SW)";
                    _zoneInfoText.Foreground = Theme.AccentUltraDim;
                    _pauseBtn.Content = id ? "Jeda" : "Pause";
                    _pauseBtn.BorderBrush = Theme.BorderSubtle;
                }
                else
                {
                    _zoneInfoText.Text = "HW " + dec.HardwarePercent + "%";
                    _zoneInfoText.Foreground = Theme.AccentCyan;
                    _pauseBtn.Content = id ? "Jeda" : "Pause";
                    _pauseBtn.BorderBrush = Theme.BorderSubtle;
                }

                _openDashBtn.Content = id ? "Pengaturan Lengkap & Hotkeys  →" : "Open Full Dashboard & Hotkeys  →";
            }
            finally
            {
                _updatingUi = false;
            }
        }

        public void ToggleNearTray(AppSettings settings, BrightnessDecomposition dec)
        {
            if (IsVisible)
            {
                Hide();
                return;
            }

            SyncState(settings, dec);
            Show();
            UpdateLayout();

            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth - 8;
            Top = wa.Bottom - ActualHeight - 8;
            Activate();
        }

        private static Button CreateSmallChip(string text, bool highlight)
        {
            return new Button
            {
                Content = text,
                FontFamily = Theme.UiFont,
                FontSize = 11,
                FontWeight = highlight ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = highlight ? Theme.AccentUltraDim : Theme.TextPrimary,
                Background = highlight ? Theme.AccentUltraDimBg : Theme.BgCard,
                BorderBrush = highlight ? Theme.AccentUltraDim : Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(2, 0, 2, 0),
                Padding = new Thickness(4, 6, 4, 6),
                Cursor = System.Windows.Input.Cursors.Hand
            };
        }
    }
}
