using System;
using System.Globalization;
using System.Windows.Threading;
using LumiZero.Models;

namespace LumiZero.Services
{
    public class ScheduleService : IDisposable
    {
        private readonly DispatcherTimer _timer;
        private string _lastAppliedPeriod = ""; // "day" or "night"
        private AppSettings _settings;

        public event Action<bool, int, int> SchedulePeriodTriggered; // isNight, brightness, colorTempK

        public ScheduleService()
        {
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(30)
            };
            _timer.Tick += (s, e) => Evaluate(false);
        }

        public void UpdateSettings(AppSettings settings, bool forceEvaluateNow)
        {
            _settings = settings;
            if (settings.AutoScheduleEnabled)
            {
                if (!_timer.IsEnabled) _timer.Start();
                if (forceEvaluateNow)
                {
                    _lastAppliedPeriod = "";
                    Evaluate(true);
                }
            }
            else
            {
                _timer.Stop();
                _lastAppliedPeriod = "";
            }
        }

        public bool IsCurrentlyNight(AppSettings s)
        {
            if (s == null) return false;
            TimeSpan dayStart = ParseTime(s.DayStartTime, new TimeSpan(7, 0, 0));
            TimeSpan nightStart = ParseTime(s.NightStartTime, new TimeSpan(20, 0, 0));
            TimeSpan now = DateTime.Now.TimeOfDay;

            if (dayStart < nightStart)
            {
                return now < dayStart || now >= nightStart;
            }
            else
            {
                return now >= nightStart && now < dayStart;
            }
        }

        private void Evaluate(bool force)
        {
            if (_settings == null || !_settings.AutoScheduleEnabled || _settings.IsPaused)
                return;

            bool isNight = IsCurrentlyNight(_settings);
            string period = isNight ? "night" : "day";

            if (force || period != _lastAppliedPeriod)
            {
                _lastAppliedPeriod = period;
                int b = isNight ? _settings.NightBrightness : _settings.DayBrightness;
                int k = isNight ? _settings.NightColorTempK : _settings.DayColorTempK;
                var h = SchedulePeriodTriggered;
                if (h != null) h(isNight, b, k);
            }
        }

        public static TimeSpan ParseTime(string hhmm, TimeSpan fallback)
        {
            TimeSpan ts;
            if (!string.IsNullOrEmpty(hhmm) && TimeSpan.TryParseExact(hhmm.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out ts))
            {
                return ts;
            }
            if (!string.IsNullOrEmpty(hhmm) && TimeSpan.TryParse(hhmm.Trim(), out ts))
            {
                return ts;
            }
            return fallback;
        }

        public void Dispose()
        {
            try { _timer.Stop(); } catch { }
        }
    }
}
