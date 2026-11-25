using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using LumiZero.Native;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using LinearGradientBrush = System.Windows.Media.LinearGradientBrush;

namespace LumiZero.UI
{
    public static class Theme
    {
        public static readonly SolidColorBrush BgCanvas = Freeze(Color.FromRgb(19, 21, 25));
        public static readonly SolidColorBrush BgSidebar = Freeze(Color.FromRgb(24, 27, 33));
        public static readonly SolidColorBrush BgCard = Freeze(Color.FromRgb(30, 34, 42));
        public static readonly SolidColorBrush BgCardHover = Freeze(Color.FromRgb(39, 45, 56));
        public static readonly SolidColorBrush BgInput = Freeze(Color.FromRgb(22, 25, 31));
        public static readonly SolidColorBrush BorderSubtle = Freeze(Color.FromRgb(46, 53, 66));
        public static readonly SolidColorBrush BorderAccent = Freeze(Color.FromRgb(56, 189, 248));

        public static readonly SolidColorBrush AccentCyan = Freeze(Color.FromRgb(56, 189, 248));
        public static readonly SolidColorBrush AccentCyanDim = Freeze(Color.FromArgb(42, 56, 189, 248));
        public static readonly SolidColorBrush AccentUltraDim = Freeze(Color.FromRgb(129, 140, 248));
        public static readonly SolidColorBrush AccentUltraDimBg = Freeze(Color.FromArgb(44, 129, 140, 248));
        public static readonly SolidColorBrush AccentWarm = Freeze(Color.FromRgb(245, 158, 11));
        public static readonly SolidColorBrush AccentGreen = Freeze(Color.FromRgb(52, 211, 153));
        public static readonly SolidColorBrush AccentGreenBg = Freeze(Color.FromArgb(35, 52, 211, 153));
        public static readonly SolidColorBrush AccentRed = Freeze(Color.FromRgb(248, 113, 113));
        public static readonly SolidColorBrush AccentRedBg = Freeze(Color.FromArgb(35, 248, 113, 113));

        public static readonly SolidColorBrush TextPrimary = Freeze(Color.FromRgb(243, 246, 250));
        public static readonly SolidColorBrush TextSecondary = Freeze(Color.FromRgb(154, 165, 184));
        public static readonly SolidColorBrush TextMuted = Freeze(Color.FromRgb(102, 115, 136));

        public static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable, Segoe UI");

