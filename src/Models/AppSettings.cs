using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace LumiZero.Models
{
    public enum DimmingEngineType
    {
        DwmColorMatrix = 0,
        LayeredOverlay = 1
    }

    public enum OsdPosition
    {
        BottomCenter = 0,
        TopCenter = 1,
        TopLeft = 2,
        BottomRight = 3
    }

    public class HotkeyBinding
    {
        public int VirtualKey { get; set; }
        public int Modifiers { get; set; } // Win32 MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8

        public HotkeyBinding() { }

        public HotkeyBinding(int vk, int modifiers = 0)
        {
            VirtualKey = vk;
            Modifiers = modifiers;
        }

        public bool IsEmpty
        {
            get { return VirtualKey == 0; }
        }

        public HotkeyBinding Clone()
        {
            return new HotkeyBinding(VirtualKey, Modifiers);
        }

        public string ToDisplayString()
        {
            if (VirtualKey == 0) return "";
            var parts = new List<string>();
            if ((Modifiers & 0x0002) != 0) parts.Add("Ctrl");
            if ((Modifiers & 0x0001) != 0) parts.Add("Alt");
            if ((Modifiers & 0x0004) != 0) parts.Add("Shift");
            if ((Modifiers & 0x0008) != 0) parts.Add("Win");
            parts.Add(VkToName(VirtualKey));
            return string.Join(" + ", parts);
        }

        public static string VkToName(int vk)
        {
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x70 + 1);
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            switch (vk)
            {
                case 0x26: return "Up";
                case 0x28: return "Down";
                case 0x25: return "Left";
                case 0x27: return "Right";
                case 0x21: return "PageUp";
                case 0x22: return "PageDown";
                case 0x24: return "Home";
                case 0x23: return "End";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x20: return "Space";
                case 0xBB: return "=";
                case 0xBD: return "-";
                case 0xDB: return "[";
                case 0xDD: return "]";
                case 0x6B: return "Num+";
                case 0x6D: return "Num-";
                case 0xC0: return "`";
                default: return "Key(0x" + vk.ToString("X2") + ")";
            }
        }
    }

    public class DisplayPreset
    {
        public string Id { get; set; }
        public string NameId { get; set; }
        public string NameEn { get; set; }
        public string DescId { get; set; }
        public string DescEn { get; set; }
        public int Brightness { get; set; }
        public int ColorTempK { get; set; }
        public bool IsPause { get; set; }
        public string IconKey { get; set; }
    }

    public class AppSettings
    {
        public int Brightness { get; set; }
        public int ColorTempK { get; set; }
        public bool IsPaused { get; set; }
        public string ActiveMode { get; set; }

        // Dimming Engine
        public int EngineType { get; set; } // 0 = DwmColorMatrix, 1 = LayeredOverlay
        public int HardwareSplitPercent { get; set; } // 30% -> 30..100 maps to HW 0..100, 0..30 maps to SW 0..1
        public bool AllowTrueZeroBlackout { get; set; }
        public bool ControlExternalMonitors { get; set; }
        public bool OverlayExcludeFromCapture { get; set; }

        // Steps
        public int BrightnessStep { get; set; }
        public int FineBrightnessStep { get; set; }
        public int ColorTempStep { get; set; }

        // Hotkeys
        public HotkeyBinding HotkeyDim { get; set; }
        public HotkeyBinding HotkeyBrighten { get; set; }
        public HotkeyBinding HotkeyWarmer { get; set; }
        public HotkeyBinding HotkeyCooler { get; set; }
        public HotkeyBinding HotkeyToggleZero { get; set; }
        public HotkeyBinding HotkeyTogglePause { get; set; }
        public HotkeyBinding HotkeyPanicRestore { get; set; }
        public bool EnableShiftFineStep { get; set; }
        public bool InterceptHardwareBrightnessKeys { get; set; }
        public bool PreferLowLevelHook { get; set; }

        // Auto Day / Night Schedule
        public bool AutoScheduleEnabled { get; set; }
        public string DayStartTime { get; set; }   // "07:00"
        public string NightStartTime { get; set; } // "20:00"
        public int DayBrightness { get; set; }
        public int DayColorTempK { get; set; }
        public int NightBrightness { get; set; }
        public int NightColorTempK { get; set; }

        // OSD & UI
        public bool ShowOsd { get; set; }
        public int OsdPosition { get; set; }
        public int OsdDurationMs { get; set; }
        public bool StartWithWindows { get; set; }
        public bool ShowTrayMinimizeTipShown { get; set; }
        public string Language { get; set; } // "id" or "en"

        // Pre-blackout memory
        public int LastNonZeroBrightness { get; set; }

        public AppSettings()
        {
            Brightness = 60;
            ColorTempK = 6500;
            IsPaused = false;
            ActiveMode = "custom";

            EngineType = (int)DimmingEngineType.DwmColorMatrix;
            HardwareSplitPercent = 30;
            AllowTrueZeroBlackout = true;
            ControlExternalMonitors = true;
            OverlayExcludeFromCapture = true;

            BrightnessStep = 5;
            FineBrightnessStep = 1;
            ColorTempStep = 250;

            // Default: F6 (0x75) = Dim, F7 (0x76) = Brighten
            HotkeyDim = new HotkeyBinding(0x75, 0);
            HotkeyBrighten = new HotkeyBinding(0x76, 0);
            HotkeyWarmer = new HotkeyBinding(0x75, 0x0002 | 0x0001); // Ctrl+Alt+F6
            HotkeyCooler = new HotkeyBinding(0x76, 0x0002 | 0x0001); // Ctrl+Alt+F7
            HotkeyToggleZero = new HotkeyBinding(0x42, 0x0002 | 0x0001); // Ctrl+Alt+B
            HotkeyTogglePause = new HotkeyBinding(0x50, 0x0002 | 0x0001); // Ctrl+Alt+P
            HotkeyPanicRestore = new HotkeyBinding(0x52, 0x0002 | 0x0001); // Ctrl+Alt+R

            EnableShiftFineStep = true;
            InterceptHardwareBrightnessKeys = true;
            PreferLowLevelHook = false;

            AutoScheduleEnabled = false;
            DayStartTime = "07:00";
            NightStartTime = "20:00";
            DayBrightness = 75;
            DayColorTempK = 6500;
            NightBrightness = 22;
            NightColorTempK = 3400;

            ShowOsd = true;
            OsdPosition = (int)Models.OsdPosition.BottomCenter;
            OsdDurationMs = 1700;
            StartWithWindows = true;
            ShowTrayMinimizeTipShown = false;
            Language = "id";
            LastNonZeroBrightness = 50;
        }

        public static string SettingsDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "LumiZero");
            }
        }

        public static string SettingsPath
        {
            get { return Path.Combine(SettingsDir, "settings.json"); }
        }

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    var ser = new JavaScriptSerializer();
                    var loaded = ser.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        loaded.Sanitize();
                        return loaded;
                    }
                }
            }
            catch
            {
                // Fallback to defaults if config corrupted
            }
            return new AppSettings();
        }

        public void Sanitize()
        {
            Brightness = Clamp(Brightness, 0, 100);
            ColorTempK = Clamp(ColorTempK, 1800, 6500);
            HardwareSplitPercent = Clamp(HardwareSplitPercent, 10, 60);
            BrightnessStep = Clamp(BrightnessStep, 1, 25);
            FineBrightnessStep = Clamp(FineBrightnessStep, 1, 10);
            ColorTempStep = Clamp(ColorTempStep, 50, 1000);
            OsdDurationMs = Clamp(OsdDurationMs, 600, 5000);
            DayBrightness = Clamp(DayBrightness, 0, 100);
            NightBrightness = Clamp(NightBrightness, 0, 100);
            DayColorTempK = Clamp(DayColorTempK, 1800, 6500);
            NightColorTempK = Clamp(NightColorTempK, 1800, 6500);
            LastNonZeroBrightness = Clamp(LastNonZeroBrightness, 5, 100);

            if (HotkeyDim == null) HotkeyDim = new HotkeyBinding(0x75, 0);
            if (HotkeyBrighten == null) HotkeyBrighten = new HotkeyBinding(0x76, 0);
            if (HotkeyWarmer == null) HotkeyWarmer = new HotkeyBinding(0x75, 0x0002 | 0x0001);
            if (HotkeyCooler == null) HotkeyCooler = new HotkeyBinding(0x76, 0x0002 | 0x0001);
            if (HotkeyToggleZero == null) HotkeyToggleZero = new HotkeyBinding(0x42, 0x0002 | 0x0001);
            if (HotkeyTogglePause == null) HotkeyTogglePause = new HotkeyBinding(0x50, 0x0002 | 0x0001);
            if (HotkeyPanicRestore == null) HotkeyPanicRestore = new HotkeyBinding(0x52, 0x0002 | 0x0001);
            if (string.IsNullOrEmpty(DayStartTime)) DayStartTime = "07:00";
            if (string.IsNullOrEmpty(NightStartTime)) NightStartTime = "20:00";
            if (Language != "en" && Language != "id") Language = "id";
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(SettingsDir))
                    Directory.CreateDirectory(SettingsDir);
                var ser = new JavaScriptSerializer();
                var json = ser.Serialize(this);
                File.WriteAllText(SettingsPath, json);
            }
            catch
            {
                // Ignore disk write error
            }
        }

        public static List<DisplayPreset> GetBuiltInPresets()
        {
            return new List<DisplayPreset>
            {
                new DisplayPreset { Id = "pause", NameId = "Jeda", NameEn = "Pause", DescId = "Tampilkan layar asli sementara tanpa filter.", DescEn = "Temporarily disable dimming and warmth.", Brightness = 100, ColorTempK = 6500, IsPause = true, IconKey = "pause" },
                new DisplayPreset { Id = "health", NameId = "Sehat", NameEn = "Health", DescId = "Nyaman untuk kerja panjang, kurangi cahaya biru.", DescEn = "Balanced brightness with warm blue-light cut.", Brightness = 68, ColorTempK = 4600, IconKey = "health" },
                new DisplayPreset { Id = "reading", NameId = "Membaca", NameEn = "Reading", DescId = "Lembut seperti kertas untuk teks & artikel.", DescEn = "Soft paper-like tone for long reading.", Brightness = 45, ColorTempK = 3800, IconKey = "reading" },
                new DisplayPreset { Id = "night", NameId = "Malam", NameEn = "Ultra-Dim", DescId = "Di bawah batas minimum Windows untuk ruang gelap.", DescEn = "Below Windows minimum for pitch-dark rooms.", Brightness = 10, ColorTempK = 2800, IconKey = "night" },
                new DisplayPreset { Id = "zero", NameId = "Layar 0%", NameEn = "0% Blackout", DescId = "Gelapkan layar 100% (tekan F7 untuk menyalakan).", DescEn = "True 0% pitch-black screen (press F7 to wake).", Brightness = 0, ColorTempK = 6500, IconKey = "zero" },
                new DisplayPreset { Id = "office", NameId = "Kantor", NameEn = "Office", DescId = "Cerah seimbang untuk dokumen & spreadsheet.", DescEn = "Crisp balanced luminance for productivity.", Brightness = 75, ColorTempK = 5400, IconKey = "office" },
                new DisplayPreset { Id = "movie", NameId = "Film", NameEn = "Movie", DescId = "Kontras optimal dengan tone sinematik hangat.", DescEn = "Cinema warmth with rich contrast.", Brightness = 82, ColorTempK = 5800, IconKey = "movie" },
                new DisplayPreset { Id = "game", NameId = "Game", NameEn = "Game", DescId = "Warna akurat 6500K dengan kecerahan tinggi.", DescEn = "Pure 6500K neutral color and bright clarity.", Brightness = 92, ColorTempK = 6500, IconKey = "game" }
            };
        }

        private static int Clamp(int val, int min, int max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }
    }
}
