using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using LumiZero.Models;
using LumiZero.Native;
using LumiZero.Services;

namespace LumiZero.UI
{
    public class MainWindow : Window
    {
        private AppSettings _settings;
        private BrightnessDecomposition _lastDec;
        private Dictionary<HotkeyAction, HotkeyStatusInfo> _hotkeyStatus;
        private bool _isWmiSupported;
        private bool _isDwmSupported;
        private bool _isRawInputActive;
        private bool _allowRealClose;
        private bool _updatingUi;
        private string _activeTab = "display";

        // Active hotkey capture state
        private HotkeyAction? _capturingAction;
        private Button _capturingButton;

        // Dynamic UI containers
        private readonly Dictionary<string, Button> _navButtons = new Dictionary<string, Button>();
        private readonly ContentControl _pageHost;
        private readonly Button _langBtn;
        private readonly TextBlock _headerStatusPill;

        // Live controls on Display tab (updated without full page rebuild during F6/F7!)
        private Slider _dispBrightnessSlider;
        private Slider _dispTempSlider;
        private TextBlock _dispBrightnessBadge;
        private TextBlock _dispTempBadge;
        private TextBlock _dispDecompText;
        private readonly Dictionary<string, Border> _presetCards = new Dictionary<string, Border>();

        public event Action<int> BrightnessChanged;
        public event Action<int> ColorTempChanged;
        public event Action<DisplayPreset> PresetClicked;
        public event Action SettingsChanged;
        public event Action HotkeysChanged;
        public event Action AutoStartToggled;
        public event Action ScheduleApplyNowClicked;
        public event Action HotkeyCaptureStarted;
        public event Action HotkeyCaptureEnded;
        public event Action ExitAppRequested;

        public MainWindow()
        {
            Title = "LumiZero - Screen Brightness Control (0% - 100%)";
            Width = 850;
            Height = 628;
            MinWidth = 760;
            MinHeight = 540;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanMinimize;
            Background = Theme.BgCanvas;
            FontFamily = Theme.UiFont;

            ApplyDefaultControlStyles();

            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                Win32Interop.ApplyWin11DarkChrome(hwnd);
            };

            Closing += (s, e) =>
            {
                CancelHotkeyCapture();
                if (!_allowRealClose)
                {
                    e.Cancel = true;
                    Hide();
                }
            };

            PreviewKeyDown += OnWindowPreviewKeyDown;