        public static SolidColorBrush Freeze(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static LinearGradientBrush CreateWarmCoolBrush()
        {
            var lg = new LinearGradientBrush();
            lg.StartPoint = new System.Windows.Point(0, 0.5);
            lg.EndPoint = new System.Windows.Point(1, 0.5);
            lg.GradientStops.Add(new GradientStop(Color.FromRgb(249, 115, 22), 0.0));
            lg.GradientStops.Add(new GradientStop(Color.FromRgb(251, 191, 36), 0.45));
            lg.GradientStops.Add(new GradientStop(Color.FromRgb(226, 232, 240), 0.80));
            lg.GradientStops.Add(new GradientStop(Color.FromRgb(56, 189, 248), 1.0));
            lg.Freeze();
            return lg;
        }

        public static LinearGradientBrush CreateBrightnessTrackBrush()
        {
            var lg = new LinearGradientBrush();
            lg.StartPoint = new System.Windows.Point(0, 0.5);
            lg.EndPoint = new System.Windows.Point(1, 0.5);
            lg.GradientStops.Add(new GradientStop(Color.FromRgb(67, 56, 202), 0.0));
            lg.GradientStops.Add(new GradientStop(Color.FromRgb(129, 140, 248), 0.28));
            lg.GradientStops.Add(new GradientStop(Color.FromRgb(56, 189, 248), 0.55));
            lg.GradientStops.Add(new GradientStop(Color.FromRgb(186, 230, 253), 1.0));
            lg.Freeze();
            return lg;
        }

        public static UIElement CreateVectorIcon(string key, double size, System.Windows.Media.Brush strokeBrush)
        {
            string data;
            bool fillMode = false;
            switch (key)
            {
                case "sun":
                    data = "M12,7 A5,5 0 1,0 12,17 A5,5 0 1,0 12,7 Z M12,1.5 L12,4 M12,20 L12,22.5 M4.2,4.2 L6,6 M18,18 L19.8,19.8 M1.5,12 L4,12 M20,12 L22.5,12 M4.2,19.8 L6,18 M18,6 L19.8,4.2";
                    break;
                case "moon":
                case "night":
                    data = "M20.5,14.5 A8.5,8.5 0 1,1 9.5,3.5 A6.8,6.8 0 0,0 20.5,14.5 Z";
                    break;
                case "zero":
                    data = "M12,3 A9,9 0 1,0 12,21 A9,9 0 1,0 12,3 Z M5.6,5.6 L18.4,18.4";
                    break;
                case "pause":
                    data = "M8,5 L8,19 M16,5 L16,19";
                    break;
                case "health":
                    data = "M12,20.5 C12,20.5 3.5,14.8 3.5,8.8 C3.5,5.8 5.8,3.8 8.3,3.8 C10,3.8 11.3,4.7 12,6 C12.7,4.7 14,3.8 15.7,3.8 C18.2,3.8 20.5,5.8 20.5,8.8 C20.5,14.8 12,20.5 12,20.5 Z";
                    break;
                case "reading":
                    data = "M3,5.5 C6,4.5 9.5,4.8 12,6.5 C14.5,4.8 18,4.5 21,5.5 L21,18.5 C18,17.5 14.5,17.8 12,19.5 C9.5,17.8 6,17.5 3,18.5 Z M12,6.5 L12,19.5";
                    break;
                case "office":
                    data = "M3,8 L21,8 L21,19 L3,19 Z M8,8 L8,5 L16,5 L16,8 M3,13 L21,13";
                    break;
                case "movie":
                    data = "M3,5 L21,5 L21,19 L3,19 Z M7,5 L7,19 M17,5 L17,19 M3,9 L7,9 M3,15 L7,15 M17,9 L21,9 M17,15 L21,15";
                    break;
                case "game":
                    data = "M6,8 L18,8 C20.5,8 22,10.5 21.5,14 L20.8,17.5 C20.4,19 18.8,19.5 17.6,18.5 L15.5,16.5 L8.5,16.5 L6.4,18.5 C5.2,19.5 3.6,19 3.2,17.5 L2.5,14 C2,10.5 3.5,8 6,8 Z M7,11 L7,14 M5.5,12.5 L8.5,12.5 M16,11.5 L16.1,11.5 M18,13.5 L18.1,13.5";
                    break;
                case "display":
                    data = "M3,4.5 L21,4.5 L21,15.5 L3,15.5 Z M8,19.5 L16,19.5 M12,15.5 L12,19.5";
                    break;
                case "hotkeys":
                    data = "M2.5,6.5 L21.5,6.5 L21.5,17.5 L2.5,17.5 Z M6,10 L7.5,10 M10,10 L11.5,10 M14,10 L15.5,10 M18,10 L18.5,10 M7.5,14 L16.5,14";
                    break;
                case "schedule":
                    data = "M12,3 A9,9 0 1,0 12,21 A9,9 0 1,0 12,3 Z M12,7 L12,12 L15.8,14";
                    break;
                case "system":
                    data = "M4,7 L20,7 M4,12 L20,12 M4,17 L20,17 M9,5 L9,9 M15,10 L15,14 M11,15 L11,19";
                    break;
                case "info":
                    data = "M12,3 A9,9 0 1,0 12,21 A9,9 0 1,0 12,3 Z M12,11 L12,16 M12,8 L12,8.3";
                    break;
                case "reset":
                    data = "M4,12 A8,8 0 1,0 6.3,6.3 M4,4 L4,8.5 L8.5,8.5";
                    break;
                case "warm":
                    data = "M12,3 C14,7 17,9.5 17,13.5 A5,5 0 0,1 7,13.5 C7,9.5 10,7 12,3 Z";
                    break;
                default:
                    data = "M12,6 A6,6 0 1,0 12,18 A6,6 0 1,0 12,6 Z";
                    break;
            }

            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Stroke = strokeBrush,
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.Uniform,
                Width = size,
                Height = size,
                Fill = fillMode ? strokeBrush : Brushes.Transparent,
                SnapsToDevicePixels = true
            };
            return path;
        }

        public static Style CreateFluentSliderStyle(System.Windows.Media.Brush trackBrush)
        {
            const string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>" +
                "  <Grid Height='28' VerticalAlignment='Center'>" +
                "    <Border Height='6' CornerRadius='3' VerticalAlignment='Center' Margin='9,0,9,0' " +
                "            Background='{TemplateBinding Background}'/>" +
                "    <Track x:Name='PART_Track'>" +
                "      <Track.DecreaseRepeatButton>" +
                "        <RepeatButton Command='Slider.DecreaseLarge' Opacity='0' Focusable='False'/>" +
                "      </Track.DecreaseRepeatButton>" +
                "      <Track.IncreaseRepeatButton>" +
                "        <RepeatButton Command='Slider.IncreaseLarge' Opacity='0' Focusable='False'/>" +
                "      </Track.IncreaseRepeatButton>" +
                "      <Track.Thumb>" +
                "        <Thumb Width='18' Height='18' Cursor='Hand'>" +
                "          <Thumb.Template>" +
                "            <ControlTemplate TargetType='Thumb'>" +
                "              <Ellipse x:Name='Knob' Fill='#F8FAFC' Stroke='#38BDF8' StrokeThickness='3'/>" +
                "              <ControlTemplate.Triggers>" +
                "                <Trigger Property='IsMouseOver' Value='True'>" +
                "                  <Setter TargetName='Knob' Property='StrokeThickness' Value='4'/>" +
                "                </Trigger>" +
                "              </ControlTemplate.Triggers>" +
                "            </ControlTemplate>" +
                "          </Thumb.Template>" +
                "        </Thumb>" +
                "      </Track.Thumb>" +
                "    </Track>" +
                "  </Grid>" +
                "</ControlTemplate>";

            var tpl = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
            var style = new Style(typeof(Slider));
            style.Setters.Add(new Setter(Control.IsTabStopProperty, false));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand));
            style.Setters.Add(new Setter(Control.BackgroundProperty, trackBrush));
            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        public static CheckBox CreateToggleSwitch(bool initialState, Action<bool> onChanged)
        {
            var cb = new CheckBox
            {
                IsChecked = initialState,
                Cursor = System.Windows.Input.Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };

            var tpl = new ControlTemplate(typeof(CheckBox));
            var root = new FrameworkElementFactory(typeof(Border));
            root.Name = "SwitchTrack";
            root.SetValue(FrameworkElement.WidthProperty, 44.0);
            root.SetValue(FrameworkElement.HeightProperty, 24.0);
            root.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            root.SetValue(Border.BackgroundProperty, Freeze(Color.FromRgb(51, 59, 73)));
            root.SetValue(Border.BorderBrushProperty, BorderSubtle);
            root.SetValue(Border.BorderThicknessProperty, new Thickness(1));

            var knob = new FrameworkElementFactory(typeof(Ellipse));
            knob.Name = "SwitchKnob";
            knob.SetValue(FrameworkElement.WidthProperty, 16.0);
            knob.SetValue(FrameworkElement.HeightProperty, 16.0);
            knob.SetValue(Shape.FillProperty, TextPrimary);
            knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            knob.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            knob.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 0));

            root.AppendChild(knob);
            tpl.VisualTree = root;

            var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, AccentCyan, "SwitchTrack"));
            checkedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, AccentCyan, "SwitchTrack"));
            checkedTrigger.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(23, 0, 0, 0), "SwitchKnob"));
            checkedTrigger.Setters.Add(new Setter(Shape.FillProperty, Freeze(Color.FromRgb(15, 23, 42)), "SwitchKnob"));
            tpl.Triggers.Add(checkedTrigger);

            cb.Template = tpl;
            cb.Checked += (s, e) => { if (onChanged != null) onChanged(true); };
            cb.Unchecked += (s, e) => { if (onChanged != null) onChanged(false); };
            return cb;
        }

        public static System.Drawing.Icon CreateTrayIcon(int brightness, bool isPaused)
        {
            int size = 32;
            using (var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);

                System.Drawing.Color accent = isPaused
                    ? System.Drawing.Color.FromArgb(148, 163, 184)
                    : (brightness == 0
                        ? System.Drawing.Color.FromArgb(129, 140, 248)
                        : (brightness < 30
                            ? System.Drawing.Color.FromArgb(167, 139, 250)
                            : System.Drawing.Color.FromArgb(56, 189, 248)));

                // Subtle dark backing disk so icon stays legible on both dark & light Windows taskbars
                using (var bgBrush = new SolidBrush(System.Drawing.Color.FromArgb(230, 18, 22, 30)))
                {
                    g.FillEllipse(bgBrush, 1, 1, size - 2, size - 2);
                }

                // Progress arc around perimeter
                using (var trackPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(75, 255, 255, 255), 2.8f))
                {
                    g.DrawEllipse(trackPen, 3.5f, 3.5f, size - 7f, size - 7f);
                }

                if (brightness > 0 && !isPaused)
                {
                    float sweep = (float)(brightness / 100.0 * 360.0);
                    using (var arcPen = new System.Drawing.Pen(accent, 3.0f))
                    {
                        arcPen.StartCap = LineCap.Round;
                        arcPen.EndCap = LineCap.Round;
                        g.DrawArc(arcPen, 3.5f, 3.5f, size - 7f, size - 7f, -90f, sweep);
                    }
                }

                // Center sun/moon core
                if (brightness == 0 && !isPaused)
                {
                    // Crescent / zero dot
                    using (var p = new System.Drawing.Pen(accent, 2.2f))
                    {
                        g.DrawEllipse(p, 11, 11, 10, 10);
                        g.DrawLine(p, 11, 21, 21, 11);
                    }
                }
                else
                {
                    using (var coreBrush = new SolidBrush(accent))
                    {
                        g.FillEllipse(coreBrush, 11, 11, 10, 10);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    var cloned = (System.Drawing.Icon)System.Drawing.Icon.FromHandle(hIcon).Clone();
                    return cloned;
                }
                finally
                {
                    Win32Interop.DestroyIcon(hIcon);
                }
            }
        }
    }
}