            // Root layout
            var outerBorder = new Border
            {
                Background = Theme.BgCanvas,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1)
            };

            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Custom Title Bar
            var titleBar = new Grid
            {
                Background = Theme.BgSidebar
            };
            titleBar.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ChangedButton == MouseButton.Left)
                {
                    try { DragMove(); } catch { }
                }
            };
            var titleBorder = new Border
            {
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = titleBar
            };

            var leftBrand = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 0, 0, 0)
            };
            leftBrand.Children.Add(Theme.CreateVectorIcon("sun", 18, Theme.AccentCyan));
            leftBrand.Children.Add(new TextBlock
            {
                Text = "LumiZero",
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary,
                Margin = new Thickness(9, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            leftBrand.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = Theme.AccentUltraDimBg,
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "0%–100%",
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = Theme.AccentUltraDim
                }
            });
            titleBar.Children.Add(leftBrand);

            var rightControls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            _headerStatusPill = new TextBlock
            {
                Text = "F6 / F7 Active",
                FontSize = 11,
                Foreground = Theme.AccentGreen,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            rightControls.Children.Add(_headerStatusPill);

            _langBtn = CreateChromePillButton("ID");
            _langBtn.ToolTip = "Switch Bahasa Indonesia / English";
            _langBtn.Click += (s, e) =>
            {
                if (_settings == null) return;
                _settings.Language = _settings.Language == "id" ? "en" : "id";
                if (SettingsChanged != null) SettingsChanged();
                RebuildNavLabels();
                RenderActivePage();
            };
            rightControls.Children.Add(_langBtn);

            var minBtn = CreateWindowButton("—");
            minBtn.ToolTip = "Minimize";
            minBtn.Click += (s, e) => WindowState = WindowState.Minimized;
            rightControls.Children.Add(minBtn);

            var closeBtn = CreateWindowButton("✕");
            closeBtn.ToolTip = "Close to System Tray (F6/F7 stays active)";
            closeBtn.Click += (s, e) => Hide();
            rightControls.Children.Add(closeBtn);

            titleBar.Children.Add(rightControls);
            Grid.SetRow(titleBorder, 0);
            rootGrid.Children.Add(titleBorder);

            // Body: Sidebar + Content
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(188) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var sidebarBorder = new Border
            {
                Background = Theme.BgSidebar,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(10, 14, 10, 14)
            };

            var sidebarDock = new DockPanel();

            // Bottom tray hint in sidebar
            var trayNote = new Border
            {
                Background = Theme.BgCard,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = "F6  ↓ Kurangi\nF7  ↑ Naikkan\nShift+F6/F7  ±1%\nCtrl+Alt+R  Reset",
                    FontSize = 11,
                    Foreground = Theme.TextSecondary,
                    LineHeight = 17
                }
            };
            DockPanel.SetDock(trayNote, Dock.Bottom);
            sidebarDock.Children.Add(trayNote);

            var navStack = new StackPanel();
            AddNavItem(navStack, "display", "display", "Display");
            AddNavItem(navStack, "hotkeys", "hotkeys", "Hotkeys");
            AddNavItem(navStack, "schedule", "schedule", "Schedule");
            AddNavItem(navStack, "system", "system", "System");
            AddNavItem(navStack, "about", "info", "About");
            sidebarDock.Children.Add(navStack);

            sidebarBorder.Child = sidebarDock;
            Grid.SetColumn(sidebarBorder, 0);
            bodyGrid.Children.Add(sidebarBorder);

            _pageHost = new ContentControl
            {
                Margin = new Thickness(24, 18, 24, 18)
            };
            var scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _pageHost
            };
            Grid.SetColumn(scroller, 1);
            bodyGrid.Children.Add(scroller);

            Grid.SetRow(bodyGrid, 1);
            rootGrid.Children.Add(bodyGrid);

            outerBorder.Child = rootGrid;
            Content = outerBorder;
        }

        public void PrepareRealClose()
        {
            _allowRealClose = true;
        }

        public void BindState(
            AppSettings settings,
            BrightnessDecomposition dec,
            Dictionary<HotkeyAction, HotkeyStatusInfo> hotkeyStatus,
            bool isWmi,
            bool isDwm,
            bool isRawInput)
        {
            bool firstBind = (_settings == null);
            _settings = settings;
            _lastDec = dec;
            _hotkeyStatus = hotkeyStatus;
            _isWmiSupported = isWmi;
            _isDwmSupported = isDwm;
            _isRawInputActive = isRawInput;

            _langBtn.Content = _settings.Language == "id" ? "ID" : "EN";
            UpdateHeaderStatus();

            if (firstBind)
            {
                RebuildNavLabels();
                SelectTab("display");
            }
            else if (_activeTab == "display")
            {
                SyncDisplayTabLive();
            }
            else if (_activeTab == "hotkeys" && !_capturingAction.HasValue)
            {
                RenderActivePage();
            }
        }

        private bool IsId { get { return _settings == null || _settings.Language == "id"; } }
        private string T(string idText, string enText) { return IsId ? idText : enText; }

        private void UpdateHeaderStatus()
        {
            if (_settings == null) return;
            string dimKey = _settings.HotkeyDim != null && !_settings.HotkeyDim.IsEmpty ? _settings.HotkeyDim.ToDisplayString() : "-";
            string upKey = _settings.HotkeyBrighten != null && !_settings.HotkeyBrighten.IsEmpty ? _settings.HotkeyBrighten.ToDisplayString() : "-";
            if (_settings.IsPaused)
            {
                _headerStatusPill.Text = T("● Dijeda", "● Paused");
                _headerStatusPill.Foreground = Theme.TextSecondary;
            }
            else
            {
                _headerStatusPill.Text = "● " + dimKey + " / " + upKey + T(" Aktif", " Active");
                _headerStatusPill.Foreground = Theme.AccentGreen;
            }
        }

        private void AddNavItem(StackPanel parent, string key, string iconKey, string label)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Theme.CreateVectorIcon(iconKey, 16, Theme.TextSecondary));
            sp.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 13,
                Margin = new Thickness(11, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            var btn = new Button
            {
                Content = sp,
                Tag = key,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 4),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Foreground = Theme.TextSecondary,
                Cursor = Cursors.Hand
            };
            btn.Click += (s, e) => SelectTab(key);
            _navButtons[key] = btn;
            parent.Children.Add(btn);
        }

        private void RebuildNavLabels()
        {
            SetNavLabel("display", T("Tampilan", "Display"));
            SetNavLabel("hotkeys", T("Hotkey", "Hotkeys"));
            SetNavLabel("schedule", T("Jadwal Otomatis", "Auto Schedule"));
            SetNavLabel("system", T("Sistem & Mesin", "System & Engine"));
            SetNavLabel("about", T("Info & Diagnostik", "About & Status"));
        }

        private void SetNavLabel(string key, string label)
        {
            Button btn;
            if (_navButtons.TryGetValue(key, out btn))
            {
                var sp = btn.Content as StackPanel;
                if (sp != null && sp.Children.Count > 1)
                {
                    var tb = sp.Children[1] as TextBlock;
                    if (tb != null) tb.Text = label;
                }
            }
        }

        private void SelectTab(string tabKey)
        {
            CancelHotkeyCapture();
            _activeTab = tabKey;
            foreach (var kv in _navButtons)
            {
                bool active = kv.Key == tabKey;
                kv.Value.Background = active ? Theme.AccentCyanDim : Brushes.Transparent;
                kv.Value.BorderBrush = active ? Theme.BorderAccent : Brushes.Transparent;
                kv.Value.Foreground = active ? Theme.TextPrimary : Theme.TextSecondary;
            }
            RenderActivePage();
        }

        private void RenderActivePage()
        {
            if (_settings == null) return;
            _presetCards.Clear();
            _dispBrightnessSlider = null;
            _dispTempSlider = null;

            switch (_activeTab)
            {
                case "display": _pageHost.Content = BuildDisplayPage(); break;
                case "hotkeys": _pageHost.Content = BuildHotkeysPage(); break;
                case "schedule": _pageHost.Content = BuildSchedulePage(); break;
                case "system": _pageHost.Content = BuildSystemPage(); break;
                case "about": _pageHost.Content = BuildAboutPage(); break;
            }
        }

        // ==================== DISPLAY TAB ====================
        private UIElement BuildDisplayPage()
        {
            var root = new StackPanel();

            // Main Sliders Card
            var card = CreateCard();
            var cardStack = new StackPanel();

            // Color Temp Header
            var kHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            kHdr.Children.Add(new TextBlock
            {
                Text = T("Suhu Warna (Pelindung Mata)", "Color Temperature (Eye Care)"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });

            var kRight = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _dispTempBadge = new TextBlock
            {
                Text = _settings.ColorTempK + "K",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.BgCanvas
            };
            kRight.Children.Add(new Border
            {
                Background = Theme.AccentCyan,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = _dispTempBadge
            });
            var resetKBtn = new Button
            {
                Content = Theme.CreateVectorIcon("reset", 14, Theme.TextSecondary),
                ToolTip = "Reset 6500K",
                Background = Theme.BgInput,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(8, 0, 0, 0),
                Cursor = Cursors.Hand
            };
            resetKBtn.Click += (s, e) => { if (ColorTempChanged != null) ColorTempChanged(6500); };
            kRight.Children.Add(resetKBtn);
            kHdr.Children.Add(kRight);
            cardStack.Children.Add(kHdr);

            _dispTempSlider = new Slider
            {
                Minimum = 1800,
                Maximum = 6500,
                Value = _settings.ColorTempK,
                Style = Theme.CreateFluentSliderStyle(Theme.CreateWarmCoolBrush()),
                Margin = new Thickness(0, 2, 0, 2)
            };
            _dispTempSlider.ValueChanged += (s, e) =>
            {
                if (_updatingUi) return;
                int k = (int)(Math.Round(e.NewValue / 50.0) * 50);
                if (ColorTempChanged != null) ColorTempChanged(k);
            };
            cardStack.Children.Add(_dispTempSlider);

            var kAxis = new DockPanel { Margin = new Thickness(2, 0, 2, 18) };
            kAxis.Children.Add(new TextBlock { Text = T("Hangat (1800K)", "Warm (1800K)"), FontSize = 11, Foreground = Theme.TextMuted });
            kAxis.Children.Add(new TextBlock { Text = T("Sejuk / Asli (6500K)", "Cool / Native (6500K)"), FontSize = 11, Foreground = Theme.TextMuted, HorizontalAlignment = HorizontalAlignment.Right });
            cardStack.Children.Add(kAxis);

            // Brightness Header
            var bHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            bHdr.Children.Add(new TextBlock
            {
                Text = T("Kecerahan Layar Terpadu (0% – 100%)", "Unified Screen Brightness (0% – 100%)"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });
            _dispBrightnessBadge = new TextBlock
            {
                Text = _settings.Brightness + "%",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.BgCanvas
            };
            var bBadgeWrap = new Border
            {
                Background = Theme.AccentCyan,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 2, 9, 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = _dispBrightnessBadge
            };
            bHdr.Children.Add(bBadgeWrap);
            cardStack.Children.Add(bHdr);

            _dispBrightnessSlider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Value = _settings.Brightness,
                Style = Theme.CreateFluentSliderStyle(Theme.CreateBrightnessTrackBrush()),
                Margin = new Thickness(0, 2, 0, 2)
            };
            _dispBrightnessSlider.ValueChanged += (s, e) =>
            {
                if (_updatingUi) return;
                int v = (int)Math.Round(e.NewValue);
                if (BrightnessChanged != null) BrightnessChanged(v);
            };
            cardStack.Children.Add(_dispBrightnessSlider);

            var bAxis = new DockPanel { Margin = new Thickness(2, 0, 2, 10) };
            bAxis.Children.Add(new TextBlock { Text = T("0% Gelap Total (Ultra-Dim)", "0% Pitch Black (Ultra-Dim)"), FontSize = 11, Foreground = Theme.AccentUltraDim });
            _dispDecompText = new TextBlock
            {
                Text = "",
                FontSize = 11,
                Foreground = Theme.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            bAxis.Children.Add(_dispDecompText);
            cardStack.Children.Add(bAxis);

            // Quick percent chips
            var quickRow = new UniformGrid { Columns = 6, Margin = new Thickness(0, 2, 0, 14) };
            int[] quickLevels = { 0, 3, 10, 30, 60, 100 };
            foreach (int lvl in quickLevels)
            {
                int target = lvl;
                var qBtn = new Button
                {
                    Content = target == 0 ? T("0% Gelap", "0% Black") : (target + "%"),
                    FontSize = 11.5,
                    Padding = new Thickness(4, 6, 4, 6),
                    Margin = new Thickness(3, 0, 3, 0),
                    Background = target == 0 ? Theme.AccentUltraDimBg : Theme.BgInput,
                    BorderBrush = target == 0 ? Theme.AccentUltraDim : Theme.BorderSubtle,
                    BorderThickness = new Thickness(1),
                    Foreground = target == 0 ? Theme.AccentUltraDim : Theme.TextPrimary,
                    Cursor = Cursors.Hand
                };
                qBtn.Click += (s, e) => { if (BrightnessChanged != null) BrightnessChanged(target); };
                quickRow.Children.Add(qBtn);
            }
            cardStack.Children.Add(quickRow);

            // Divider + Quick Auto Day/Night toggle row (just like CareUEyes Image 3)
            cardStack.Children.Add(new Border { Height = 1, Background = Theme.BorderSubtle, Margin = new Thickness(0, 2, 0, 12) });

            var schedRow = new DockPanel();
            var schedText = new StackPanel();
            schedText.Children.Add(new TextBlock
            {
                Text = T("Otomatis Siang / Malam", "Auto Day / Night"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary
            });
            schedText.Children.Add(new TextBlock
            {
                Text = T("Berubah otomatis sesuai jam (" + _settings.DayStartTime + " / " + _settings.NightStartTime + ").",
                         "Automatically switches based on time (" + _settings.DayStartTime + " / " + _settings.NightStartTime + ")."),
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                Margin = new Thickness(0, 2, 0, 0)
            });
            DockPanel.SetDock(schedText, Dock.Left);
            schedRow.Children.Add(schedText);

            var schedToggle = Theme.CreateToggleSwitch(_settings.AutoScheduleEnabled, val =>
            {
                _settings.AutoScheduleEnabled = val;
                if (SettingsChanged != null) SettingsChanged();
            });
            schedToggle.HorizontalAlignment = HorizontalAlignment.Right;
            schedRow.Children.Add(schedToggle);
            cardStack.Children.Add(schedRow);

            card.Child = cardStack;
            root.Children.Add(card);

            // Preset Modes Grid (2x4)
            root.Children.Add(new TextBlock
            {
                Text = T("Mode Cepat", "Quick Modes"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextSecondary,
                Margin = new Thickness(2, 16, 0, 10)
            });

            var presetGrid = new UniformGrid { Columns = 4 };
            var presets = AppSettings.GetBuiltInPresets();
            foreach (var p in presets)
            {
                var preset = p;
                var pCard = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Background = Theme.BgCard,
                    BorderBrush = Theme.BorderSubtle,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 10, 10),
                    Padding = new Thickness(12, 13, 12, 13),
                    Cursor = Cursors.Hand,
                    ToolTip = IsId ? preset.DescId : preset.DescEn
                };

                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                sp.Children.Add(Theme.CreateVectorIcon(preset.IconKey, 18, preset.Id == "zero" ? Theme.AccentUltraDim : Theme.TextPrimary));
                sp.Children.Add(new TextBlock
                {
                    Text = IsId ? preset.NameId : preset.NameEn,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.TextPrimary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 7, 0, 0)
                });
                sp.Children.Add(new TextBlock
                {
                    Text = preset.IsPause ? T("Asli", "Native") : (preset.Brightness + "% · " + preset.ColorTempK + "K"),
                    FontSize = 10.5,
                    Foreground = Theme.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                });

                pCard.Child = sp;
                pCard.MouseLeftButtonUp += (s, e) => { if (PresetClicked != null) PresetClicked(preset); };
                pCard.MouseEnter += (s, e) =>
                {
                    if (!IsPresetActive(preset)) pCard.Background = Theme.BgCardHover;
                };
                pCard.MouseLeave += (s, e) => RefreshPresetHighlights();

                _presetCards[preset.Id] = pCard;
                presetGrid.Children.Add(pCard);
            }
            root.Children.Add(presetGrid);

            SyncDisplayTabLive();
            return root;
        }

        private bool IsPresetActive(DisplayPreset preset)
        {
            if (_settings == null) return false;
            if (preset.IsPause) return _settings.IsPaused;
            return !_settings.IsPaused && _settings.ActiveMode == preset.Id;
        }

        private void SyncDisplayTabLive()
        {
            if (_settings == null) return;
            _updatingUi = true;
            try
            {
                if (_dispBrightnessSlider != null) _dispBrightnessSlider.Value = _settings.Brightness;
                if (_dispTempSlider != null) _dispTempSlider.Value = _settings.ColorTempK;
                if (_dispBrightnessBadge != null) _dispBrightnessBadge.Text = _settings.Brightness + "%";
                if (_dispTempBadge != null) _dispTempBadge.Text = _settings.ColorTempK + "K";

                if (_dispDecompText != null)
                {
                    if (_settings.IsPaused)
                    {
                        _dispDecompText.Text = T("Filter dijeda (tampilan asli)", "Paused (original screen)");
                    }
                    else if (_lastDec.IsTrueZero)
                    {
                        _dispDecompText.Text = "HW 0% · SW 0% (" + T("Gelap Total — tekan F7 untuk terang", "Pitch Black — press F7 to brighten") + ")";
                    }
                    else if (_lastDec.IsUltraDimZone)
                    {
                        _dispDecompText.Text = "HW 0% · SW " + (int)Math.Round(_lastDec.SoftwareFactor * 100) + "% (Ultra-Dim)";
                    }
                    else
                    {
                        _dispDecompText.Text = "HW Backlight " + _lastDec.HardwarePercent + "% · SW 100%";
                    }
                }
                RefreshPresetHighlights();
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private void RefreshPresetHighlights()
        {
            if (_settings == null) return;
            foreach (var kv in _presetCards)
            {
                bool active = (kv.Key == "pause" && _settings.IsPaused) ||
                              (kv.Key != "pause" && !_settings.IsPaused && _settings.ActiveMode == kv.Key);
                kv.Value.Background = active ? Theme.AccentCyanDim : Theme.BgCard;
                kv.Value.BorderBrush = active ? Theme.AccentCyan : Theme.BorderSubtle;
            }
        }

        // ==================== HOTKEYS TAB ====================
        private UIElement BuildHotkeysPage()
        {
            var root = new StackPanel();

            var intro = new TextBlock
            {
                Text = T("Klik kotak hotkey lalu tekan tombol keyboard (contoh: F6, F7, atau kombinasi Ctrl/Alt/Shift). Berfungsi di semua aplikasi walaupun jendela ini ditutup.",
                         "Click any hotkey box and press any key or shortcut (e.g., F6, F7, or Ctrl/Alt/Shift combo). Works globally across all apps even when this window is closed."),
                FontSize = 12,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            };
            root.Children.Add(intro);

            var card = CreateCard();
            var stack = new StackPanel();

            AddHotkeyRow(stack, T("Kurangi Kecerahan (Dim)", "Decrease Brightness"), HotkeyAction.Dim, _settings.HotkeyDim);
            AddHotkeyRow(stack, T("Naikkan Kecerahan (Brighten)", "Increase Brightness"), HotkeyAction.Brighten, _settings.HotkeyBrighten);
            AddStepperRow(stack, T("Langkah Kecerahan (Step)", "Brightness Step"), _settings.BrightnessStep, 1, 25, 1, "%", v =>
            {
                _settings.BrightnessStep = v;
                if (SettingsChanged != null) SettingsChanged();
            });

            stack.Children.Add(new Border { Height = 1, Background = Theme.BorderSubtle, Margin = new Thickness(0, 8, 0, 10) });

            AddHotkeyRow(stack, T("Lebih Hangat (Turunkan Kelvin)", "Warmer Color Temperature"), HotkeyAction.Warmer, _settings.HotkeyWarmer);
            AddHotkeyRow(stack, T("Lebih Sejuk (Naikkan Kelvin)", "Cooler Color Temperature"), HotkeyAction.Cooler, _settings.HotkeyCooler);
            AddStepperRow(stack, T("Langkah Suhu Warna", "Color Temperature Step"), _settings.ColorTempStep, 50, 1000, 50, "K", v =>
            {
                _settings.ColorTempStep = v;
                if (SettingsChanged != null) SettingsChanged();
            });

            stack.Children.Add(new Border { Height = 1, Background = Theme.BorderSubtle, Margin = new Thickness(0, 8, 0, 10) });

            AddHotkeyRow(stack, T("Toggle Layar 0% Gelap Total", "Toggle 0% Pitch Black"), HotkeyAction.ToggleZero, _settings.HotkeyToggleZero);
            AddHotkeyRow(stack, T("Jeda / Lanjutkan Filter", "Toggle Pause / Resume"), HotkeyAction.TogglePause, _settings.HotkeyTogglePause);
            AddHotkeyRow(stack, T("Pemulihan Darurat (65% / 6500K)", "Emergency Restore (65% / 6500K)"), HotkeyAction.PanicRestore, _settings.HotkeyPanicRestore);

            card.Child = stack;
            root.Children.Add(card);

            // Extra Hotkey options card
            var optCard = CreateCard();
            optCard.Margin = new Thickness(0, 14, 0, 0);
            var optStack = new StackPanel();

            AddToggleRow(optStack,
                T("Shift + F6/F7 untuk Langkah Halus ±1%", "Shift + F6/F7 Fine ±1% Step"),
                T("Tahan Shift saat menekan F6/F7 untuk pengaturan presisi 1% di area ultra-gelap.", "Hold Shift with F6/F7 for surgical 1% stepping in the ultra-dim zone."),
                _settings.EnableShiftFineStep,
                val => { _settings.EnableShiftFineStep = val; if (HotkeysChanged != null) HotkeysChanged(); });

            AddToggleRow(optStack,
                T("Jembatan Tombol Brightness Hardware Laptop (Fn+F6/F7)", "Bridge Laptop Hardware Brightness Keys (Fn+F6/F7)"),
                T("Tangkap tombol kecerahan bawaan Dell/HID agar saat mencapai 0% Windows, penekanan berikutnya lanjut meredup hingga 0% gelap total.",
                  "Intercepts laptop HID brightness keys so pressing beyond Windows 0% smoothly continues down to true 0% pitch black."),
                _settings.InterceptHardwareBrightnessKeys,
                val => { _settings.InterceptHardwareBrightnessKeys = val; if (HotkeysChanged != null) HotkeysChanged(); });

            var resetBtn = new Button
            {
                Content = T("Kembalikan Hotkey Default (F6 / F7)", "Reset Default Hotkeys (F6 / F7)"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 10, 0, 0),
                Padding = new Thickness(14, 7, 14, 7),
                Background = Theme.BgInput,
                BorderBrush = Theme.BorderSubtle,
                Foreground = Theme.TextPrimary,
                Cursor = Cursors.Hand
            };
            resetBtn.Click += (s, e) =>
            {
                var def = new AppSettings();
                _settings.HotkeyDim = def.HotkeyDim;
                _settings.HotkeyBrighten = def.HotkeyBrighten;
                _settings.HotkeyWarmer = def.HotkeyWarmer;
                _settings.HotkeyCooler = def.HotkeyCooler;
                _settings.HotkeyToggleZero = def.HotkeyToggleZero;
                _settings.HotkeyTogglePause = def.HotkeyTogglePause;
                _settings.HotkeyPanicRestore = def.HotkeyPanicRestore;
                _settings.BrightnessStep = def.BrightnessStep;
                _settings.ColorTempStep = def.ColorTempStep;
                if (HotkeysChanged != null) HotkeysChanged();
                RenderActivePage();
            };
            optStack.Children.Add(resetBtn);

            optCard.Child = optStack;
            root.Children.Add(optCard);

            return root;
        }

        private void AddHotkeyRow(StackPanel parent, string label, HotkeyAction action, HotkeyBinding binding)
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

            var lbl = new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                Foreground = Theme.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            // Live registration badge
            HotkeyStatusInfo st = null;
            if (_hotkeyStatus != null) _hotkeyStatus.TryGetValue(action, out st);
            if (st != null && !string.IsNullOrEmpty(st.BindingText))
            {
                var badge = new TextBlock
                {
                    Text = st.RegisteredViaKernel ? "Kernel ✓" : (st.RegisteredViaHook ? "Hook ✓" : "Conflict"),
                    FontSize = 10,
                    Foreground = st.IsActive ? Theme.AccentGreen : Theme.AccentRed,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                Grid.SetColumn(badge, 1);
                grid.Children.Add(badge);
            }

            string text = (binding == null || binding.IsEmpty) ? T("Klik untuk atur hotkey...", "Click to set hotkey...") : binding.ToDisplayString();
            var keyBtn = new Button
            {
                Content = text,
                FontSize = 12,
                FontWeight = (binding != null && !binding.IsEmpty) ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = (binding != null && !binding.IsEmpty) ? Theme.AccentCyan : Theme.TextMuted,
                Background = Theme.BgInput,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                Cursor = Cursors.Hand
            };
            keyBtn.Click += (s, e) => BeginHotkeyCapture(action, keyBtn);
            Grid.SetColumn(keyBtn, 2);
            grid.Children.Add(keyBtn);

            var clearBtn = new Button
            {
                Content = "×",
                FontSize = 14,
                Foreground = Theme.TextSecondary,
                Background = Theme.BgInput,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = T("Hapus hotkey", "Clear hotkey")
            };
            clearBtn.Click += (s, e) =>
            {
                CancelHotkeyCapture();
                SetBindingForAction(action, new HotkeyBinding(0, 0));
                if (HotkeysChanged != null) HotkeysChanged();
                RenderActivePage();
            };
            Grid.SetColumn(clearBtn, 3);
            grid.Children.Add(clearBtn);

            parent.Children.Add(grid);
        }

        private void BeginHotkeyCapture(HotkeyAction action, Button btn)
        {
            CancelHotkeyCapture();
            _capturingAction = action;
            _capturingButton = btn;
            btn.Content = T("Tekan tombol... (Esc batal)", "Press key... (Esc cancel)");
            btn.BorderBrush = Theme.AccentCyan;
            btn.Foreground = Theme.TextPrimary;
            if (HotkeyCaptureStarted != null) HotkeyCaptureStarted();
        }

        private void CancelHotkeyCapture()
        {
            if (!_capturingAction.HasValue) return;
            _capturingAction = null;
            _capturingButton = null;
            if (HotkeyCaptureEnded != null) HotkeyCaptureEnded();
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturingAction.HasValue) return;

            e.Handled = true;
            Key key = (e.Key == Key.System) ? e.SystemKey : e.Key;

            if (key == Key.Escape)
            {
                CancelHotkeyCapture();
                RenderActivePage();
                return;
            }

            // Ignore standalone modifier keys
            if (key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin)
            {
                return;
            }

            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0) return;

            int mods = 0;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) mods |= (int)Win32Interop.MOD_CONTROL;
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) mods |= (int)Win32Interop.MOD_ALT;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) mods |= (int)Win32Interop.MOD_SHIFT;
            if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) mods |= (int)Win32Interop.MOD_WIN;

            var targetAction = _capturingAction.Value;
            SetBindingForAction(targetAction, new HotkeyBinding(vk, mods));
            _capturingAction = null;
            _capturingButton = null;

            if (HotkeyCaptureEnded != null) HotkeyCaptureEnded();
            if (HotkeysChanged != null) HotkeysChanged();
            RenderActivePage();
        }

        private void SetBindingForAction(HotkeyAction action, HotkeyBinding binding)
        {
            switch (action)
            {
                case HotkeyAction.Dim: _settings.HotkeyDim = binding; break;
                case HotkeyAction.Brighten: _settings.HotkeyBrighten = binding; break;
                case HotkeyAction.Warmer: _settings.HotkeyWarmer = binding; break;
                case HotkeyAction.Cooler: _settings.HotkeyCooler = binding; break;
                case HotkeyAction.ToggleZero: _settings.HotkeyToggleZero = binding; break;
                case HotkeyAction.TogglePause: _settings.HotkeyTogglePause = binding; break;
                case HotkeyAction.PanicRestore: _settings.HotkeyPanicRestore = binding; break;
            }
        }

        // ==================== SCHEDULE TAB ====================
        private UIElement BuildSchedulePage()
        {
            var root = new StackPanel();
            var card = CreateCard();
            var stack = new StackPanel();

            AddToggleRow(stack,
                T("Aktifkan Jadwal Siang / Malam Otomatis", "Enable Auto Day / Night Schedule"),
                T("Otomatis ubah kecerahan dan suhu warna sesuai waktu siang dan malam.", "Automatically switch brightness and warmth between daytime and nighttime."),
                _settings.AutoScheduleEnabled,
                val => { _settings.AutoScheduleEnabled = val; if (SettingsChanged != null) SettingsChanged(); });

            stack.Children.Add(new Border { Height = 1, Background = Theme.BorderSubtle, Margin = new Thickness(0, 10, 0, 12) });

            // Day config
            stack.Children.Add(new TextBlock { Text = T("Pengaturan Siang (Day)", "Daytime Settings"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Theme.AccentCyan, Margin = new Thickness(0, 0, 0, 8) });
            AddTimeInputRow(stack, T("Jam Mulai Siang (HH:mm)", "Day Start Time (HH:mm)"), _settings.DayStartTime, s => { _settings.DayStartTime = s; if (SettingsChanged != null) SettingsChanged(); });
            AddStepperRow(stack, T("Kecerahan Siang", "Day Brightness"), _settings.DayBrightness, 0, 100, 5, "%", v => { _settings.DayBrightness = v; if (SettingsChanged != null) SettingsChanged(); });
            AddStepperRow(stack, T("Suhu Warna Siang", "Day Color Temperature"), _settings.DayColorTempK, 1800, 6500, 100, "K", v => { _settings.DayColorTempK = v; if (SettingsChanged != null) SettingsChanged(); });

            stack.Children.Add(new Border { Height = 1, Background = Theme.BorderSubtle, Margin = new Thickness(0, 12, 0, 12) });

            // Night config
            stack.Children.Add(new TextBlock { Text = T("Pengaturan Malam (Night / Ultra-Dim)", "Nighttime Settings (Ultra-Dim)"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Theme.AccentUltraDim, Margin = new Thickness(0, 0, 0, 8) });
            AddTimeInputRow(stack, T("Jam Mulai Malam (HH:mm)", "Night Start Time (HH:mm)"), _settings.NightStartTime, s => { _settings.NightStartTime = s; if (SettingsChanged != null) SettingsChanged(); });
            AddStepperRow(stack, T("Kecerahan Malam", "Night Brightness"), _settings.NightBrightness, 0, 100, 5, "%", v => { _settings.NightBrightness = v; if (SettingsChanged != null) SettingsChanged(); });
            AddStepperRow(stack, T("Suhu Warna Malam", "Night Color Temperature"), _settings.NightColorTempK, 1800, 6500, 100, "K", v => { _settings.NightColorTempK = v; if (SettingsChanged != null) SettingsChanged(); });

            var applyBtn = new Button
            {
                Content = T("Terapkan Jadwal Saat Ini Sekarang", "Apply Current Period Now"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 14, 0, 0),
                Padding = new Thickness(16, 8, 16, 8),
                Background = Theme.AccentCyanDim,
                BorderBrush = Theme.AccentCyan,
                Foreground = Theme.TextPrimary,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
            applyBtn.Click += (s, e) => { if (ScheduleApplyNowClicked != null) ScheduleApplyNowClicked(); };
            stack.Children.Add(applyBtn);

            card.Child = stack;
            root.Children.Add(card);
            return root;
        }

        // ==================== SYSTEM TAB ====================
        private UIElement BuildSystemPage()
        {
            var root = new StackPanel();

            // Live CareUEyes conflict banner if running
            if (AutoStartService.IsCareUEyesRunning())
            {
                var warn = new Border
                {
                    Background = Theme.AccentRedBg,
                    BorderBrush = Theme.AccentRed,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 10, 14, 10),
                    Margin = new Thickness(0, 0, 0, 14)
                };
                warn.Child = new TextBlock
                {
                    Text = T("Catatan: CareUEyes sedang berjalan di latar belakang. Jika mode CareUEyes tidak dijeda (Pause), filter warna bisa bertumpuk dengan LumiZero. Anda bisa menonaktifkan CareUEyes karena semua fiturnya sudah digantikan LumiZero.",
                             "Notice: CareUEyes is currently running in the background. Unless paused, its color filter may stack with LumiZero. You can safely close or disable CareUEyes since LumiZero replaces it."),
                    FontSize = 11.5,
                    Foreground = Theme.TextPrimary,
                    TextWrapping = TextWrapping.Wrap
                };
                root.Children.Add(warn);
            }

            var card = CreateCard();
            var stack = new StackPanel();

            AddToggleRow(stack,
                T("Mulai Otomatis Saat Windows Menyala", "Start Automatically with Windows"),
                T("LumiZero berjalan ringan di System Tray saat laptop dinyalakan — F6 & F7 langsung aktif.", "Launches silently into the System Tray at Windows logon so F6 & F7 work right away."),
                _settings.StartWithWindows,
                val =>
                {
                    _settings.StartWithWindows = val;
                    if (AutoStartToggled != null) AutoStartToggled();
                });

            AddToggleRow(stack,
                T("Izinkan Layar 0% Gelap Total (Pitch Black)", "Allow True 0% Pitch Black"),
                T("Saat di 0%, piksel layar dimatikan 100% menjadi hitam pekat. Tekan F7 atau Ctrl+Alt+R kapan saja untuk menyalakan kembali.",
                  "At 0%, pixel output drops to 0.00 pure black. Press F7 or Ctrl+Alt+R anytime to restore."),
                _settings.AllowTrueZeroBlackout,
                val => { _settings.AllowTrueZeroBlackout = val; if (SettingsChanged != null) SettingsChanged(); });

            AddToggleRow(stack,
                T("Tampilkan OSD Gaya Windows 11", "Show Windows 11-Style OSD"),
                T("Menampilkan indikator kecerahan mengambang saat menekan F6 / F7 tanpa mencuri fokus aplikasi.", "Displays a sleek floating brightness pill on F6 / F7 without stealing focus from apps or games."),
                _settings.ShowOsd,
                val => { _settings.ShowOsd = val; if (SettingsChanged != null) SettingsChanged(); });

            AddToggleRow(stack,
                T("Kontrol Monitor Eksternal (DDC/CI)", "Control External Monitors (DDC/CI)"),
                T("Sinkronkan kecerahan hardware monitor eksternal yang terhubung lewat HDMI/USB-C/DisplayPort.", "Syncs hardware backlight on connected DDC/CI external monitors."),
                _settings.ControlExternalMonitors,
                val => { _settings.ControlExternalMonitors = val; if (SettingsChanged != null) SettingsChanged(); });

            AddToggleRow(stack,
                T("Mode Prioritas Hook Keyboard (Low-Level)", "Low-Level Keyboard Hook Priority"),
                T("Aktifkan hanya jika ada aplikasi lain yang memblokir F6/F7. Default (Kernel RegisterHotKey) sudah kompatibel termasuk aplikasi Administrator.",
                  "Enable only if another app steals F6/F7. Default kernel RegisterHotKey works even over Administrator windows."),
                _settings.PreferLowLevelHook,
                val => { _settings.PreferLowLevelHook = val; if (HotkeysChanged != null) HotkeysChanged(); });

            stack.Children.Add(new Border { Height = 1, Background = Theme.BorderSubtle, Margin = new Thickness(0, 8, 0, 12) });

            // Dimming Engine selector
            AddChoiceRow(stack,
                T("Mesin Peredup Layar (Dimming Engine)", "Dimming Engine"),
                T("DWM Color Matrix meredupkan termasuk Taskbar & Start Menu dengan hitam pekat murni. Layered Overlay membiarkan OSD tetap terlihat pada 0%.",
                  "DWM Color Matrix dims Taskbar & Start Menu with pure black preservation. Layered Overlay keeps the OSD visible even at 0%."),
                new[] { T("DWM Color Matrix (Disarankan)", "DWM Color Matrix (Recommended)"), T("Layered Overlay (OSD Terlihat di 0%)", "Layered Overlay (OSD Visible at 0%)") },
                _settings.EngineType,
                idx => { _settings.EngineType = idx; if (SettingsChanged != null) SettingsChanged(); });

            // OSD Position selector
            AddChoiceRow(stack,
                T("Posisi OSD Kecerahan", "OSD Position"),
                T("Pilih lokasi munculnya indikator kecerahan di layar.", "Choose where the floating brightness indicator appears."),
                new[] { T("Bawah Tengah (Windows 11)", "Bottom Center (Windows 11)"), T("Atas Tengah", "Top Center"), T("Atas Kiri", "Top Left"), T("Bawah Kanan", "Bottom Right") },
                _settings.OsdPosition,
                idx => { _settings.OsdPosition = idx; if (SettingsChanged != null) SettingsChanged(); });

            // Hardware / Software Split Point
            AddStepperRow(stack,
                T("Batas Zona Hardware / Ultra-Dim", "Hardware / Ultra-Dim Split Point"),
                _settings.HardwareSplitPercent, 10, 60, 5, "%",
                v => { _settings.HardwareSplitPercent = v; if (SettingsChanged != null) SettingsChanged(); });

            var openCfgBtn = new Button
            {
                Content = T("Buka Folder Konfigurasi (%AppData%\\LumiZero)", "Open Config Folder (%AppData%\\LumiZero)"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 0),
                Padding = new Thickness(12, 7, 12, 7),
                Background = Theme.BgInput,
                BorderBrush = Theme.BorderSubtle,
                Foreground = Theme.TextSecondary,
                Cursor = Cursors.Hand
            };
            openCfgBtn.Click += (s, e) =>
            {
                try
                {
                    _settings.Save();
                    Process.Start("explorer.exe", AppSettings.SettingsDir);
                }
                catch { }
            };
            stack.Children.Add(openCfgBtn);

            card.Child = stack;
            root.Children.Add(card);
            return root;
        }

        // ==================== ABOUT / DIAGNOSTICS TAB ====================
        private UIElement BuildAboutPage()
        {
            var root = new StackPanel();

            var hero = CreateCard();
            var hStack = new StackPanel();
            hStack.Children.Add(new TextBlock
            {
                Text = "LumiZero v1.0",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary
            });
            hStack.Children.Add(new TextBlock
            {
                Text = T("Pengatur kecerahan layar Windows 11 terpadu (Hardware Backlight + DWM Color Matrix Ultra-Dim) hingga 0% gelap total.",
                         "Unified Windows 11 screen brightness & eye-care controller (Hardware Backlight + DWM Color Matrix Ultra-Dim) down to true 0% pitch black."),
                FontSize = 12,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 12)
            });

            // Diagnostics grid
            AddDiagRow(hStack, T("Backlight Hardware Laptop (WMI)", "Laptop Hardware Backlight (WMI)"), _isWmiSupported);
            AddDiagRow(hStack, T("Mesin DWM Color Matrix (0% Hitam Murni)", "DWM Color Matrix Engine (True 0%)"), _isDwmSupported);
            AddDiagRow(hStack, T("Pendengar Tombol Hardware HID (Fn+F6/F7)", "HID Hardware Brightness Listener"), _isRawInputActive);
            AddDiagRow(hStack, T("Mulai Otomatis Windows (Registry Run)", "Windows Auto-Start (Registry Run)"), AutoStartService.IsAutoStartEnabled());

            HotkeyStatusInfo dimSt = null;
            HotkeyStatusInfo upSt = null;
            if (_hotkeyStatus != null)
            {
                _hotkeyStatus.TryGetValue(HotkeyAction.Dim, out dimSt);
                _hotkeyStatus.TryGetValue(HotkeyAction.Brighten, out upSt);
            }
            AddDiagRow(hStack, T("Hotkey Global Kurangi (" + (_settings.HotkeyDim != null ? _settings.HotkeyDim.ToDisplayString() : "-") + ")", "Global Dim Hotkey"), dimSt != null && dimSt.IsActive);
            AddDiagRow(hStack, T("Hotkey Global Naikkan (" + (_settings.HotkeyBrighten != null ? _settings.HotkeyBrighten.ToDisplayString() : "-") + ")", "Global Brighten Hotkey"), upSt != null && upSt.IsActive);

            hero.Child = hStack;
            root.Children.Add(hero);

            // Quit card
            var quitCard = CreateCard();
            quitCard.Margin = new Thickness(0, 14, 0, 0);
            var qDock = new DockPanel();
            var qText = new StackPanel();
            qText.Children.Add(new TextBlock
            {
                Text = T("Menutup jendela (✕) tetap menjaga LumiZero aktif di System Tray.", "Closing this window (✕) keeps LumiZero running silently in the System Tray."),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary
            });
            qText.Children.Add(new TextBlock
            {
                Text = T("Gunakan tombol di kanan hanya jika Anda ingin menghentikan aplikasi sepenuhnya dan mengembalikan layar normal.",
                         "Use the button on the right only if you want to exit completely and reset screen filters."),
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                Margin = new Thickness(0, 2, 12, 0),
                TextWrapping = TextWrapping.Wrap
            });
            DockPanel.SetDock(qText, Dock.Left);
            qDock.Children.Add(qText);

            var exitBtn = new Button
            {
                Content = T("Keluar Aplikasi", "Exit LumiZero"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Padding = new Thickness(14, 8, 14, 8),
                Background = Theme.AccentRedBg,
                BorderBrush = Theme.AccentRed,
                Foreground = Theme.AccentRed,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
            exitBtn.Click += (s, e) => { if (ExitAppRequested != null) ExitAppRequested(); };
            qDock.Children.Add(exitBtn);

            quitCard.Child = qDock;
            root.Children.Add(quitCard);

            return root;
        }

        // ==================== UI BUILDER HELPERS ====================
        private static Border CreateCard()
        {
            return new Border
            {
                Background = Theme.BgCard,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(18, 16, 18, 16)
            };
        }

        private void AddToggleRow(StackPanel parent, string title, string subtitle, bool value, Action<bool> onChanged)
        {
            var dock = new DockPanel { Margin = new Thickness(0, 6, 0, 8) };
            var left = new StackPanel { MaxWidth = 470 };
            left.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
            left.Children.Add(new TextBlock { Text = subtitle, FontSize = 11, Foreground = Theme.TextSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            DockPanel.SetDock(left, Dock.Left);
            dock.Children.Add(left);

            var sw = Theme.CreateToggleSwitch(value, onChanged);
            sw.HorizontalAlignment = HorizontalAlignment.Right;
            dock.Children.Add(sw);
            parent.Children.Add(dock);
        }

        private void AddStepperRow(StackPanel parent, string label, int value, int min, int max, int delta, string suffix, Action<int> onChanged)
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });

            grid.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                Foreground = Theme.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });

            int cur = value;
            var box = new Border
            {
                Background = Theme.BgInput,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(4, 2, 4, 2)
            };
            var inner = new DockPanel();
            var valLbl = new TextBlock
            {
                Text = cur + " " + suffix,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var minus = CreateStepBtn("−");
            minus.Click += (s, e) =>
            {
                cur = Math.Max(min, cur - delta);
                valLbl.Text = cur + " " + suffix;
                onChanged(cur);
            };
            var plus = CreateStepBtn("+");
            plus.Click += (s, e) =>
            {
                cur = Math.Min(max, cur + delta);
                valLbl.Text = cur + " " + suffix;
                onChanged(cur);
            };

            DockPanel.SetDock(minus, Dock.Left);
            DockPanel.SetDock(plus, Dock.Right);
            inner.Children.Add(minus);
            inner.Children.Add(plus);
            inner.Children.Add(valLbl);
            box.Child = inner;

            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            parent.Children.Add(grid);
        }

        private void AddChoiceRow(StackPanel parent, string title, string subtitle, string[] options, int selectedIndex, Action<int> onChanged)
        {
            var block = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
            block.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
            block.Children.Add(new TextBlock { Text = subtitle, FontSize = 11, Foreground = Theme.TextSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8) });

            var grid = new UniformGrid { Columns = options.Length };
            var buttons = new List<Button>();
            for (int i = 0; i < options.Length; i++)
            {
                int idx = i;
                bool active = (idx == selectedIndex);
                var b = new Button
                {
                    Content = options[i],
                    FontSize = 11.5,
                    Padding = new Thickness(8, 7, 8, 7),
                    Margin = new Thickness(0, 0, 6, 0),
                    Background = active ? Theme.AccentCyanDim : Theme.BgInput,
                    BorderBrush = active ? Theme.AccentCyan : Theme.BorderSubtle,
                    BorderThickness = new Thickness(1),
                    Foreground = active ? Theme.TextPrimary : Theme.TextSecondary,
                    Cursor = Cursors.Hand
                };
                b.Click += (s, e) =>
                {
                    for (int j = 0; j < buttons.Count; j++)
                    {
                        buttons[j].Background = j == idx ? Theme.AccentCyanDim : Theme.BgInput;
                        buttons[j].BorderBrush = j == idx ? Theme.AccentCyan : Theme.BorderSubtle;
                        buttons[j].Foreground = j == idx ? Theme.TextPrimary : Theme.TextSecondary;
                    }
                    onChanged(idx);
                };
                buttons.Add(b);
                grid.Children.Add(b);
            }
            block.Children.Add(grid);
            parent.Children.Add(block);
        }

        private void AddTimeInputRow(StackPanel parent, string label, string value, Action<string> onChanged)
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });

            grid.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = Theme.TextPrimary, VerticalAlignment = VerticalAlignment.Center });

            var tb = new TextBox
            {
                Text = value,
                FontSize = 12.5,
                Foreground = Theme.TextPrimary,
                Background = Theme.BgInput,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CaretBrush = Theme.AccentCyan,
                Padding = new Thickness(10, 5, 10, 5),
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            tb.LostFocus += (s, e) =>
            {
                var parsed = ScheduleService.ParseTime(tb.Text, new TimeSpan(7, 0, 0));
                string norm = parsed.Hours.ToString("00") + ":" + parsed.Minutes.ToString("00");
                tb.Text = norm;
                onChanged(norm);
            };
            Grid.SetColumn(tb, 1);
            grid.Children.Add(tb);
            parent.Children.Add(grid);
        }

        private static void AddDiagRow(StackPanel parent, string label, bool ok)
        {
            var dock = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            dock.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Theme.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
            var pill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 2, 8, 2),
                Background = ok ? Theme.AccentGreenBg : Theme.AccentRedBg,
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock
                {
                    Text = ok ? "Active ✓" : "Inactive",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ok ? Theme.AccentGreen : Theme.AccentRed
                }
            };
            dock.Children.Add(pill);
            parent.Children.Add(dock);
        }

        private static Button CreateStepBtn(string sym)
        {
            return new Button
            {
                Content = sym,
                Width = 28,
                Height = 24,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.AccentCyan,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
        }

        private static Button CreateChromePillButton(string text)
        {
            return new Button
            {
                Content = text,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary,
                Background = Theme.BgCard,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand
            };
        }

        private static Button CreateWindowButton(string glyph)
        {
            return new Button
            {
                Content = glyph,
                Width = 34,
                Height = 28,
                FontSize = 12,
                Foreground = Theme.TextSecondary,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
        }

        private void ApplyDefaultControlStyles()
        {
            var btnStyle = new Style(typeof(Button));
            var tpl = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "BtnChrome";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            border.AppendChild(cp);

            tpl.VisualTree = border;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.90));
            tpl.Triggers.Add(hoverTrigger);

            var pressTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.76));
            tpl.Triggers.Add(pressTrigger);

            btnStyle.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            Resources[typeof(Button)] = btnStyle;

            // Slim dark Fluent scrollbar so no bright light-gray system track clashes with obsidian UI
            const string sbXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "  <Setter Property='Width' Value='8'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ScrollBar'>" +
                "        <Grid Background='Transparent' Margin='0,6,2,6'>" +
                "          <Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "            <Track.Thumb>" +
                "              <Thumb>" +
                "                <Thumb.Template>" +
                "                  <ControlTemplate TargetType='Thumb'>" +
                "                    <Border x:Name='ThumbPill' Background='#384152' CornerRadius='3' Margin='1,0,1,0'/>" +
                "                    <ControlTemplate.Triggers>" +
                "                      <Trigger Property='IsMouseOver' Value='True'>" +
                "                        <Setter TargetName='ThumbPill' Property='Background' Value='#56647B'/>" +
                "                      </Trigger>" +
                "                    </ControlTemplate.Triggers>" +
                "                  </ControlTemplate>" +
                "                </Thumb.Template>" +
                "              </Thumb>" +
                "            </Track.Thumb>" +
                "          </Track>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            Resources[typeof(ScrollBar)] = (Style)System.Windows.Markup.XamlReader.Parse(sbXaml);
        }
    }
}
